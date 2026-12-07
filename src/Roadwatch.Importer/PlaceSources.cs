using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using OsmSharp;
using OsmSharp.Streams;
using Roadwatch.Core.Places;

namespace Roadwatch.Importer;

/// <summary>
/// OS Open Names: every named place in Great Britain, Open Government Licence, no key needed. The download (~100 MB,
/// 1.8 GB unzipped) holds one CSV per 10 km square (<c>Data/SZ48.csv</c>), no header rows. OS publishes it quarterly.
/// </summary>
public static class OpenNamesDownload
{
    public static readonly Uri Gb = new("https://api.os.uk/downloads/v1/products/OpenNames/downloads?area=GB&format=CSV&redirect");

    public const string CacheName = "opname_gb.zip";

    /// <summary>Every place but postcodes, square by square.</summary>
    public static IEnumerable<GazetteerEntry> Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries.Where(e =>
                     e.FullName.StartsWith("Data/", StringComparison.OrdinalIgnoreCase) &&
                     e.FullName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            // Some squares start with a byte order mark, which the reader drops.
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is { } line)
                if (OpenNames.ParseLine(line) is { } p) yield return p;
        }
    }
}

/// <summary>
/// An OpenStreetMap extract from Geofabrik (ODbL): England is ~1.7 GB, updated daily. The places in it are named
/// nodes, and named ways and multipolygons (buildings, hospitals, parks, car parks) placed at the middle of their
/// outline.
/// </summary>
public static partial class OsmExtract
{
    /// <summary>Geofabrik's region path, like <c>europe/united-kingdom/england</c> or <c>…/england/isle-of-wight</c>.</summary>
    [GeneratedRegex("^[a-z]+(?:[/-][a-z]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex RegionShape();

    public static Uri Url(string region) => RegionShape().IsMatch(region)
        ? new Uri($"https://download.geofabrik.de/{region}-latest.osm.pbf")
        : throw new ArgumentException($"\"{region}\" isn't a Geofabrik region, like europe/united-kingdom/england.", nameof(region));

    public static string CacheName(string region) => $"{region.Split('/')[^1]}-latest.osm.pbf";

    /// <summary>
    /// Every place in the extract. An extract lists nodes, then ways, then relations, and a way gives only its nodes'
    /// ids (a relation only its ways'), so positions take more passes: the first yields the named nodes and notes the
    /// named ways and multipolygons; the second reads the positions of the ways' nodes and which ways make up the
    /// multipolygons; a third, only if there are any, reads those ways' node positions. Only the ids and positions
    /// needed are held in memory (a few million numbers for England).
    /// </summary>
    public static IEnumerable<GazetteerEntry> Read(string pbfPath)
    {
        var ways = new List<(GazetteerEntry Place, long[] Nodes)>();
        var areas = new List<(GazetteerEntry Place, long[] Ways)>();
        foreach (var g in Elements(pbfPath))
        {
            if (!IsCandidate(g.Tags)) continue;
            var tags = g.Tags.ToDictionary(t => t.Key, t => t.Value);
            switch (g)
            {
                case Node { Longitude: { } lon, Latitude: { } lat }:
                    if (OsmPlaces.FromTags(tags, lon, lat) is { } point) yield return point;
                    break;
                case Way { Nodes.Length: > 0 } w when OsmPlaces.FromTags(tags, 0, 0) is { } way:
                    ways.Add((way, w.Nodes));
                    break;
                case Relation { Members.Length: > 0 } r when tags.GetValueOrDefault("type") == "multipolygon" && OsmPlaces.FromTags(tags, 0, 0) is { } area:
                    var outer = r.Members.Where(m => m.Type == OsmGeoType.Way && m.Role is "outer" or "" or null).Select(m => m.Id).ToArray();
                    if (outer.Length > 0) areas.Add((area, outer));
                    break;
            }
        }

        var wayNodes = new Positions(ways.SelectMany(w => w.Nodes));
        var memberIds = areas.SelectMany(a => a.Ways).Distinct().Order().ToArray();
        var memberNodes = new long[]?[memberIds.Length];
        foreach (var g in Elements(pbfPath))
        {
            if (g is Node n) wayNodes.Offer(n);
            else if (g is Way w && memberIds.Length > 0)
            {
                if (Array.BinarySearch(memberIds, w.Id!.Value) is var i and >= 0) memberNodes[i] = w.Nodes;
            }
            else break;
        }
        foreach (var (place, nodes) in ways)
            if (wayNodes.Centre(nodes) is var (x, y)) yield return place with { X = x, Y = y };
        if (areas.Count == 0) yield break;

        var areaNodes = new Positions(memberNodes.OfType<long[]>().SelectMany(n => n));
        foreach (var g in Elements(pbfPath))
        {
            if (g is not Node n) break;
            areaNodes.Offer(n);
        }
        foreach (var (place, members) in areas)
        {
            var nodes = members.Select(id => memberNodes[Array.BinarySearch(memberIds, id)]).OfType<long[]>().SelectMany(n => n);
            if (areaNodes.Centre(nodes) is var (x, y)) yield return place with { X = x, Y = y };
        }
    }

    private static IEnumerable<OsmGeo> Elements(string pbfPath)
    {
        using var file = File.OpenRead(pbfPath);
        foreach (var g in new PBFOsmStreamSource(file)) yield return g;
    }

    // Cheap first look, before copying the tags: most tagged nodes are addresses or road furniture with no name.
    private static bool IsCandidate(OsmSharp.Tags.TagsCollectionBase? tags) =>
        tags is { Count: > 1 } && (tags.ContainsKey("name") || tags.ContainsKey("brand"));

    /// <summary>Positions of a known set of nodes, filled in as the extract's nodes go by.</summary>
    private sealed class Positions
    {
        private readonly long[] ids;
        private readonly double[] lons, lats;
        private readonly bool[] found;

        public Positions(IEnumerable<long> wanted)
        {
            ids = [.. wanted.Distinct().Order()];
            (lons, lats, found) = (new double[ids.Length], new double[ids.Length], new bool[ids.Length]);
        }

        public void Offer(Node n)
        {
            if (ids.Length == 0 || n is not { Id: { } id, Longitude: { } lon, Latitude: { } lat }) return;
            if (Array.BinarySearch(ids, id) is var i and >= 0) (lons[i], lats[i], found[i]) = (lon, lat, true);
        }

        /// <summary>The middle of these nodes (those the extract had); null if it had none of them.</summary>
        public (double X, double Y)? Centre(IEnumerable<long> nodes)
        {
            var points = new List<(double, double)>();
            foreach (var id in nodes)
                if (Array.BinarySearch(ids, id) is var i and >= 0 && found[i]) points.Add((lons[i], lats[i]));
            return points.Count == 0 ? null : OsmPlaces.Centre(points);
        }
    }
}
