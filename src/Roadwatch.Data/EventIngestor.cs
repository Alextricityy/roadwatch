using Microsoft.EntityFrameworkCore;
using NetTopologySuite.IO;
using Npgsql;
using NpgsqlTypes;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Data;

public sealed record IngestItem(StreetManagerEvent Event, PermitSnapshot? Permit);

/// <param name="Received">Events in the batch.</param>
/// <param name="NewEvents">Events not seen before.</param>
/// <param name="WorksChanged">Works inserted or moved to a newer snapshot.</param>
public sealed record IngestResult(int Received, int NewEvents, int WorksChanged)
{
    public static IngestResult operator +(IngestResult a, IngestResult b) =>
        new(a.Received + b.Received, a.NewEvents + b.NewEvents, a.WorksChanged + b.WorksChanged);

    public static IngestResult Add(IngestResult a, IngestResult b) => a + b;
}

/// <summary>
/// Writes a batch of events in one transaction: append any new events to the log, then move each work to its newest
/// snapshot. Safe to repeat (events are keyed by DfT's reference) and order-independent (a work only ever moves
/// forward in (event_time, event_reference)), so the archive and the live feed can overlap freely.
/// Uses binary COPY into temp tables and two set-based statements: a permit month is about a million events.
/// </summary>
public sealed class EventIngestor(RoadwatchDb db)
{
    private static readonly WKBWriter Wkb = new();

