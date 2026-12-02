namespace Roadwatch.Core.Roads;

/// <summary>
/// How long a road link takes to drive, from OS Open Roads' road function and form of way. Routes are planned on
/// time, not distance, so they use the A-roads people actually drive rather than the shortest lanes. The speeds are
/// typical, not limits: good enough to pick a sensible commute, which is all a corridor needs.
/// </summary>
public static class RoadCost
{
    /// <summary>Cost meaning "never route on this".</summary>
    public const double Impassable = -1;

    private const double MphToMetresPerSecond = 0.44704;

    /// <summary>Seconds to drive <paramref name="lengthMetres"/>, or <see cref="Impassable"/>.</summary>
    /// <param name="function">OS <c>function</c>, e.g. "A Road", "Local Road", "Restricted Local Access Road".</param>
    /// <param name="formOfWay">OS <c>formOfWay</c>, e.g. "Single Carriageway", "Dual Carriageway", "Guided Busway".</param>
    public static double Seconds(string? function, string? formOfWay, double lengthMetres)
    {
        if (lengthMetres <= 0) return 0;
        if (formOfWay is "Guided Busway" or "Layby") return Impassable;
        return lengthMetres / (Mph(function, formOfWay) * MphToMetresPerSecond);
    }

    public static double Mph(string? function, string? formOfWay)
    {
        var dual = formOfWay is "Dual Carriageway" or "Collapsed Dual Carriageway";
        var speed = function switch
        {
            "Motorway" => 65,
            "A Road" => dual ? 55 : 42,
            "B Road" => 34,
            "Minor Road" => 28,
            "Local Road" => 20,
            "Local Access Road" => 14,
            "Restricted Local Access Road" or "Secondary Access Road" => 6,
            _ => 15,
        };
        return formOfWay switch
        {
            "Roundabout" => Math.Min(speed, 15),
            "Slip Road" => Math.Min(speed, 40),
            _ => speed,
        };
    }
}
