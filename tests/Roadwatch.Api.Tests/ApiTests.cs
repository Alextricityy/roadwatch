using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Roadwatch.Core.Routes;
using Roadwatch.Data;
using Roadwatch.Data.Tests;

namespace Roadwatch.Api.Tests;

/// <summary>
/// The HTTP contract: status codes, content types, and the privacy rules for saved routes (ADR 0008). The data is
/// the real Godshill roads and works the data tests use; the queries behind it are covered there.
/// </summary>
[Collection(nameof(PostGisGroup))]
public sealed class ApiTests(PostGis pg) : IAsyncLifetime
{
    private const string Godshill = "RF102BT0501000034598";
    private const string GodshillBox = "-1.30,50.60,-1.20,50.67";
    private static readonly double[] TowardsRookley = [-1.279507, 50.653363];
    private static readonly double[] TowardsShanklin = [-1.216660, 50.630205];
    private static readonly double[] InTheSea = [-1.267740, 50.527477];

    private ApiFactory _app = null!;
    private HttpClient _http = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await using (var db = pg.NewDb())
        {
            await new RoadImporter(db).ImportAsync(PostGis.Roads(), Ct);
            await new EventIngestor(db).IngestAsync([.. PostGis.Lifecycle().Append("polygon-169389567.json").Select(PostGis.Item)], "archive", Ct);
        }
        _app = new ApiFactory(pg.ConnectionString);
        _http = _app.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task The_summary_says_whats_loaded_and_the_rules_for_routes()
    {
        var s = await GetJsonAsync("/api/summary");

        Assert.Equal(2, (int)s["works"]!);
        Assert.Null(s["demoRoute"]);
        var rules = s["routeRules"]!;
        Assert.Equal(Router.MaxPoints, (int)rules["maxPoints"]!);
        Assert.Equal(RouteStore.MaxNameLength, (int)rules["maxNameLength"]!);
        Assert.Equal(365, (int)rules["expireAfterDays"]!);
    }

