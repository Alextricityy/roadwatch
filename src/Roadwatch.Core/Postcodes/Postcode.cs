using System.Globalization;
using System.Text.RegularExpressions;

namespace Roadwatch.Core.Postcodes;

/// <summary>A postcode's centre in British National Grid metres.</summary>
public readonly record struct PostcodePoint(string Postcode, double Easting, double Northing);

/// <summary>
/// UK postcodes as people type them, and as OS Code-Point Open lists them. One form everywhere: upper case, one
/// space before the three-character inward code ("PO30 1AE"), so a lookup is an exact match on the key.
/// </summary>
public static partial class Postcode
{
    /// <summary>Longer input than this isn't a postcode however it's spaced.</summary>
    public const int MaxInputLength = 16;

    // Outward code A9, A99, AA9, AA99, A9A or AA9A; inward code 9AA.
    [GeneratedRegex("^([A-Z]{1,2}[0-9][A-Z0-9]?)([0-9][A-Z]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    /// <summary>"po30 1ae", "PO301AE" and " PO30  1AE " all give "PO30 1AE"; null if it isn't shaped like a postcode.</summary>
    public static string? Normalise(string? input)
    {
        if (input is null || input.Length > MaxInputLength) return null;
        var compact = string.Concat(input.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        var m = Shape().Match(compact);
        return m.Success ? $"{m.Groups[1].Value} {m.Groups[2].Value}" : null;
    }

    /// <summary>
    /// One line of a Code-Point Open CSV: <c>"PO30 1AE",10,449784,88482,"E92000001",…</c> (postcode, positional
    /// quality, eastings, northings, then codes we don't use). Null for a postcode with no location (quality 90,
    /// eastings and northings 0) or a line that isn't one.
    /// </summary>
    public static PostcodePoint? ParseCodePointLine(string line)
    {
        var f = line.Split(',', 5);
        if (f.Length < 4) return null;
        if (Normalise(f[0].Trim('"')) is not { } postcode) return null;
        if (!int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var quality) || quality >= 90) return null;
        if (!double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var e) ||
            !double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || (e == 0 && n == 0)) return null;
        return new PostcodePoint(postcode, e, n);
    }
}
