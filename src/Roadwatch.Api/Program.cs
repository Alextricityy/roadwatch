using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Roadwatch.Api;
using Roadwatch.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddRoadwatchDb();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

// Planning runs a shortest-path search and saving writes a row, both for anyone: limit them per client.
// (Behind the VPS's reverse proxy this needs the forwarded client address; that comes with the deploy, milestone 4.)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("plan", ctx => PerClient(ctx, 60, TimeSpan.FromMinutes(1)));
    o.AddPolicy("save", ctx => PerClient(ctx, 20, TimeSpan.FromHours(1)));
});

var app = builder.Build();

// One instance on one VPS, so the API applies migrations itself before serving (the importer waits for it).
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<RoadwatchDb>().Database.MigrateAsync();

app.UseRateLimiter();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

var api = app.MapGroup("/api");

api.MapGet("/summary", async (WorkQueries q, RouteStore routes, CancellationToken ct) =>
    {
        var s = await q.SummaryAsync(ct);
        var demo = await routes.IdAsync(DemoRoute.Token, ct) is null ? null : new { token = DemoRoute.Token, name = DemoRoute.Name };
        return Results.Ok(new { s.Events, s.Works, s.LatestEvent, s.Authorities, DemoRoute = demo });
    })
   .WithSummary("What's loaded: events, works, the newest event, each area with data, and the demo route if there is one.");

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

/// <summary>Visible to the integration tests' WebApplicationFactory, if they need it later.</summary>
public partial class Program;
