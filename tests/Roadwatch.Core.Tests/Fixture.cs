using System.Text.Json;
using Roadwatch.Core.Places;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Core.Tests;

internal static class Fixture
{
    public const string WorkStart = "lifecycle-168382421-work_start.json";
    public const string Alteration = "lifecycle-168660582-permit_alteration_granted.json";
    public const string ReopenedFriday = "lifecycle-168704636-current_traffic_management_updated.json";
    public const string ClosedMonday = "lifecycle-168738677-current_traffic_management_updated.json";
    public const string Latest = "lifecycle-170450629-current_traffic_management_updated.json";
    public const string PolygonEvent = "polygon-169389567.json";

    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string Text(string name) => File.ReadAllText(Path.Combine(Dir, name));

    public static StreetManagerEvent Event(string name) => StreetManagerEvent.Parse(Text(name));

    public static PermitSnapshot Permit(string name) => PermitSnapshot.From(Event(name));

    public static IReadOnlyList<string> Lifecycle() =>
        [.. Directory.GetFiles(Dir, "lifecycle-*.json").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    public static DateTimeOffset Utc(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime();

    /// <summary>The OpenStreetMap sample's elements: tags, and a node's position or a way's points.</summary>
    public static List<(string Type, long Id, Dictionary<string, string> Tags, List<(double Lon, double Lat)> Points)> Osm()
    {
        using var doc = JsonDocument.Parse(Text("osm-sample.json"));
        return [.. doc.RootElement.EnumerateArray().Select(e =>
        {
            var tags = e.GetProperty("tags").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var points = e.TryGetProperty("nodes", out var nodes)
                ? nodes.EnumerateArray().Select(n => (n[0].GetDouble(), n[1].GetDouble())).ToList()
                : [(e.GetProperty("lon").GetDouble(), e.GetProperty("lat").GetDouble())];
            return (e.GetProperty("type").GetString()!, e.GetProperty("id").GetInt64(), tags, points);
        })];
    }

    /// <summary>The OS Open Names sample's places, as the importer reads them (the postcode is skipped).</summary>
    public static List<GazetteerEntry> OpenNamesSample() =>
        [.. File.ReadLines(Path.Combine(Dir, "opennames-sample.csv")).Select(OpenNames.ParseLine).OfType<GazetteerEntry>()];
}
