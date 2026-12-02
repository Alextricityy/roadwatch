using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Data;

/// <summary>A map bounding box in WGS84 longitude/latitude (what a web map hands you).</summary>
public readonly record struct LonLatBounds(double MinLon, double MinLat, double MaxLon, double MaxLat)
{
    /// <summary>Parses <c>minLon,minLat,maxLon,maxLat</c>.</summary>
    public static bool TryParse(string? s, out LonLatBounds bounds)
    {
        bounds = default;
        var parts = s?.Split(',');
        if (parts is not { Length: 4 }) return false;
        var v = new double[4];
        for (var i = 0; i < 4; i++)
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return false;
        bounds = new LonLatBounds(v[0], v[1], v[2], v[3]);
        return bounds.MinLon < bounds.MaxLon && bounds.MinLat < bounds.MaxLat
            && bounds.MinLon >= -180 && bounds.MaxLon <= 180 && bounds.MinLat >= -90 && bounds.MaxLat <= 90;
    }
}

/// <summary>A work for the map: its key facts and its location as WGS84 GeoJSON.</summary>
public sealed record WorkFeature(
    string WorkReference,
    string? StreetName,
    string? Town,
    string? Promoter,
    string? TrafficManagement,
    Impact Impact,
    string? WorkStatus,
    string? WorkCategory,
    DateTimeOffset? PlannedStart,
    DateTimeOffset? PlannedEnd,
    DateTimeOffset? ActualStart,
    DateTimeOffset? ActualEnd,
    string GeoJson);

public sealed record Summary(long Events, long Works, DateTimeOffset? LatestEvent);

public sealed class WorkQueries(RoadwatchDb db)
{
    /// <summary>
    /// Works inside <paramref name="bounds"/> that affect the road at some point on UK day <paramref name="day"/>:
    /// not cancelled, refused or finished, and whose actual (else planned) window overlaps the day. A work with no
    /// end yet counts as ongoing. Worst impact first.
    /// </summary>
    public async Task<IReadOnlyList<WorkFeature>> InBoundsOnDayAsync(LonLatBounds bounds, DateOnly day, int limit, CancellationToken ct = default)
    {
        const string sql = """
            WITH area AS (SELECT ST_Transform(ST_MakeEnvelope(@minLon, @minLat, @maxLon, @maxLat, 4326), 27700) AS g)
            SELECT w.work_reference, w.street_name, w.town, w.promoter,
                   coalesce(w.current_traffic_management, w.traffic_management), w.impact, w.work_status, w.work_category,
                   w.planned_start, w.planned_end, w.actual_start, w.actual_end,
                   ST_AsGeoJSON(ST_Transform(w.location, 4326), 6)
            FROM works w, area
            WHERE w.location && area.g AND ST_Intersects(w.location, area.g)
              AND coalesce(w.work_status, '') NOT IN ('completed', 'cancelled')
              AND coalesce(w.permit_status, '') NOT IN ('refused', 'cancelled', 'revoked')
              AND coalesce(w.actual_start, w.planned_start) < @dayEnd
              AND coalesce(w.actual_end, w.planned_end, 'infinity') > @dayStart
            ORDER BY w.impact DESC, coalesce(w.actual_start, w.planned_start)
            LIMIT @limit
            """;
        return await ReadAsync(sql, r => new WorkFeature(
            r.GetString(0), Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4), (Impact)r.GetInt32(5), Str(r, 6), Str(r, 7),
            Time(r, 8), Time(r, 9), Time(r, 10), Time(r, 11), r.GetString(12)), ct,
            new("minLon", bounds.MinLon), new("minLat", bounds.MinLat), new("maxLon", bounds.MaxLon), new("maxLat", bounds.MaxLat),
            new("dayStart", UkTime.StartOfDay(day)), new("dayEnd", UkTime.StartOfDay(day.AddDays(1))),
            new("limit", Math.Clamp(limit, 1, 2000)));
    }

    public async Task<Summary> SummaryAsync(CancellationToken ct = default) =>
        (await ReadAsync("""
            SELECT (SELECT count(*) FROM events), (SELECT count(*) FROM works), (SELECT max(event_time) FROM events)
            """, r => new Summary(r.GetInt64(0), r.GetInt64(1), Time(r, 2)), ct))[0];

    private async Task<List<T>> ReadAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params NpgsqlParameter[] ps)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
            cmd.Parameters.AddRange(ps);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var list = new List<T>();
            while (await r.ReadAsync(ct)) list.Add(map(r));
            return list;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) =>
        r.IsDBNull(i) ? null : new DateTimeOffset(r.GetFieldValue<DateTime>(i), TimeSpan.Zero);
}
