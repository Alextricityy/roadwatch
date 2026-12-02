namespace Roadwatch.Core.StreetManager;

/// <summary>
/// Turns Street Manager's proposed date and time fields into one planned window.
///
/// Every value in the feed is a real UTC instant: a date on its own is UK midnight (<c>2026-08-14T23:00Z</c> is
/// 15 August in summer time), and a time is the moment itself. A time, when given, wins over its date. An end
/// date with no time means "until the end of that UK day", so the window runs to the next UK midnight.
/// See docs/street-manager.md for the evidence.
/// </summary>
public static class PlannedWindow
{
    public static (DateTimeOffset? Start, DateTimeOffset? End) From(
        DateTimeOffset? startDate, DateTimeOffset? startTime, DateTimeOffset? endDate, DateTimeOffset? endTime)
    {
        var start = startTime ?? startDate;
        var end = endTime ?? (endDate is { } d && UkTime.IsMidnight(d) ? UkTime.NextMidnight(d) : endDate);
        // A window that ends before it starts is bad data; keep the start and drop the end rather than guess.
        if (start is { } s && end is { } e && e < s) end = null;
        return (start, end);
    }
}

/// <summary>UK civil time (GMT/BST), which Street Manager's dates are expressed in.</summary>
public static class UkTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static DateTimeOffset ToUk(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Zone);

    public static bool IsMidnight(DateTimeOffset t) => ToUk(t).TimeOfDay == TimeSpan.Zero;

    /// <summary>The start of the UK day after <paramref name="t"/>'s UK date, as UTC.</summary>
    public static DateTimeOffset NextMidnight(DateTimeOffset t) => StartOfDay(DateOnly.FromDateTime(ToUk(t).DateTime).AddDays(1));

    /// <summary>UK midnight at the start of <paramref name="day"/>, as UTC. Correct either side of a clock change.</summary>
    public static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
