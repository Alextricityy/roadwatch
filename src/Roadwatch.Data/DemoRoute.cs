namespace Roadwatch.Data;

/// <summary>
/// The public demo route: Newport to Ventnor on the Isle of Wight, through Godshill, whose High Street closes on
/// weekdays and reopens at weekends (November 2026). Its link is published, so it's read-only.
/// </summary>
public static class DemoRoute
{
    public const string Token = "isle-of-wight-demo";
    public const string Name = "Newport to Ventnor, via Godshill";

    public static readonly IReadOnlyList<LonLat> Points =
    [
        new(-1.2930, 50.7003),  // Newport
        new(-1.2547, 50.6337),  // Godshill, High Street
        new(-1.2069, 50.5946),  // Ventnor
    ];
}