    public async Task<IngestResult> IngestAsync(IReadOnlyCollection<IngestItem> items, string source, CancellationToken ct = default)
    {
        if (items.Count == 0) return new IngestResult(0, 0, 0);

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var tx = await conn.BeginTransactionAsync(ct);

            await ExecAsync(conn, """
                CREATE TEMP TABLE incoming_events (
                    event_reference bigint, event_type text, object_type text, object_reference text,
                    work_reference text, event_time timestamptz, payload jsonb) ON COMMIT DROP;
                CREATE TEMP TABLE incoming_works (
                    work_reference text, permit_reference text, highway_authority text, highway_authority_swa_code text,
                    promoter text, promoter_swa_code text, street_name text, town text, area_name text, usrn text,
                    road_category integer, work_category text, traffic_management text, current_traffic_management text,
                    work_status text, permit_status text, impact integer,
                    planned_start timestamptz, planned_end timestamptz, actual_start timestamptz, actual_end timestamptz,
                    location_wkb bytea, last_event_reference bigint, last_event_time timestamptz) ON COMMIT DROP;
                """, ct);

            await CopyEventsAsync(conn, items, ct);
            await CopyWorksAsync(conn, items, ct);

            var newEvents = await ExecAsync(conn, """
                INSERT INTO events (event_reference, event_type, object_type, object_reference, work_reference, event_time, payload, source)
                SELECT event_reference, event_type, object_type, object_reference, work_reference, event_time, payload, @source
                FROM incoming_events
                ON CONFLICT (event_reference) DO NOTHING;
                """, ct, new NpgsqlParameter("source", source));

            // DISTINCT ON keeps one row per work (ON CONFLICT can't touch the same row twice in one statement);
            // the WHERE stops an older snapshot overwriting a newer one.
            var worksChanged = await ExecAsync(conn, """
                INSERT INTO works (
                    work_reference, permit_reference, highway_authority, highway_authority_swa_code, promoter, promoter_swa_code,
                    street_name, town, area_name, usrn, road_category, work_category, traffic_management, current_traffic_management,
                    work_status, permit_status, impact, planned_start, planned_end, actual_start, actual_end, location,
                    last_event_reference, last_event_time)
                SELECT DISTINCT ON (work_reference)
                    work_reference, permit_reference, highway_authority, highway_authority_swa_code, promoter, promoter_swa_code,
                    street_name, town, area_name, usrn, road_category, work_category, traffic_management, current_traffic_management,
                    work_status, permit_status, impact, planned_start, planned_end, actual_start, actual_end,
                    ST_GeomFromWKB(location_wkb, 27700), last_event_reference, last_event_time
                FROM incoming_works
                ORDER BY work_reference, last_event_time DESC, last_event_reference DESC
                ON CONFLICT (work_reference) DO UPDATE SET
                    permit_reference = EXCLUDED.permit_reference,
                    highway_authority = EXCLUDED.highway_authority,
                    highway_authority_swa_code = EXCLUDED.highway_authority_swa_code,
                    promoter = EXCLUDED.promoter,
                    promoter_swa_code = EXCLUDED.promoter_swa_code,
                    street_name = EXCLUDED.street_name,
                    town = EXCLUDED.town,
                    area_name = EXCLUDED.area_name,
                    usrn = EXCLUDED.usrn,
                    road_category = EXCLUDED.road_category,
                    work_category = EXCLUDED.work_category,
                    traffic_management = EXCLUDED.traffic_management,
                    current_traffic_management = EXCLUDED.current_traffic_management,
                    work_status = EXCLUDED.work_status,
                    permit_status = EXCLUDED.permit_status,
                    impact = EXCLUDED.impact,
                    planned_start = EXCLUDED.planned_start,
                    planned_end = EXCLUDED.planned_end,
                    actual_start = EXCLUDED.actual_start,
                    actual_end = EXCLUDED.actual_end,
                    location = EXCLUDED.location,
                    last_event_reference = EXCLUDED.last_event_reference,
                    last_event_time = EXCLUDED.last_event_time
                WHERE (works.last_event_time, works.last_event_reference) < (EXCLUDED.last_event_time, EXCLUDED.last_event_reference);
                """, ct);

            // Every snapshot is also a point on the work's timeline, so its impact can be found for any day.
            // From the staging table rather than only new events, so replaying the archive backfills it.
            await ExecAsync(conn, """
                INSERT INTO work_states (event_reference, work_reference, effective_from, traffic_management, impact)
                SELECT DISTINCT ON (last_event_reference)
                    last_event_reference, work_reference, last_event_time, coalesce(current_traffic_management, traffic_management), impact
                FROM incoming_works
                ORDER BY last_event_reference
                ON CONFLICT (event_reference) DO NOTHING;
                """, ct);

            await tx.CommitAsync(ct);
            return new IngestResult(items.Count, newEvents, worksChanged);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task CopyEventsAsync(NpgsqlConnection conn, IReadOnlyCollection<IngestItem> items, CancellationToken ct)
    {
        await using var w = await conn.BeginBinaryImportAsync(
            "COPY incoming_events (event_reference, event_type, object_type, object_reference, work_reference, event_time, payload) FROM STDIN (FORMAT BINARY)", ct);
        foreach (var (e, permit) in items)
        {
            await w.StartRowAsync(ct);
            await w.WriteAsync(e.EventReference, NpgsqlDbType.Bigint, ct);
            await w.WriteAsync(e.EventType, NpgsqlDbType.Text, ct);
            await w.WriteAsync(e.ObjectType, NpgsqlDbType.Text, ct);
            await w.WriteAsync(e.ObjectReference, NpgsqlDbType.Text, ct);
            await TextAsync(w, permit?.WorkReference, ct);
            await w.WriteAsync(e.EventTime.ToUniversalTime(), NpgsqlDbType.TimestampTz, ct);
            await w.WriteAsync(e.Json, NpgsqlDbType.Jsonb, ct);
        }
        await w.CompleteAsync(ct);
    }

    private static async Task CopyWorksAsync(NpgsqlConnection conn, IReadOnlyCollection<IngestItem> items, CancellationToken ct)
    {
        await using var w = await conn.BeginBinaryImportAsync("""
            COPY incoming_works (
                work_reference, permit_reference, highway_authority, highway_authority_swa_code, promoter, promoter_swa_code,
                street_name, town, area_name, usrn, road_category, work_category, traffic_management, current_traffic_management,
                work_status, permit_status, impact, planned_start, planned_end, actual_start, actual_end, location_wkb,
                last_event_reference, last_event_time) FROM STDIN (FORMAT BINARY)
            """, ct);
        foreach (var p in items.Select(i => i.Permit).OfType<PermitSnapshot>())
        {
            await w.StartRowAsync(ct);
            await w.WriteAsync(p.WorkReference, NpgsqlDbType.Text, ct);
            await TextAsync(w, p.PermitReference, ct);
            await w.WriteAsync(p.HighwayAuthority, NpgsqlDbType.Text, ct);
            await w.WriteAsync(p.HighwayAuthoritySwaCode, NpgsqlDbType.Text, ct);
            await TextAsync(w, p.Promoter, ct);
            await TextAsync(w, p.PromoterSwaCode, ct);
            await TextAsync(w, p.StreetName, ct);
            await TextAsync(w, p.Town, ct);
            await TextAsync(w, p.AreaName, ct);
            await TextAsync(w, p.Usrn, ct);
            if (p.RoadCategory is { } rc) await w.WriteAsync(rc, NpgsqlDbType.Integer, ct); else await w.WriteNullAsync(ct);
            await TextAsync(w, p.WorkCategory, ct);
            await TextAsync(w, p.TrafficManagement, ct);
            await TextAsync(w, p.CurrentTrafficManagement, ct);
            await TextAsync(w, p.WorkStatus, ct);
            await TextAsync(w, p.PermitStatus, ct);
            await w.WriteAsync((int)p.Impact, NpgsqlDbType.Integer, ct);
            await TimeAsync(w, p.PlannedStart, ct);
            await TimeAsync(w, p.PlannedEnd, ct);
            await TimeAsync(w, p.ActualStart, ct);
            await TimeAsync(w, p.ActualEnd, ct);
            if (p.Location is { } g) await w.WriteAsync(Wkb.Write(g), NpgsqlDbType.Bytea, ct); else await w.WriteNullAsync(ct);
            await w.WriteAsync(p.EventReference, NpgsqlDbType.Bigint, ct);
            await w.WriteAsync(p.EventTime.ToUniversalTime(), NpgsqlDbType.TimestampTz, ct);
        }
        await w.CompleteAsync(ct);
    }

    private static Task TextAsync(NpgsqlBinaryImporter w, string? v, CancellationToken ct) =>
        v is null ? w.WriteNullAsync(ct) : w.WriteAsync(v, NpgsqlDbType.Text, ct);

    private static Task TimeAsync(NpgsqlBinaryImporter w, DateTimeOffset? v, CancellationToken ct) =>
        v is { } t ? w.WriteAsync(t.ToUniversalTime(), NpgsqlDbType.TimestampTz, ct) : w.WriteNullAsync(ct);

    private static async Task<int> ExecAsync(NpgsqlConnection conn, string sql, CancellationToken ct, params NpgsqlParameter[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddRange(ps);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
