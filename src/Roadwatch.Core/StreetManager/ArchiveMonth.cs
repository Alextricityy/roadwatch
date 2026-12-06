using System.Globalization;

namespace Roadwatch.Core.StreetManager;

/// <summary>
/// Which month of the archive to import. <c>2026-11</c> is that month; <c>previous</c> is the month before the
/// current UK month, so a monthly cron line (ADR 0009) never has to change. The archive for a month lands on the 1st
/// of the next.
/// </summary>
public static class ArchiveMonth
{
    public const string Previous = "previous";

    /// <summary>The first day of the month asked for, or null when <paramref name="value"/> is neither form.</summary>
    public static DateOnly? Resolve(string? value, DateTimeOffset now)
    {
        var v = value?.Trim() ?? "";
        if (string.Equals(v, Previous, StringComparison.OrdinalIgnoreCase))
        {
            var uk = UkTime.ToUk(now);
            return new DateOnly(uk.Year, uk.Month, 1).AddMonths(-1);
        }
        return DateOnly.TryParseExact(v + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : null;
    }
}
