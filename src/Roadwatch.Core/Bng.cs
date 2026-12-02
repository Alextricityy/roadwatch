using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace Roadwatch.Core;

/// <summary>British National Grid (EPSG:27700): the coordinate system Street Manager uses, in metres.</summary>
public static class Bng
{
    public const int Srid = 27700;

    public static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(Srid);

    /// <summary>
    /// Reads the feed's location text. DfT's schema calls it GeoJSON, but the feed actually sends WKT
    /// (<c>POINT(459193.9 84399.9)</c>), so that's what this reads. Returns null for missing, empty or invalid input
    /// rather than failing the whole event: a work without a usable location is still worth recording.
    /// </summary>
    public static Geometry? ReadWkt(string? wkt)
    {
        if (string.IsNullOrWhiteSpace(wkt)) return null;
        try
        {
            var g = new WKTReader(NtsGeometryServices.Instance).Read(wkt);
            if (g is null || g.IsEmpty) return null;
            g.SRID = Srid;
            return g;
        }
        catch (ParseException)
        {
            return null;
        }
    }
}
