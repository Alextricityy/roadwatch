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

/// <summary>A work for the map: its key facts on one day and its location as WGS84 GeoJSON.</summary>
/// <param name="Impact">The worst impact at any point that day (a closure that reopens at 3pm is a closure).</param>
/// <param name="Overrunning">Still in progress after its planned end, as of the newest data.</param>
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
    bool Overrunning,
    string GeoJson,
    double? AlongM = null);

/// <summary>Where to look for works: a map box, or a saved route's corridor.</summary>
public abstract record Area
{
    private Area() { }

    /// <summary>The <c>area</c> CTE: a polygon <c>g</c> to search, and for a route its <c>line</c>.</summary>
    internal abstract string Sql { get; }
    internal abstract NpgsqlParameter[] Parameters();

    public sealed record Box(LonLatBounds Bounds) : Area
    {
        internal override string Sql =>
            "SELECT ST_Transform(ST_MakeEnvelope(@minLon, @minLat, @maxLon, @maxLat, 4326), 27700) AS g, NULL::geometry AS line";
        internal override NpgsqlParameter[] Parameters() =>
            [new("minLon", Bounds.MinLon), new("minLat", Bounds.MinLat), new("maxLon", Bounds.MaxLon), new("maxLat", Bounds.MaxLat)];
    }

    public sealed record Route(Guid RouteId) : Area
    {
        internal override string Sql => "SELECT corridor AS g, line FROM routes WHERE id = @routeId";
        internal override NpgsqlParameter[] Parameters() => [new("routeId", RouteId)];
    }
}

/// <summary>How many works in an area are on the road on one day, by worst impact that day.</summary>
public sealed record DayCount(DateOnly Day, IReadOnlyDictionary<Impact, int> ByImpact)
{
    public int Total => ByImpact.Values.Sum();
}

/// <summary>One point on a work's timeline.</summary>
public sealed record WorkStateChange(DateTimeOffset At, string EventType, string? TrafficManagement, Impact Impact);

/// <summary>Everything about one work: its latest snapshot and every state it has been in.</summary>
public sealed record WorkDetail(WorkFeature Work, string HighwayAuthority, string? PermitReference, string? PermitStatus,
    int? RoadCategory, IReadOnlyList<WorkStateChange> Timeline);

/// <summary>What's loaded: totals, the newest event, and each highway authority with data and its extent.</summary>
public sealed record Summary(long Events, long Works, DateTimeOffset? LatestEvent, IReadOnlyList<AuthorityExtent> Authorities);

/// <summary>A highway authority with data, and the WGS84 box around its works (for "take me there").</summary>
public sealed record AuthorityExtent(string Name, string SwaCode, long Works, LonLatBounds? Bounds);

public sealed class WorkQueries(RoadwatchDb db)
{
    /// <summary>
    /// UK days from the date parameters: <c>t0</c>/<c>t1</c> are the instants of local midnight, so a clock-change day
    /// is 23 or 25 hours long. Plus <c>as_of</c>, the newest event loaded: "overrunning" is judged against the data
    /// rather than the clock, so an archive that stops on the 30th doesn't make everything look late.
    /// </summary>
    private static string DaysAndAsOf(Area area) => $"""
        days AS (
            SELECT d::date AS day,
                   d AT TIME ZONE 'Europe/London' AS t0,
                   (d + interval '1 day') AT TIME ZONE 'Europe/London' AS t1
            FROM generate_series(@from::timestamp, @to::timestamp, interval '1 day') AS d),
        as_of AS (SELECT coalesce(max(event_time), now()) AS t FROM events),
        area AS ({area.Sql})
        """;

