using NetTopologySuite.Geometries;

namespace Roadwatch.Core;

/// <summary>
/// The Ordnance Survey's 100 km grid squares ("SZ", "TQ", …). OS Open Roads is published as one set of files per
/// square, so importing an area means reading only the squares it touches.
/// </summary>
public static class OsGrid
{
    /// <summary>The two letters for the 100 km square containing a British National Grid point.</summary>
    public static string Square(double easting, double northing)
    {
        if (easting is < 0 or >= 700_000 || northing is < 0 or >= 1_300_000)
            throw new ArgumentOutOfRangeException(nameof(easting), "Outside the British National Grid.");
        var e = (int)(easting / 100_000);
        var n = (int)(northing / 100_000);
        // The first letter is the 500 km square (S, T, N, O, H, J…), the second the 100 km square within it.
        // Both run through a 5x5 grid of A-Z without I.
        var first = (19 - n) - (19 - n) % 5 + (e + 10) / 5;
        var second = (19 - n) * 5 % 25 + e % 5;
        return $"{Letter(first)}{Letter(second)}";
    }

    /// <summary>Every square a British National Grid box touches, west to east, south to north.</summary>
    public static IReadOnlyList<GridSquare> Squares(double minE, double minN, double maxE, double maxN)
    {
        var squares = new List<GridSquare>();
        for (var n = Math.Max(0, (int)(minN / 100_000)); n <= Math.Min(12, (int)(maxN / 100_000)); n++)
            for (var e = Math.Max(0, (int)(minE / 100_000)); e <= Math.Min(6, (int)(maxE / 100_000)); e++)
                squares.Add(new GridSquare(Square(e * 100_000 + 1, n * 100_000 + 1),
                    new Envelope(e * 100_000, (e + 1) * 100_000, n * 100_000, (n + 1) * 100_000)));
        return squares;
    }

    private static char Letter(int i) => (char)('A' + (i > 7 ? i + 1 : i)); // no I
}

/// <summary>A 100 km grid square: its letters and its British National Grid bounds.</summary>
public sealed record GridSquare(string Name, Envelope Bounds);
