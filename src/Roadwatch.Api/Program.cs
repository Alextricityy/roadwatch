using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Roadwatch.Core.StreetManager;
using Roadwatch.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddRoadwatchDb();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

var app = builder.Build();

// One instance on one VPS, so the API applies migrations itself before serving (the importer waits for it).
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<RoadwatchDb>().Database.MigrateAsync();

app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

var api = app.MapGroup("/api");

api.MapGet("/summary", (WorkQueries q, CancellationToken ct) => q.SummaryAsync(ct))
   .WithSummary("How much data is loaded: events, works and the newest event time.");

api.MapGet("/works", async (string bbox, DateOnly? date, int? limit, WorkQueries q, TimeProvider clock, CancellationToken ct) =>
    {
        if (!LonLatBounds.TryParse(bbox, out var bounds)) return BadBbox();
        var works = await q.InBoundsOnDayAsync(bounds, date ?? UkToday(clock), limit ?? 500, ct);
        return Results.Text(new JsonObject
        {
            ["type"] = "FeatureCollection",
            ["features"] = new JsonArray([.. works.Select(w => (JsonNode)ToFeature(w))]),
        }.ToJsonString(), "application/geo+json");
    })
   .WithSummary("Works in a map area on the road on a UK day (default today), as GeoJSON, worst impact that day first.");

api.MapGet("/works/{workReference}", async (string workReference, WorkQueries q, CancellationToken ct) =>
    {
        if (await q.DetailAsync(workReference, ct) is not { } d) return Results.NotFound();
        var feature = ToFeature(d.Work);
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
        if (!LonLatBounds.TryParse(bbox, out var bounds)) return BadBbox();
        var n = days ?? 14;
        if (n is < 1 or > WorkQueries.MaxDays)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["days"] = [$"Between 1 and {WorkQueries.MaxDays}."] });
        var start = from ?? UkToday(clock);
        var counts = await q.DaysAsync(bounds, start, start.AddDays(n - 1), ct);
        return Results.Ok(counts.Select(c => new
        {
            c.Day,
            c.Total,
            ByImpact = Enum.GetValues<Impact>().Where(i => i != Impact.Unknown || c.ByImpact.ContainsKey(i))
                .ToDictionary(i => i.ToString(), i => c.ByImpact.GetValueOrDefault(i)),
        }));
    })
   .WithSummary("For each UK day from a date (default today), how many works in a map area are on the road, by worst impact.");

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

static IResult BadBbox() =>
    Results.ValidationProblem(new Dictionary<string, string[]> { ["bbox"] = ["Expected minLon,minLat,maxLon,maxLat in WGS84."] });

static DateOnly UkToday(TimeProvider clock) => DateOnly.FromDateTime(UkTime.ToUk(clock.GetUtcNow()).DateTime);

static JsonObject ToFeature(WorkFeature w) => new()
{
    ["type"] = "Feature",
    ["id"] = w.WorkReference,
    ["geometry"] = JsonNode.Parse(w.GeoJson),
    ["properties"] = new JsonObject
    {
        ["workReference"] = w.WorkReference,
        ["streetName"] = w.StreetName,
        ["town"] = w.Town,
        ["promoter"] = w.Promoter,
        ["trafficManagement"] = w.TrafficManagement,
        ["impact"] = w.Impact.ToString(),
        ["workStatus"] = w.WorkStatus,
        ["workCategory"] = w.WorkCategory,
        ["plannedStart"] = w.PlannedStart,
        ["plannedEnd"] = w.PlannedEnd,
        ["actualStart"] = w.ActualStart,
        ["actualEnd"] = w.ActualEnd,
        ["overrunning"] = w.Overrunning,
    },
};

/// <summary>Visible to the integration tests' WebApplicationFactory, if they need it later.</summary>
public partial class Program;
