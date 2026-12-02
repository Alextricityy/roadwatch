using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Roadwatch.Core;
using Roadwatch.Core.Routes;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Data.Tests;

/// <summary>
/// Real OS Open Roads links around Godshill (fixture <c>roads-godshill.geojson</c>) and the two real Godshill works.
/// The test route follows the A3020 from towards Rookley, through Godshill's High Street (closed on weekdays),
/// towards Shanklin. Roud Road is about 1.5 km off it.
/// </summary>
[Collection(nameof(PostGisGroup))]
public sealed class RoutingTests(PostGis pg) : IAsyncLifetime
{
    private static readonly LonLat TowardsRookley = new(-1.279507, 50.653363);   // BNG 451030, 83990
    private static readonly LonLat TowardsShanklin = new(-1.216660, 50.630205);  // BNG 455500, 81460
    private static readonly LonLat InTheSea = new(-1.267740, 50.527477);         // BNG 452000, 70000
    private static readonly Point HighStreetClosure = Bng.Factory.CreatePoint(new Coordinate(452803.97, 81820.28));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await using var db = pg.NewDb();
        await new RoadImporter(db).ImportAsync(Roads(), Ct);
        await new EventIngestor(db).IngestAsync(
            [.. PostGis.Lifecycle().Append("polygon-169389567.json").Append("stop-169613352.json").Select(PostGis.Item)], "archive", Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<RoutePlan> PlanAsync(params LonLat[] points)
    {
        await using var db = pg.NewDb();
        return await new Router(db).PlanAsync(points, Ct);
    }

    [Fact]
    public async Task Importing_the_same_roads_again_changes_nothing()
    {
        await using var db = pg.NewDb();
        var (links, nodes) = (await db.RoadLinks.CountAsync(Ct), await db.RoadNodes.CountAsync(Ct));
        await new RoadImporter(db).ImportAsync(Roads(), Ct);

        Assert.Equal(406, links);
        Assert.Equal(links, await db.RoadLinks.CountAsync(Ct));
        Assert.Equal(nodes, await db.RoadNodes.CountAsync(Ct));
    }

    [Fact]
    public async Task Plans_along_the_A3020_through_Godshill()
    {
        var plan = await PlanAsync(TowardsRookley, TowardsShanklin);

        Assert.InRange(plan.LengthM, 5000, 9000);
        Assert.True(plan.Line.Distance(HighStreetClosure) < 30, $"Passes {plan.Line.Distance(HighStreetClosure):0} m from High Street");
        Assert.True(plan.Line.StartPoint.Distance(Bng.Factory.CreatePoint(new Coordinate(451030, 83990))) < 150);
        Assert.InRange(plan.Seconds, 300, 1200); // about 8 to 10 minutes on an A-road
    }

    [Fact]
    public async Task The_line_runs_from_the_first_point_to_the_last()
    {
        var plan = await PlanAsync(TowardsShanklin, TowardsRookley);
        Assert.True(plan.Line.StartPoint.Distance(Bng.Factory.CreatePoint(new Coordinate(455500, 81460))) < 150);
        Assert.True(plan.Line.EndPoint.Distance(Bng.Factory.CreatePoint(new Coordinate(451030, 83990))) < 150);
    }

    [Fact]
    public async Task A_point_far_from_any_road_is_refused()
    {
        var e = await Assert.ThrowsAsync<RoutingException>(() => PlanAsync(TowardsRookley, InTheSea));
        Assert.Contains("Point 2 is too far from a road", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_point_is_not_a_route() =>
        await Assert.ThrowsAsync<RoutingException>(() => PlanAsync(TowardsRookley));

    [Fact]
    public async Task A_saved_route_finds_the_works_on_it_in_journey_order()
    {
        var (id, token) = await SaveAsync();

        await using var db = pg.NewDb();
        var works = await new WorkQueries(db).OnDayAsync(new Area.Route(id), new DateOnly(2026, 11, 16), 100, Ct);

        var highStreet = Assert.Single(works); // Roud Road is 1.5 km away, so not on the route
        Assert.Equal("RF102BT0501000034598", highStreet.WorkReference);
        Assert.Equal(Impact.Closure, highStreet.Impact);
        Assert.InRange(highStreet.AlongM!.Value, 2000, 4500); // a few km in from the Rookley end
        Assert.NotNull(await new RouteStore(db).GetAsync(token, Ct));
    }

    [Fact]
    public async Task Counts_days_only_for_works_on_the_route()
    {
        var (id, _) = await SaveAsync();
        await using var db = pg.NewDb();
        var days = await new WorkQueries(db).DaysAsync(new Area.Route(id), new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 16), Ct);
        Assert.Equal([1, 1, 1, 1], days.Select(d => d.Total));
        Assert.Equal(Impact.None, Assert.Single(days[1].ByImpact).Key); // the Saturday it reopened
    }

    [Fact]
    public async Task A_route_is_found_only_by_its_token_and_only_the_hash_is_kept()
    {
        var (_, token) = await SaveAsync();
        await using var db = pg.NewDb();
        var store = new RouteStore(db);

        var view = await store.GetAsync(token, Ct);
        Assert.NotNull(view);
        Assert.Equal("Rookley to Shanklin", view.Name);
        Assert.Equal(2, view.Waypoints.Count);
        Assert.StartsWith("{\"type\":\"LineString\"", view.LineGeoJson, StringComparison.Ordinal);

        Assert.Null(await store.GetAsync(RouteToken.New(), Ct));
        Assert.Null(await store.GetAsync("../not a token", Ct));
        var saved = await db.Routes.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(RouteToken.Hash(token), saved.TokenHash);
        Assert.DoesNotContain(token, saved.Waypoints + saved.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_a_route_forgets_it()
    {
        var (_, token) = await SaveAsync();
        await using var db = pg.NewDb();
        var store = new RouteStore(db);

        Assert.Equal(DeleteResult.Deleted, await store.DeleteAsync(token, Ct));
        Assert.Null(await store.GetAsync(token, Ct));
        Assert.Equal(DeleteResult.NotFound, await store.DeleteAsync(token, Ct));
    }

    [Fact]
    public async Task The_demo_route_replans_in_place_and_cannot_be_deleted()
    {
        var plan = await PlanAsync(TowardsRookley, TowardsShanklin);
        await using var db = pg.NewDb();
        var store = new RouteStore(db);
        await store.UpsertDemoAsync("isle-of-wight-demo", "Demo", [TowardsRookley, TowardsShanklin], plan, Ct);
        await store.UpsertDemoAsync("isle-of-wight-demo", "Demo, replanned", [TowardsRookley, TowardsShanklin], plan, Ct);

        Assert.Equal("Demo, replanned", (await store.GetAsync("isle-of-wight-demo", Ct))!.Name);
        Assert.Equal(1, await db.Routes.CountAsync(Ct));
        Assert.Equal(DeleteResult.Protected, await store.DeleteAsync("isle-of-wight-demo", Ct));
    }

    private async Task<(Guid Id, string Token)> SaveAsync()
    {
        LonLat[] points = [TowardsRookley, TowardsShanklin];
        var plan = await PlanAsync(points);
        await using var db = pg.NewDb();
        var store = new RouteStore(db);
        var token = await store.CreateAsync("Rookley to Shanklin", points, plan, Ct);
        return ((await store.IdAsync(token, Ct))!.Value, token);
    }

    /// <summary>The fixture's road links, as the shapefile reader would produce them.</summary>
    private static List<RoadLinkRecord> Roads()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "roads-godshill.geojson")));
        return [.. doc.RootElement.GetProperty("features").EnumerateArray().Select(f =>
        {
            var p = f.GetProperty("properties");
            var coords = f.GetProperty("geometry").GetProperty("coordinates").EnumerateArray()
                .Select(c => new Coordinate(c[0].GetDouble(), c[1].GetDouble())).ToArray();
            string? S(string name) => p.GetProperty(name).ValueKind == JsonValueKind.String ? p.GetProperty(name).GetString() : null;
            return new RoadLinkRecord(S("identifier")!, S("startNode")!, S("endNode")!, p.GetProperty("length").GetDouble(),
                S("function"), S("formOfWay"), S("name1"), S("roadNumber"), Bng.Factory.CreateLineString(coords));
        })];
    }
}
