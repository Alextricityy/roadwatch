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
        if (!LonLatBounds.TryParse(bbox, out var bounds))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["bbox"] = ["Expected minLon,minLat,maxLon,maxLat in WGS84."] });
        var day = date ?? DateOnly.FromDateTime(UkTime.ToUk(clock.GetUtcNow()).DateTime);
        var works = await q.InBoundsOnDayAsync(bounds, day, limit ?? 500, ct);
        return Results.Text(ToFeatureCollection(works).ToJsonString(), "application/geo+json");
    })
   .WithSummary("Works in a map area that affect the road on a UK day (default today), as GeoJSON, worst first.");

app.Run();

static JsonObject ToFeatureCollection(IEnumerable<WorkFeature> works) => new()
{
    ["type"] = "FeatureCollection",
    ["features"] = new JsonArray(works.Select(w => (JsonNode)new JsonObject
    {
        ["type"] = "Feature",
        ["id"] = w.WorkReference,
        ["geometry"] = JsonNode.Parse(w.GeoJson),
        ["properties"] = new JsonObject
        {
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
        },
    }).ToArray()),
};

/// <summary>Visible to the integration tests' WebApplicationFactory, if they need it later.</summary>
public partial class Program;