    /// <summary>
    /// Is work <c>w</c> on the road at some point in [<c>days.t0</c>, <c>days.t1</c>)? Not cancelled or refused, started
    /// (actually, else planned) before the day ends, and not yet finished when it begins. A work in progress with no
    /// actual end is still there at <c>as_of</c> even past its planned end: that's an overrun.
    /// </summary>
    private const string OnTheRoad = """
        w.location && area.g AND ST_Intersects(w.location, area.g)
        AND coalesce(w.permit_status, '') NOT IN ('refused', 'cancelled', 'revoked')
        AND coalesce(w.work_status, '') <> 'cancelled'
        AND coalesce(w.actual_start, w.planned_start) < days.t1
        AND CASE
              WHEN w.actual_end IS NOT NULL THEN w.actual_end
              WHEN w.work_status = 'completed' THEN w.last_event_time
              WHEN w.work_status = 'in_progress' THEN greatest(w.planned_end, as_of.t)
              ELSE coalesce(w.planned_end, 'infinity')
            END > days.t0
        """;

    /// <summary>Worst state during the day (the SQL function is in the AddWorkStates migration), else the latest.</summary>
    private const string DayImpact = "coalesce(work_impact_between(w.work_reference, days.t0, days.t1), w.impact)";

    private const string Overrunning =
        "(w.work_status = 'in_progress' AND w.actual_end IS NULL AND w.planned_end < as_of.t)";

    /// <summary>Along a route: how far from its start the nearest point to the work is, in metres.</summary>
    private const string AlongM = """
        CASE WHEN area.line IS NULL THEN NULL
             ELSE ST_LineLocatePoint(area.line, ST_ClosestPoint(area.line, w.location)) * ST_Length(area.line) END
        """;

    private const string FeatureColumns = $"""
        w.work_reference, w.street_name, w.town, w.promoter,
        coalesce(w.current_traffic_management, w.traffic_management), {DayImpact}, w.work_status, w.work_category,
        w.planned_start, w.planned_end, w.actual_start, w.actual_end, {Overrunning},
        ST_AsGeoJSON(ST_Transform(w.location, 4326), 6), {AlongM}
        """;

    /// <summary>Works inside <paramref name="bounds"/> on the road at some point on UK day <paramref name="day"/>, worst impact that day first.</summary>
    public Task<IReadOnlyList<WorkFeature>> InBoundsOnDayAsync(LonLatBounds bounds, DateOnly day, int limit, CancellationToken ct = default) =>
        OnDayAsync(new Area.Box(bounds), day, limit, ct);

    /// <summary>Works in an area on the road at some point on UK day <paramref name="day"/>, worst impact that day first.</summary>
    public async Task<IReadOnlyList<WorkFeature>> OnDayAsync(Area area, DateOnly day, int limit, CancellationToken ct = default)
    {
        var sql = $"""
            WITH {DaysAndAsOf(area)}
            SELECT {FeatureColumns}
            FROM works w, days, area, as_of
            WHERE {OnTheRoad}
            ORDER BY 6 DESC, coalesce(w.actual_start, w.planned_start), w.work_reference
            LIMIT @limit
            """;
        return await db.ReadAsync(sql, ReadFeature, ct,
            [.. area.Parameters(), .. Days(day, day), new("limit", Math.Clamp(limit, 1, 2000))]);
    }

    public const int MaxDays = 63;

    /// <summary>For each UK day from <paramref name="from"/> to <paramref name="to"/>, how many works in the area are on the road, by worst impact that day.</summary>
    public Task<IReadOnlyList<DayCount>> DaysAsync(LonLatBounds bounds, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        DaysAsync(new Area.Box(bounds), from, to, ct);

    /// <summary>For each UK day from <paramref name="from"/> to <paramref name="to"/>, how many works in the area are on the road, by worst impact that day.</summary>
    public async Task<IReadOnlyList<DayCount>> DaysAsync(Area area, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxDays)
            throw new ArgumentOutOfRangeException(nameof(to), $"At most {MaxDays} days, in order.");
        var sql = $"""
            WITH {DaysAndAsOf(area)}
            SELECT days.day, {DayImpact} AS impact, count(*)
            FROM works w, days, area, as_of
            WHERE {OnTheRoad}
            GROUP BY days.day, 2
            """;
        var rows = await db.ReadAsync(sql, r => (Day: r.GetFieldValue<DateOnly>(0), Impact: (Impact)r.GetInt32(1), Count: (int)r.GetInt64(2)), ct,
            [.. area.Parameters(), .. Days(from, to)]);
        return [.. Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .Select(from.AddDays)
            .Select(d => new DayCount(d, rows.Where(r => r.Day == d).ToDictionary(r => r.Impact, r => r.Count)))];
    }

