using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Npgsql;
using NpgsqlTypes;
using Roadwatch.Core.Roads;

namespace Roadwatch.Data;

/// <summary>One OS Open Roads road link, as read from the shapefile. Its geometry runs from start node to end node.</summary>
public sealed record RoadLinkRecord(
    string OsId,
    string StartNode,
    string EndNode,
    double LengthM,
    string? Function,
    string? FormOfWay,
    string? Name,
    string? RoadNumber,
    LineString Geometry);

/// <summary>
/// Loads road links into the routing graph. Junctions are taken from the links' ends rather than the separate node
/// files, so a link that crosses into the next 100 km square still joins up. Safe to repeat: links and nodes are
/// keyed by their OS identifiers, and a re-import updates a link in place (OS publishes a new release every quarter).
/// </summary>
public sealed class RoadImporter(RoadwatchDb db)
{
    private static readonly WKBWriter Wkb = new();

    /// <returns>Links inserted or updated.</returns>
    public async Task<int> ImportAsync(IReadOnlyCollection<RoadLinkRecord> links, CancellationToken ct = default)
    {
        if (links.Count == 0) return 0;
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var tx = await conn.BeginTransactionAsync(ct);

            await ExecAsync(conn, """
                CREATE TEMP TABLE incoming_links (
                    os_id text, start_node text, end_node text, length_m double precision, cost double precision,
                    function text, form_of_way text, name text, road_number text, geom_wkb bytea) ON COMMIT DROP;
                """, ct);

            await using (var w = await conn.BeginBinaryImportAsync("""
                COPY incoming_links (os_id, start_node, end_node, length_m, cost, function, form_of_way, name, road_number, geom_wkb)
                FROM STDIN (FORMAT BINARY)
                """, ct))
            {
                foreach (var l in links)
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(l.OsId, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(l.StartNode, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(l.EndNode, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(l.LengthM, NpgsqlDbType.Double, ct);
                    await w.WriteAsync(RoadCost.Seconds(l.Function, l.FormOfWay, l.LengthM), NpgsqlDbType.Double, ct);
                    await TextAsync(w, l.Function, ct);
                    await TextAsync(w, l.FormOfWay, ct);
                    await TextAsync(w, l.Name, ct);
                    await TextAsync(w, l.RoadNumber, ct);
                    await w.WriteAsync(Wkb.Write(l.Geometry), NpgsqlDbType.Bytea, ct);
                }
                await w.CompleteAsync(ct);
            }

            await ExecAsync(conn, """
                INSERT INTO road_nodes (os_id, location)
                SELECT DISTINCT ON (os_id) os_id, location FROM (
                    SELECT start_node AS os_id, ST_StartPoint(ST_GeomFromWKB(geom_wkb, 27700)) AS location FROM incoming_links
                    UNION ALL
                    SELECT end_node, ST_EndPoint(ST_GeomFromWKB(geom_wkb, 27700)) FROM incoming_links) n
                ORDER BY os_id
                ON CONFLICT (os_id) DO NOTHING;
                """, ct);

            var changed = await ExecAsync(conn, """
                INSERT INTO road_links (os_id, source, target, length_m, cost, function, form_of_way, name, road_number, geometry)
                SELECT DISTINCT ON (i.os_id)
                       i.os_id, s.id, e.id, i.length_m, i.cost, i.function, i.form_of_way, i.name, i.road_number,
                       ST_GeomFromWKB(i.geom_wkb, 27700)
                FROM incoming_links i
                JOIN road_nodes s ON s.os_id = i.start_node
                JOIN road_nodes e ON e.os_id = i.end_node
                ORDER BY i.os_id
                ON CONFLICT (os_id) DO UPDATE SET
                    source = EXCLUDED.source, target = EXCLUDED.target, length_m = EXCLUDED.length_m, cost = EXCLUDED.cost,
                    function = EXCLUDED.function, form_of_way = EXCLUDED.form_of_way, name = EXCLUDED.name,
                    road_number = EXCLUDED.road_number, geometry = EXCLUDED.geometry;
                """, ct);

            await tx.CommitAsync(ct);
            return changed;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>The British National Grid extent of each highway authority's works: where roads are needed.</summary>
    public async Task<IReadOnlyList<Envelope>> AreasWithWorksAsync(CancellationToken ct = default) =>
        await db.ReadAsync("""
            SELECT ST_XMin(e), ST_YMin(e), ST_XMax(e), ST_YMax(e)
            FROM (SELECT ST_Extent(location) AS e FROM works WHERE location IS NOT NULL GROUP BY highway_authority_swa_code) a
            """, r => new Envelope(r.GetDouble(0), r.GetDouble(2), r.GetDouble(1), r.GetDouble(3)), ct);

    /// <summary>Whether a grid square's roads have been imported.</summary>
    public async Task<bool> IsSquareDoneAsync(string square, CancellationToken ct = default) =>
        (await db.ReadAsync("SELECT 1 FROM road_squares WHERE name = @name", r => r.GetInt32(0), ct,
            new NpgsqlParameter("name", square))).Count > 0;

    /// <summary>Records a grid square as imported (after all its links are in).</summary>
    public Task MarkSquareDoneAsync(string square, int links, CancellationToken ct = default) =>
        db.ExecAsync("""
            INSERT INTO road_squares (name, links) VALUES (@name, @links)
            ON CONFLICT (name) DO UPDATE SET links = EXCLUDED.links, imported_at = now()
            """, ct, new NpgsqlParameter("name", square), new NpgsqlParameter("links", links));

    private static Task TextAsync(NpgsqlBinaryImporter w, string? v, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(v) ? w.WriteNullAsync(ct) : w.WriteAsync(v, NpgsqlDbType.Text, ct);

    private static async Task<int> ExecAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