    [Fact]
    public async Task Works_in_a_box_are_GeoJSON()
    {
        using var res = await _http.GetAsync($"/api/works?bbox={GodshillBox}&date=2026-11-16", Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/geo+json", res.Content.Headers.ContentType?.MediaType);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("FeatureCollection", (string?)json["type"]);
        Assert.Contains(Godshill, json["features"]!.AsArray().Select(f => (string?)f!["id"]));
    }

    [Theory]
    [InlineData("/api/works?bbox=-1.30,50.60,-1.20")]
    [InlineData("/api/works?bbox=-1.20,50.60,-1.30,50.67")]
    [InlineData("/api/works?bbox=a,b,c,d")]
    [InlineData("/api/days?bbox=-1.30,50.60,-1.20,50.67&days=0")]
    [InlineData("/api/days?bbox=-1.30,50.60,-1.20,50.67&days=64")]
    [InlineData("/api/route/days?days=0")]
    public async Task Bad_query_values_are_validation_problems(string url)
    {
        using var res = await _http.GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_work_comes_with_its_timeline()
    {
        var work = await GetJsonAsync($"/api/works/{Godshill}");

        Assert.Equal(10, work["properties"]!["timeline"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/works/NO-SUCH-WORK", Ct)).StatusCode);
    }

    [Fact]
    public async Task Unknown_api_paths_are_404s_and_other_paths_are_the_web_app()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/no-such-thing", Ct)).StatusCode);

        using var page = await _http.GetAsync("/some/page", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains(ApiFactory.WebAppMarker, await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Planning_a_route_saves_nothing()
    {
        using var res = await _http.PostAsJsonAsync("/api/plans", new { points = new[] { TowardsRookley, TowardsShanklin } }, Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var plan = JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("LineString", (string?)plan["line"]!["type"]);
        Assert.InRange((double)plan["lengthM"]!, 5000, 9000);
        await using var db = pg.NewDb();
        Assert.Equal(0, db.Routes.Count());
    }

    public static TheoryData<double[][]> BadPoints => new()
    {
        { [[-1.28, 50.65]] },
        { [[-1.28, 50.65, 0], [-1.22, 50.63]] },
        { [.. Enumerable.Repeat(new[] { -1.28, 50.65 }, Router.MaxPoints + 1)] },
    };

    [Theory]
    [MemberData(nameof(BadPoints))]
    public async Task Malformed_points_are_validation_problems(double[][] points)
    {
        using var plan = await _http.PostAsJsonAsync("/api/plans", new { points }, Ct);
        using var save = await _http.PostAsJsonAsync("/api/routes", new { points }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, plan.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, save.StatusCode);
    }

    [Fact]
    public async Task A_route_that_cant_be_planned_says_why()
    {
        using var res = await _http.PostAsJsonAsync("/api/plans", new { points = new[] { TowardsRookley, InTheSea } }, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var problem = JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!;
        Assert.Contains("Point 2 is too far from a road", (string?)problem["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_saved_route_is_reached_only_with_its_token_in_the_header()
    {
        var token = await SaveAsync();

        using var res = await RouteRequestAsync(HttpMethod.Get, "/api/route", token);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore, "Route responses must not be cached");
        Assert.Equal("Rookley to Shanklin", (string?)JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!["name"]);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/route", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync($"/api/route?token={token}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RouteRequestAsync(HttpMethod.Get, "/api/route", RouteToken.New())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RouteRequestAsync(HttpMethod.Get, "/api/route/works", "../not a token")).StatusCode);
    }

    [Fact]
    public async Task A_saved_routes_works_and_days_are_on_the_route()
    {
        var token = await SaveAsync();

        using var works = await RouteRequestAsync(HttpMethod.Get, "/api/route/works?date=2026-11-16", token);
        Assert.Equal("application/geo+json", works.Content.Headers.ContentType?.MediaType);
        Assert.True(works.Headers.CacheControl?.NoStore);
        var feature = Assert.Single(JsonNode.Parse(await works.Content.ReadAsStringAsync(Ct))!["features"]!.AsArray())!;
        Assert.Equal(Godshill, (string?)feature["id"]);
        Assert.NotNull(feature["properties"]!["alongM"]);

        using var days = await RouteRequestAsync(HttpMethod.Get, "/api/route/days?from=2026-11-13&days=4", token);
        var totals = JsonNode.Parse(await days.Content.ReadAsStringAsync(Ct))!.AsArray().Select(d => (int)d!["total"]!);
        Assert.Equal([1, 1, 1, 1], totals);
    }

    [Fact]
    public async Task Deleting_a_route_ends_its_link()
    {
        var token = await SaveAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await RouteRequestAsync(HttpMethod.Delete, "/api/route", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RouteRequestAsync(HttpMethod.Get, "/api/route", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RouteRequestAsync(HttpMethod.Delete, "/api/route", token)).StatusCode);
    }

    [Fact]
    public async Task The_demo_route_is_listed_and_cant_be_deleted()
    {
        await using (var db = pg.NewDb())
        {
            var points = new[] { new LonLat(TowardsRookley[0], TowardsRookley[1]), new LonLat(TowardsShanklin[0], TowardsShanklin[1]) };
            var plan = await new Router(db).PlanAsync(points, Ct);
            await new RouteStore(db).UpsertDemoAsync(DemoRoute.Token, DemoRoute.Name, points, plan, Ct);
        }

        Assert.Equal(DemoRoute.Token, (string?)(await GetJsonAsync("/api/summary"))["demoRoute"]!["token"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await RouteRequestAsync(HttpMethod.Delete, "/api/route", DemoRoute.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RouteRequestAsync(HttpMethod.Get, "/api/route", DemoRoute.Token)).StatusCode);
    }

    [Fact]
    public async Task Saving_is_rate_limited()
    {
        for (var i = 0; i < 20; i++) await SaveAsync();

        using var res = await _http.PostAsJsonAsync("/api/routes", new { points = new[] { TowardsRookley, TowardsShanklin } }, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
    }

    [Fact]
    public async Task Behind_the_proxy_each_forwarded_client_has_its_own_limit()
    {
        await using var app = new ApiFactory(pg.ConnectionString, new Dictionary<string, string> { ["ForwardedHeaders:Enabled"] = "true" });
        using var http = app.CreateClient();
        async Task<HttpStatusCode> SaveFrom(string client)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/routes")
            {
                Content = JsonContent.Create(new { points = new[] { TowardsRookley, TowardsShanklin } }),
            };
            req.Headers.Add("X-Forwarded-For", client);
            using var res = await http.SendAsync(req, Ct);
            return res.StatusCode;
        }

        for (var i = 0; i < 20; i++) Assert.Equal(HttpStatusCode.Created, await SaveFrom("203.0.113.7"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await SaveFrom("203.0.113.7"));
        Assert.Equal(HttpStatusCode.Created, await SaveFrom("198.51.100.9"));
    }

    [Fact]
    public async Task Production_has_health_endpoints_that_say_only_healthy_or_not()
    {
        await using var app = new ApiFactory(pg.ConnectionString, new Dictionary<string, string> { ["environment"] = "Production" });
        using var http = app.CreateClient();
        foreach (var url in new[] { "/health", "/alive" })
        {
            using var res = await http.GetAsync(url, Ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("Healthy", await res.Content.ReadAsStringAsync(Ct));
        }
    }

    [Fact]
    public async Task Robots_txt_keeps_crawlers_out_of_the_api()
    {
        using var res = await _http.GetAsync("/robots.txt", Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/plain", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("User-agent: *\nDisallow: /api/\n", await res.Content.ReadAsStringAsync(Ct));
        using var home = await _http.GetAsync("/", Ct);
        Assert.False(home.Headers.Contains("X-Robots-Tag"));
    }

    [Fact]
    public async Task With_noindex_nothing_is_indexed()
    {
        await using var app = new ApiFactory(pg.ConnectionString, new Dictionary<string, string> { ["Site:NoIndex"] = "true" });
        using var http = app.CreateClient();

        Assert.Equal("User-agent: *\nDisallow: /\n", await http.GetStringAsync("/robots.txt", Ct));
        foreach (var url in new[] { "/", "/assets/missing.js", "/api/summary", "/api/nothing" })
        {
            using var res = await http.GetAsync(url, Ct);
            Assert.Equal("noindex, nofollow", Assert.Single(res.Headers.GetValues("X-Robots-Tag")));
        }
    }

    [Fact]
    public async Task A_postcode_gives_a_point_and_isnt_cached()
    {
        await using (var db = pg.NewDb()) await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        using var res = await _http.PostAsJsonAsync("/api/postcodes", new { postcode = "po38 3hn" }, Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("PO38 3HN", (string?)json["postcode"]);
        Assert.Equal(-1.255904, (double)json["point"]![0]!, 6);
        Assert.Equal(50.635058, (double)json["point"]![1]!, 6);
    }

    [Fact]
    public async Task Postcodes_we_dont_have_are_not_found_and_other_text_is_a_validation_problem()
    {
        await using (var db = pg.NewDb()) await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        using var unknown = await _http.PostAsJsonAsync("/api/postcodes", new { postcode = "SW1A 1AA" }, Ct);
        using var junk = await _http.PostAsJsonAsync("/api/postcodes", new { postcode = "Godshill" }, Ct);
        using var none = await _http.PostAsJsonAsync("/api/postcodes", new { }, Ct);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, junk.StatusCode);
        Assert.Contains("full postcode", await junk.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Place_search_finds_names_nearest_the_map_and_isnt_cached()
    {
        await using (var db = pg.NewDb()) await new Places(db).ReplaceAllAsync(PostGis.PlaceSamples(), Ct);

        using var res = await _http.PostAsJsonAsync("/api/places", new { query = "McDonald's", near = new[] { -1.2936, 50.7003 } }, Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        var places = JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!["places"]!.AsArray();
        Assert.Equal(3, places.Count);
        var first = places[0]!;
        Assert.Equal(("McDonald's", "Fast food", "Newport"), ((string?)first["name"], (string?)first["kind"], (string?)first["detail"]));
        Assert.Equal(-1.29529, (double)first["point"]![0]!, 5); // St James's Street, via British National Grid
        Assert.Equal(50.69871, (double)first["point"]![1]!, 5);
    }

    [Fact]
    public async Task Place_search_takes_a_full_postcode_too()
    {
        await using (var db = pg.NewDb()) await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        var json = await (await _http.PostAsJsonAsync("/api/places", new { query = "po383hn" }, Ct)).Content.ReadFromJsonAsync<JsonNode>(Ct);
        var unknown = await (await _http.PostAsJsonAsync("/api/places", new { query = "SW1A 1AA" }, Ct)).Content.ReadFromJsonAsync<JsonNode>(Ct);

        var place = Assert.Single(json!["places"]!.AsArray())!;
        Assert.Equal(("PO38 3HN", "Postcode"), ((string?)place["name"], (string?)place["kind"]));
        Assert.Equal(-1.255904, (double)place["point"]![0]!, 6);
        Assert.Empty(unknown!["places"]!.AsArray());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"query":"newport","near":[-1.29]}""")]
    [InlineData("""{"query":"newport","near":[-1.29,95]}""")]
    public async Task Place_search_needs_text_and_a_real_position_if_any(string body)
    {
        using var res = await _http.PostAsync("/api/places", new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Place_search_turns_away_essays()
    {
        using var res = await _http.PostAsJsonAsync("/api/places", new { query = new string('a', 101) }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    private async Task<string> SaveAsync()
    {
        using var res = await _http.PostAsJsonAsync("/api/routes",
            new { points = new[] { TowardsRookley, TowardsShanklin }, name = "Rookley to Shanklin" }, Ct);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (string)JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!["token"]!;
    }

    private Task<HttpResponseMessage> RouteRequestAsync(HttpMethod method, string url, string token)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Route-Token", token); // the contract, spelled out
        return _http.SendAsync(req, Ct);
    }

    private async Task<JsonNode> GetJsonAsync(string url)
    {
        using var res = await _http.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(Ct))!;
    }
}