    /// <summary>One work with its whole timeline, or null. Its impact and overrun flag are as of the newest data.</summary>
    public async Task<WorkDetail?> DetailAsync(string workReference, CancellationToken ct = default)
    {
        const string sql = $"""
            WITH as_of AS (SELECT coalesce(max(event_time), now()) AS t FROM events),
                 days AS (SELECT as_of.t AS t0, as_of.t + interval '1 microsecond' AS t1 FROM as_of),
                 area AS (SELECT NULL::geometry AS g, NULL::geometry AS line)
            SELECT {FeatureColumns}, w.highway_authority, w.permit_reference, w.permit_status, w.road_category
            FROM works w, days, as_of, area
            WHERE w.work_reference = @ref
            """;
        var found = await db.ReadAsync(sql, r => (Work: ReadFeature(r), Authority: r.GetString(15), Permit: Str(r, 16),
            PermitStatus: Str(r, 17), RoadCategory: r.IsDBNull(18) ? (int?)null : r.GetInt32(18)), ct, new NpgsqlParameter("ref", workReference));
        if (found.Count == 0) return null;

        var timeline = await db.ReadAsync("""
            SELECT s.effective_from, e.event_type, s.traffic_management, s.impact
            FROM work_states s JOIN events e ON e.event_reference = s.event_reference
            WHERE s.work_reference = @ref
            ORDER BY s.effective_from, s.event_reference
            """, r => new WorkStateChange(Time(r, 0)!.Value, r.GetString(1), Str(r, 2), (Impact)r.GetInt32(3)), ct,
            new NpgsqlParameter("ref", workReference));

        var (work, authority, permit, permitStatus, roadCategory) = found[0];
        return new WorkDetail(work, authority, permit, permitStatus, roadCategory, timeline);
    }

    public async Task<Summary> SummaryAsync(CancellationToken ct = default)
    {
        var (events, works, latest) = (await db.ReadAsync("""
            SELECT (SELECT count(*) FROM events), (SELECT count(*) FROM works), (SELECT max(event_time) FROM events)
            """, r => (r.GetInt64(0), r.GetInt64(1), Time(r, 2)), ct))[0];
        var authorities = await db.ReadAsync("""
            SELECT highway_authority, highway_authority_swa_code, n, ST_XMin(e), ST_YMin(e), ST_XMax(e), ST_YMax(e)
            FROM (SELECT highway_authority, highway_authority_swa_code, count(*) AS n,
                         ST_Transform(ST_SetSRID(ST_Extent(location)::geometry, 27700), 4326) AS e
                  FROM works GROUP BY highway_authority, highway_authority_swa_code) a
            ORDER BY 3 DESC, 1
            """, r => new AuthorityExtent(r.GetString(0), r.GetString(1), r.GetInt64(2),
                r.IsDBNull(3) ? null : new LonLatBounds(r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6))), ct);
        return new Summary(events, works, latest, authorities);
    }

    private static WorkFeature ReadFeature(NpgsqlDataReader r) => new(
        r.GetString(0), Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4), (Impact)r.GetInt32(5), Str(r, 6), Str(r, 7),
        Time(r, 8), Time(r, 9), Time(r, 10), Time(r, 11), r.GetBoolean(12), r.GetString(13),
        r.IsDBNull(14) ? null : r.GetDouble(14));

    private static NpgsqlParameter[] Days(DateOnly from, DateOnly to) =>
        [new("from", from.ToDateTime(TimeOnly.MinValue)), new("to", to.ToDateTime(TimeOnly.MinValue))];


    private static string? Str(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static DateTimeOffset? Time(NpgsqlDataReader r, int i) =>
        r.IsDBNull(i) ? null : new DateTimeOffset(r.GetFieldValue<DateTime>(i), TimeSpan.Zero);
}
