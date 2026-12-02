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
}
