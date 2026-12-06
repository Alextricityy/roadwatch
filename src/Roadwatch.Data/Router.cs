using System.Globalization;

using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Npgsql;
using Roadwatch.Core;

namespace Roadwatch.Data;

public readonly record struct LonLat(double Lon, double Lat);

/// <summary>A route along roads through the requested points.</summary>
/// <param name="Line">The route, British National Grid, oriented from the first point to the last.</param>
/// <param name="Seconds">Estimated driving time from typical speeds (<see cref="Roadwatch.Core.Roads.RoadCost"/>).</param>
/// <param name="GeoJson">The line in WGS84 for a map, simplified to within a metre.</param>
public sealed record RoutePlan(LineString Line, double LengthM, double Seconds, string GeoJson);

/// <summary>Why a route couldn't be planned, in words for the person drawing it.</summary>
public sealed class RoutingException(string message) : Exception(message);

/// <summary>
/// Plans routes on the OS Open Roads graph with pgRouting, inside PostgreSQL: the points people draw (which reveal
/// where they live and work) never leave the server. Each point snaps to the nearest junction, then
/// <c>pgr_dijkstraVia</c> finds the quickest way through them in order.
/// </summary>
public sealed class Router(RoadwatchDb db)
{
    public const int MaxPoints = 20;
    /// <summary>How far a point can be from the nearest junction.</summary>
    public const double MaxSnapMetres = 1500;
    /// <summary>How far apart the points can be; it bounds the part of the graph each plan loads.</summary>
    public const double MaxSpanMetres = 80_000;

    private static readonly WKBReader WkbReader = new();
    private static readonly WKBWriter WkbWriter = new();

    public async Task<RoutePlan> PlanAsync(IReadOnlyList<LonLat> points, CancellationToken ct = default)
    {
        if (points.Count is < 2 or > MaxPoints) throw new RoutingException($"A route needs between 2 and {MaxPoints} points.");
        if (points.Any(p => p.Lon is < -9 or > 3 || p.Lat is < 49 or > 61)) throw new RoutingException("Every point must be in Great Britain.");

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();

            // Snap each point to its nearest junction (KNN on the GiST index).
            var snapped = new List<(long Node, double Distance, double X, double Y)>();
            await using (var cmd = new NpgsqlCommand("""
                SELECT n.id, ST_Distance(n.location, p.g), ST_X(p.g), ST_Y(p.g)
                FROM unnest(@lons, @lats) WITH ORDINALITY AS i(lon, lat, ord)
                CROSS JOIN LATERAL (SELECT ST_Transform(ST_SetSRID(ST_MakePoint(i.lon, i.lat), 4326), 27700) AS g) p
                CROSS JOIN LATERAL (SELECT id, location FROM road_nodes ORDER BY location <-> p.g LIMIT 1) n
                ORDER BY i.ord
                """, conn))
            {
                cmd.Parameters.AddWithValue("lons", points.Select(p => p.Lon).ToArray());
                cmd.Parameters.AddWithValue("lats", points.Select(p => p.Lat).ToArray());
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) snapped.Add((r.GetInt64(0), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3)));
            }
            if (snapped.Count != points.Count) throw new RoutingException("There are no roads loaded here yet.");
            var far = snapped.FindIndex(s => s.Distance > MaxSnapMetres);
            if (far >= 0) throw new RoutingException($"Point {far + 1} is too far from a road. Put it on or near one.");

            var minX = snapped.Min(s => s.X); var maxX = snapped.Max(s => s.X);
            var minY = snapped.Min(s => s.Y); var maxY = snapped.Max(s => s.Y);
            if (Math.Max(maxX - minX, maxY - minY) > MaxSpanMetres)
                throw new RoutingException($"Routes can cover up to {MaxSpanMetres / 1000:0} km. Try a shorter one.");

            // Consecutive points on the same junction add nothing.
            var via = snapped.Select(s => s.Node).Where((n, i) => i == 0 || n != snapped[i - 1].Node).ToArray();
            if (via.Length < 2) throw new RoutingException("The points are all at the same place. Spread them out along your route.");

            // Only the graph around the points: a margin lets the route leave the box (a bypass, a coast road).
            var margin = Math.Max(5000, 0.3 * Math.Max(maxX - minX, maxY - minY));
            var edges = string.Format(CultureInfo.InvariantCulture, """
                SELECT id, source, target, cost, cost AS reverse_cost FROM road_links
                WHERE cost >= 0 AND geometry && ST_MakeEnvelope({0}, {1}, {2}, {3}, 27700)
                """, minX - margin, minY - margin, maxX + margin, maxY + margin);

            // OS Open Roads has no one-way information, so the graph is undirected. For a commute corridor that's fine.
            var steps = new List<(long Node, LineString Geometry, long Source, double Cost)>();
            await using (var cmd = new NpgsqlCommand("""
                SELECT r.node, ST_AsBinary(l.geometry), l.source, r.cost
                FROM pgr_dijkstraVia(@edges, @via, directed => false, strict => true, U_turn_on_edge => false) r
                JOIN road_links l ON l.id = r.edge
                ORDER BY r.seq
                """, conn))
            {
                cmd.Parameters.AddWithValue("edges", edges);
                cmd.Parameters.AddWithValue("via", via);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    steps.Add((r.GetInt64(0), (LineString)WkbReader.Read(r.GetFieldValue<byte[]>(1)), r.GetInt64(2), r.GetDouble(3)));
            }
            if (steps.Count == 0) throw new RoutingException("Couldn't find a road route between those points.");

            var line = Join(steps);
            string geoJson;
            await using (var cmd = new NpgsqlCommand(
                "SELECT ST_AsGeoJSON(ST_Transform(ST_SimplifyPreserveTopology(ST_GeomFromWKB(@line, 27700), 1), 4326), 6)", conn))
            {
                cmd.Parameters.AddWithValue("line", WkbWriter.Write(line));
                geoJson = (string)(await cmd.ExecuteScalarAsync(ct))!;
            }
            return new RoutePlan(line, steps.Sum(s => s.Geometry.Length), steps.Sum(s => s.Cost), geoJson);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// One line from the route's links in travel order. pgRouting gives the node each step leaves from: if that's
    /// the link's end, the link is driven backwards and its coordinates are reversed.
    /// </summary>
    private static LineString Join(List<(long Node, LineString Geometry, long Source, double Cost)> steps)
    {
        var coords = new List<Coordinate>();
        foreach (var (node, geometry, source, _) in steps)
        {
            var part = node == source ? geometry.Coordinates : geometry.Coordinates.Reverse().ToArray();
            coords.AddRange(coords.Count > 0 && coords[^1].Equals2D(part[0]) ? part.Skip(1) : part);
        }
        return Bng.Factory.CreateLineString([.. coords]);
    }
}
