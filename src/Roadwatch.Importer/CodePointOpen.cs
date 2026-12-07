using System.IO.Compression;
using System.Text;
using Roadwatch.Core.Postcodes;

namespace Roadwatch.Importer;

/// <summary>
/// OS Code-Point Open: every postcode in Great Britain with its centre in British National Grid, Open Government
/// Licence, no key needed. The download (~15 MB) holds one CSV per postcode area (<c>Data/CSV/po.csv</c>), no header
/// rows. OS publishes it quarterly.
/// </summary>
public static class CodePointOpen
{
    public static readonly Uri Gb = new("https://api.os.uk/downloads/v1/products/CodePointOpen/downloads?area=GB&format=CSV&redirect");

    public const string CacheName = "codepo_gb.zip";

    /// <summary>Every postcode with a location, area by area. Ones without (quality 90) are left out.</summary>
    public static IEnumerable<PostcodePoint> Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries.Where(e =>
                     e.FullName.StartsWith("Data/CSV/", StringComparison.OrdinalIgnoreCase) &&
                     e.FullName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            using var reader = new StreamReader(entry.Open(), Encoding.ASCII);
            while (reader.ReadLine() is { } line)
                if (Postcode.ParseCodePointLine(line) is { } p) yield return p;
        }
    }
}
