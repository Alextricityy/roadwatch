using System.Globalization;
using System.Text;

namespace Roadwatch.Core.Places;

/// <summary>
/// A named place to search for: a town, street, station or school from OS Open Names, or a business or landmark from
/// OpenStreetMap. <paramref name="X"/> and <paramref name="Y"/> are in <paramref name="Srid"/>: British National Grid
/// metres for OS, longitude and latitude (4326) for OpenStreetMap; the database makes both British National Grid.
/// </summary>
/// <param name="Name">What it's called, as shown.</param>
/// <param name="Also">Other words it's found by but that aren't its name: a brand, an operator, its Welsh name.</param>
/// <param name="Kind">What it is, for a person: "Town", "Road", "Fast food".</param>
/// <param name="Locality">The town or county it's in, to tell apart places with the same name. Null if not known.</param>
/// <param name="Weight">How far a search reaches for it: a city is worth showing from much further away than a street.</param>
public sealed record GazetteerEntry(string Name, string? Also, string Kind, string? Locality, short Weight, double X, double Y, int Srid);

/// <summary>Search text: what's stored for each place and what a typed query is compared with.</summary>
public static class PlaceText
{
    /// <summary>Queries longer than this aren't place names.</summary>
    public const int MaxQueryLength = 100;

    /// <summary>
    /// Lower case words of letters and digits, one space apart: accents and apostrophes dropped, "&amp;" read as "and",
    /// anything else a gap. "McDonald's" and "mcdonalds" both give "mcdonalds"; "St Mary's Hospital" gives
    /// "st marys hospital"; "Ynys Môn" gives "ynys mon".
    /// </summary>
    public static string Key(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        var gap = false;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '\'' or '’' or '‘' or '`') continue;
            if (char.IsLetterOrDigit(c))
            {
                if (gap && sb.Length > 0) sb.Append(' ');
                gap = false;
                sb.Append(char.ToLowerInvariant(c));
            }
            else if (c == '&')
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("and");
                gap = true;
            }
            else gap = true;
        }
        return sb.ToString();
    }

    /// <summary>
    /// The text a place is searched by: its name's key and then the other words it's known by, with a space in front
    /// so "starts a word" is a <c>LIKE '% word%'</c>.
    /// </summary>
    public static string Search(string name, string? also)
    {
        var n = Key(name);
        var a = Key(also);
        return a.Length == 0 ? " " + n : $" {n} {a}";
    }

    /// <summary>"Vehicular Ferry Terminal" gives "Vehicular ferry terminal"; "fast_food" gives "Fast food".</summary>
    public static string Sentence(string words)
    {
        var s = words.Replace('_', ' ').Trim();
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
    }
}
