using System.Text.Json;
using NetTopologySuite.IO;
using Npgsql;
using NpgsqlTypes;
using Roadwatch.Core.Routes;

namespace Roadwatch.Data;

/// <summary>A saved route for display: geometry as WGS84 GeoJSON.</summary>
public sealed record RouteView(
    Guid Id,
    string? Name,
    IReadOnlyList<LonLat> Waypoints,
    string LineGeoJson,
    string CorridorGeoJson,
    double LengthM,
    double DurationS,
    int BufferM,
    bool IsDemo,
    DateTimeOffset CreatedAt);

public enum DeleteResult { Deleted, NotFound, Protected }

/// <summary>
/// Saved routes, found only by their secret link. The token itself is never stored, only its hash, so lookups hash
/// the token they're given (<see cref="RouteToken"/>).
/// </summary>
public sealed class RouteStore(RoadwatchDb db)
{
    /// <summary>How far either side of the route a work can be and still count as on it.</summary>
    public const int DefaultBufferM = 40;
    public const int MaxNameLength = 60;

    private static readonly WKBWriter Wkb = new();

    /// <returns>The new route's secret token: the only way back to it.</returns>
    public async Task<string> CreateAsync(string? name, IReadOnlyList<LonLat> waypoints, RoutePlan plan, CancellationToken ct = default)
    {
        var token = RouteToken.New();
        await SaveAsync(token, name, waypoints, plan, isDemo: false, ct);
        return token;
    }

    /// <summary>Creates or replans the public demo route under a fixed, published token.</summary>
    public Task UpsertDemoAsync(string token, string name, IReadOnlyList<LonLat> waypoints, RoutePlan plan, CancellationToken ct = default) =>
        SaveAsync(token, name, waypoints, plan, isDemo: true, ct);

    private async Task SaveAsync(string token, string? name, IReadOnlyList<LonLat> waypoints, RoutePlan plan, bool isDemo, CancellationToken ct)
    {
        await db.ExecAsync("""
            INSERT INTO routes (id, token_hash, name, waypoints, line, corridor, buffer_m, length_m, duration_s, is_demo)
            SELECT gen_random_uuid(), @hash, @name, @waypoints, l.g, ST_Buffer(l.g, @buffer, 'quad_segs=4'), @buffer, @length, @duration, @demo
            FROM (SELECT ST_GeomFromWKB(@line, 27700) AS g) l
            ON CONFLICT (token_hash) DO UPDATE SET
                name = EXCLUDED.name, waypoints = EXCLUDED.waypoints, line = EXCLUDED.line, corridor = EXCLUDED.corridor,
                buffer_m = EXCLUDED.buffer_m, length_m = EXCLUDED.length_m, duration_s = EXCLUDED.duration_s
            WHERE routes.is_demo
            """, ct,
            new NpgsqlParameter("hash", RouteToken.Hash(token)),
            new NpgsqlParameter("name", NpgsqlDbType.Text) { Value = Clean(name) ?? (object)DBNull.Value },
            new NpgsqlParameter("waypoints", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(waypoints.Select(p => new[] { Math.Round(p.Lon, 6), Math.Round(p.Lat, 6) })) },
            new NpgsqlParameter("line", Wkb.Write(plan.Line)),
            new NpgsqlParameter("buffer", DefaultBufferM),
            new NpgsqlParameter("length", plan.LengthM),
            new NpgsqlParameter("duration", plan.Seconds),
            new NpgsqlParameter("demo", isDemo));
    }

    /// <summary>The route for a token, or null. Marks it as viewed (at most daily), so unused routes can expire (<see cref="DeleteUnusedAsync"/>).</summary>
    public async Task<RouteView?> GetAsync(string token, CancellationToken ct = default)
    {
        if (!RouteToken.LooksValid(token)) return null;
        var hash = RouteToken.Hash(token);
        var found = await db.ReadAsync("""
            WITH viewed AS (
                UPDATE routes SET last_viewed_at = now()
                WHERE token_hash = @hash AND last_viewed_at < now() - interval '1 day' RETURNING id)
            SELECT id, name, waypoints::text, ST_AsGeoJSON(ST_Transform(line, 4326), 6),
                   ST_AsGeoJSON(ST_Transform(ST_SimplifyPreserveTopology(corridor, 2), 4326), 6),
                   length_m, duration_s, buffer_m, is_demo, created_at
            FROM routes WHERE token_hash = @hash
            """, r => new RouteView(
                r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1),
                [.. JsonSerializer.Deserialize<double[][]>(r.GetString(2))!.Select(p => new LonLat(p[0], p[1]))],
                r.GetString(3), r.GetString(4), r.GetDouble(5), r.GetDouble(6), r.GetInt32(7), r.GetBoolean(8),
                new DateTimeOffset(r.GetFieldValue<DateTime>(9), TimeSpan.Zero)), ct,
            new NpgsqlParameter("hash", hash));
        return found.Count == 0 ? null : found[0];
    }

    /// <summary>The route's id for a token, or null; for queries that only need to find it.</summary>
    public async Task<Guid?> IdAsync(string token, CancellationToken ct = default)
    {
        if (!RouteToken.LooksValid(token)) return null;
        var found = await db.ReadAsync("SELECT id FROM routes WHERE token_hash = @hash", r => r.GetGuid(0), ct,
            new NpgsqlParameter("hash", RouteToken.Hash(token)));
        return found.Count == 0 ? null : found[0];
    }

    public async Task<DeleteResult> DeleteAsync(string token, CancellationToken ct = default)
    {
        if (!RouteToken.LooksValid(token)) return DeleteResult.NotFound;
        // One statement: the DELETE removes the route unless it's the demo, and the SELECT says which happened.
        var found = await db.ReadAsync("""
            WITH deleted AS (DELETE FROM routes WHERE token_hash = @hash AND NOT is_demo RETURNING id)
            SELECT EXISTS (SELECT FROM deleted), EXISTS (SELECT FROM routes WHERE token_hash = @hash AND is_demo)
            """, r => (Deleted: r.GetBoolean(0), Demo: r.GetBoolean(1)), ct,
            new NpgsqlParameter("hash", RouteToken.Hash(token)));
        return found[0] switch
        {
            { Deleted: true } => DeleteResult.Deleted,
            { Demo: true } => DeleteResult.Protected,
            _ => DeleteResult.NotFound,
        };
    }

    /// <summary>
    /// Deletes every route not opened for <paramref name="unusedFor"/> (never the demo), so forgotten routes don't
    /// keep someone's home and work on the server for good. Opening a route marks it as used (see <see cref="GetAsync"/>).
    /// </summary>
    /// <returns>How many routes were deleted.</returns>
    public Task<int> DeleteUnusedAsync(TimeSpan unusedFor, CancellationToken ct = default) =>
        db.ExecAsync("DELETE FROM routes WHERE NOT is_demo AND last_viewed_at < now() - @unusedFor", ct,
            new NpgsqlParameter("unusedFor", unusedFor));

    private static string? Clean(string? name)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) return null;
        n = new string([.. n.Where(c => !char.IsControl(c))]);
        return n.Length > MaxNameLength ? n[..MaxNameLength] : n;
    }
}
