using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Roadwatch.Api;
using Roadwatch.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddRoadwatchDb();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.Configure<SavedRouteOptions>(builder.Configuration.GetSection("Routes"));
builder.Services.AddHostedService<RouteExpiry>();
builder.Services.Configure<LiveFeedOptions>(builder.Configuration.GetSection("LiveFeed"));
builder.Services.AddSingleton<SnsCertificates>();
builder.Services.AddHttpClient(SnsCertificates.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(30));

// On the VPS, Coolify's Traefik is the only way in (the container publishes no port), so the client's address is
// the one Traefik adds to X-Forwarded-For. Trust exactly that one hop, and only when configured: the container image
// turns it on; local dev and tests see the socket address.
if (builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = 1;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

// Planning runs a shortest-path search, saving writes a row and search scans an index, all for anyone: limit them per client (above).
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("plan", ctx => PerClient(ctx, 60, TimeSpan.FromMinutes(1)));
    o.AddPolicy("save", ctx => PerClient(ctx, 20, TimeSpan.FromHours(1)));
    // Search as you type: a request every pause in typing, so a looser limit than planning.
    o.AddPolicy("search", ctx => PerClient(ctx, 180, TimeSpan.FromMinutes(1)));
    // The live feed comes from SNS's many addresses, a few events a second at most; this only stops one sender
    // making the API fetch certificates over and over.
    o.AddPolicy("feed", ctx => PerClient(ctx, 600, TimeSpan.FromMinutes(1)));
});

var app = builder.Build();

// One instance on one VPS, so the API applies migrations itself before serving (the importer waits for it).
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<RoadwatchDb>().Database.MigrateAsync();

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();

// Site:NoIndex keeps search engines out while the site is new: a header on every response and a robots.txt that
// disallows everything. Without it, robots.txt still keeps crawlers out of the API. Route links can't be crawled
// either way: their token is in the fragment (ADR 0008).
var noIndex = app.Configuration.GetValue<bool>("Site:NoIndex");
if (noIndex)
{
    app.Use((ctx, next) =>
    {
        ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        return next(ctx);
    });
}
app.MapGet("/robots.txt", () => Results.Text(noIndex ? "User-agent: *\nDisallow: /\n" : "User-agent: *\nDisallow: /api/\n", "text/plain"))
   .ExcludeFromDescription();

app.UseRateLimiter();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

var api = app.MapGroup("/api");

api.MapGet("/summary", async (WorkQueries q, RouteStore routes, IOptions<SavedRouteOptions> routeOptions, CancellationToken ct) =>
    {
        var s = await q.SummaryAsync(ct);
        var demo = await routes.IdAsync(DemoRoute.Token, ct) is null ? null : new { token = DemoRoute.Token, name = DemoRoute.Name };
        // The web app reads its limits from here rather than keeping copies of them.
        var rules = new { Router.MaxPoints, RouteStore.MaxNameLength, routeOptions.Value.ExpireAfterDays };
        return Results.Ok(new { s.Events, s.Works, s.LatestEvent, s.Authorities, DemoRoute = demo, RouteRules = rules });
    })
   .WithSummary("What's loaded: events, works, the newest event, each area with data, the demo route if there is one, and the rules for saved routes.");

api.MapGet("/works", async (string bbox, DateOnly? date, int? limit, WorkQueries q, TimeProvider clock, CancellationToken ct) =>
        LonLatBounds.TryParse(bbox, out var bounds)
            ? Responses.FeatureCollection(await q.InBoundsOnDayAsync(bounds, date ?? Responses.UkToday(clock), limit ?? 500, ct))
            : Responses.BadBbox())
   .WithSummary("Works in a map area on the road on a UK day (default today), as GeoJSON, worst impact that day first.");

api.MapGet("/works/{workReference}", async (string workReference, WorkQueries q, CancellationToken ct) =>
    {
        if (await q.DetailAsync(workReference, ct) is not { } d) return Results.NotFound();
        var feature = Responses.ToFeature(d.Work);
        var props = feature["properties"]!.AsObject();
        props["highwayAuthority"] = d.HighwayAuthority;
        props["permitReference"] = d.PermitReference;
        props["permitStatus"] = d.PermitStatus;
        props["roadCategory"] = d.RoadCategory;
        props["timeline"] = new JsonArray([.. d.Timeline.Select(t => (JsonNode)new JsonObject
        {
            ["at"] = t.At,
            ["eventType"] = t.EventType,
            ["trafficManagement"] = t.TrafficManagement,
            ["impact"] = t.Impact.ToString(),
        })]);
        return Results.Text(feature.ToJsonString(), "application/geo+json");
    })
   .WithSummary("One work as a GeoJSON feature with its timeline: every recorded change, oldest first.");

api.MapGet("/days", async (string bbox, DateOnly? from, int? days, WorkQueries q, TimeProvider clock, CancellationToken ct) =>
    {
        if (!LonLatBounds.TryParse(bbox, out var bounds)) return Responses.BadBbox();
        var n = days ?? 14;
        if (n is < 1 or > WorkQueries.MaxDays) return Responses.BadDays();
        var start = from ?? Responses.UkToday(clock);
        return Results.Ok(Responses.Days(await q.DaysAsync(bounds, start, start.AddDays(n - 1), ct)));
    })
   .WithSummary("For each UK day from a date (default today), how many works in a map area are on the road, by worst impact.");

api.MapRouteEndpoints();
api.MapLiveFeed();

// Unknown /api paths are 404s, not the web app.
api.MapFallback(() => Results.NotFound());

// In production the web app's build is copied into wwwroot and served from here (one container, one origin).
// In development Vite serves it and proxies /api to this app.
// Vite fingerprints everything under /assets/, so those can be cached for good.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.Context.Request.Path.StartsWithSegments("/assets"))
            c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    },
});
app.MapFallbackToFile("index.html");

app.Run();

static RateLimitPartition<string> PerClient(HttpContext ctx, int permits, TimeSpan window) =>
    RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window });

/// <summary>Visible to the API tests' WebApplicationFactory.</summary>
public partial class Program;
