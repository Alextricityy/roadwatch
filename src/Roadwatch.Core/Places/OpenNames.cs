using System.Globalization;

namespace Roadwatch.Core.Places;

/// <summary>
/// OS Open Names: about three million named places in Great Britain, Open Government Licence. Each CSV line is one
/// place (no header row; the columns are in <c>Doc/OS_Open_Names_Header.csv</c>). We keep everything but postcodes,
/// which Code-Point Open already gives us with better positions.
/// </summary>
public static class OpenNames
{
    // Columns we read.
    private const int Name1 = 2, Name1Lang = 3, Name2 = 4, Name2Lang = 5, LocalType = 7, X = 8, Y = 9,
        PopulatedPlace = 18, DistrictBorough = 21, CountyUnitary = 24, Columns = 34;

    /// <summary>
    /// One line, as a place; null for a postcode or a line that isn't one. A place with an English and a Welsh or Gaelic
    /// name is shown by its English one and found by both. Its locality is the town it's in, or for a town, its county.
    /// </summary>
    public static GazetteerEntry? ParseLine(string line)
    {
        var f = Csv.Split(line);
        if (f.Count < Columns) return null;
        var type = f[LocalType];
        if (type.Length == 0 || type == "Postcode") return null;
        if (!double.TryParse(f[X], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !double.TryParse(f[Y], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return null;

        var (name, also) = f[Name1Lang] is not ("" or "eng") && f[Name2Lang] == "eng" && f[Name2].Length > 0
            ? (f[Name2], f[Name1])
            : (f[Name1], f[Name2].Length > 0 ? f[Name2] : null);
        if (name.Length == 0) return null;

        string? locality = f[PopulatedPlace] is { Length: > 0 } town && town != name
            ? town
            : f[DistrictBorough] is { Length: > 0 } district ? district
            : f[CountyUnitary] is { Length: > 0 } county ? county : null;
        return new GazetteerEntry(name, also, KindOf(type), locality, WeightOf(type), x, y, Bng.Srid);
    }

    /// <summary>The kind of every road, numbered or named, whole or a section.</summary>
    public const string Road = "Road";

    /// <summary>OS local types as a person would say them: every kind of road is a "Road"; a school with several types is its first.</summary>
    public static string KindOf(string localType) => localType switch
    {
        "Named Road" or "Section Of Named Road" or "Numbered Road" or "Section Of Numbered Road" => Road,
        _ => PlaceText.Sentence(localType.Split(',')[0]),
    };

    /// <summary>
    /// How far a search reaches for a place, as a divisor of its distance: from the Isle of Wight, "southampton" should
    /// find the city 30 km away before a Southampton Road 3 km away.
    /// </summary>
    public static short WeightOf(string localType) => localType switch
    {
        "City" => 100,
        "Town" => 30,
        "Village" or "Suburban Area" => 8,
        "Hamlet" or "Other Settlement" => 3,
        _ => 1,
    };
}

/// <summary>Comma-separated fields, some in double quotes (which may hold commas, and "" for a quote).</summary>
public static class Csv
{
    public static List<string> Split(string line)
    {
        var fields = new List<string>(36);
        var i = 0;
        while (true)
        {
            if (i < line.Length && line[i] == '"')
            {
                var sb = new System.Text.StringBuilder();
                i++;
                while (i < line.Length)
                {
                    if (line[i] == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(line[i++]);
                }
                fields.Add(sb.ToString());
                // Skip to the comma after the closing quote.
                while (i < line.Length && line[i] != ',') i++;
            }
            else
            {
                var end = line.IndexOf(',', i);
                if (end < 0) end = line.Length;
                fields.Add(line[i..end]);
                i = end;
            }
            if (i >= line.Length) return fields;
            i++; // the comma
        }
    }
}
