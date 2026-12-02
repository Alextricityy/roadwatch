using System.IO.Compression;
using System.Text;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Esri;
using NetTopologySuite.IO.Esri.Shapefiles.Readers;
using Roadwatch.Core;
using Roadwatch.Data;

namespace Roadwatch.Importer;

/// <summary>
/// OS Open Roads: every road in Great Britain as links and junctions, Open Government Licence, no key needed.
/// The GB shapefile download (~590 MB) holds one set of files per 100 km grid square (<c>data/SZ_RoadLink.shp</c>),
/// so only the squares an area touches are unpacked and read.
/// </summary>
public static class OpenRoads
{
    public static readonly Uri GbShapefile =
        new("https://api.os.uk/downloads/v1/products/OpenRoads/downloads?area=GB&format=ESRI%C2%AE+Shapefile&redirect");

    public const string CacheName = "oproad_essh_gb.zip";

    /// <summary>
    /// Unpacks one square's road links next to the zip, unless already there. Null if the square has none
    /// (open sea).
    /// </summary>
    public static string? ExtractSquare(string zipPath, string square)
    {
        var dir = Path.Combine(Path.GetDirectoryName(zipPath)!, "squares");
        var shp = Path.Combine(dir, $"{square}_RoadLink.shp");
        if (File.Exists(shp)) return shp;

        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries
            .Where(e => Path.GetFileName(e.FullName).StartsWith($"{square}_RoadLink.", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (entries.Count == 0) return null;
        Directory.CreateDirectory(dir);
        // .shp last, so a half-finished extraction is never mistaken for a finished one.
        foreach (var e in entries.OrderBy(e => e.FullName.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)))
            e.ExtractToFile(Path.Combine(dir, Path.GetFileName(e.FullName)), overwrite: true);
        return shp;
    }

    /// <summary>The links in one square's shapefile. Attribute text is Latin-1 ("Cae Glâs").</summary>
    public static IEnumerable<RoadLinkRecord> ReadLinks(string shpPath)
    {
        using var reader = Shapefile.OpenRead(shpPath, new ShapefileReaderOptions { Encoding = Encoding.Latin1 });
        while (reader.Read(out var deleted))
        {
            if (deleted) continue;
            var line = reader.Geometry switch
            {
                LineString l => l,
                MultiLineString { NumGeometries: 1 } m => (LineString)m.GetGeometryN(0),
                _ => null,
            };
            if (line is null) continue;
            string? Text(string name) => reader.Fields[name].Value is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

            yield return new RoadLinkRecord(
                Text("identifier")!,
                Text("startNode")!,
                Text("endNode")!,
                Convert.ToDouble(reader.Fields["length"].Value, System.Globalization.CultureInfo.InvariantCulture),
                Text("function"),
                Text("formOfWay"),
                Text("name1"),
                Text("roadNumber"),
                Bng.Factory.CreateLineString(line.Coordinates.Select(c => new Coordinate(c.X, c.Y)).ToArray()));
        }
    }
}
