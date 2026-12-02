using System.Text.Json.Nodes;
using Roadwatch.Core.StreetManager;
using Roadwatch.Data;

namespace Roadwatch.Api;

/// <summary>Shapes shared by the endpoints: GeoJSON for works, day counts, and the common problems.</summary>
internal static class Responses
{
    public static IResult BadBbox() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["bbox"] = ["Expected minLon,minLat,maxLon,maxLat in WGS84."] });

    public static IResult BadDays() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["days"] = [$"Between 1 and {WorkQueries.MaxDays}."] });

    public static DateOnly UkToday(TimeProvider clock) => DateOnly.FromDateTime(UkTime.ToUk(clock.GetUtcNow()).DateTime);

    public static IResult FeatureCollection(IEnumerable<WorkFeature> works) =>
        Results.Text(new JsonObject
        {
            ["type"] = "FeatureCollection",
            ["features"] = new JsonArray([.. works.Select(w => (JsonNode)ToFeature(w))]),
        }.ToJsonString(), "application/geo+json");

    public static JsonObject ToFeature(WorkFeature w)
    {
        var props = new JsonObject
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
        };
        if (w.AlongM is { } along) props["alongM"] = Math.Round(along);
        return new JsonObject
        {
            ["type"] = "Feature",
            ["id"] = w.WorkReference,
            ["geometry"] = JsonNode.Parse(w.GeoJson),
            ["properties"] = props,
        };
    }

    public static object Days(IEnumerable<DayCount> counts) => counts.Select(c => new
    {
        c.Day,
        c.Total,
        ByImpact = Enum.GetValues<Impact>().Where(i => i != Impact.Unknown || c.ByImpact.ContainsKey(i))
            .ToDictionary(i => i.ToString(), i => c.ByImpact.GetValueOrDefault(i)),
    });
}
