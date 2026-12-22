using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Roadwatch.Core.Places;

namespace Roadwatch.Data;

/// <summary>A place found by a search: what it's called, what it is, where it is.</summary>
/// <param name="Detail">The town or county it's in, to tell apart places with the same name; null if there's none near.</param>
public sealed record PlaceMatch(string Name, string Kind, string? Detail, LonLat Point);

/// <summary>
/// Named places (OS Open Names and OpenStreetMap) searched in our own database (ADR 0011). What people type is often
/// where they live or work, so like postcodes (ADR 0010) it never goes to a third-party geocoder.
/// </summary>
public sealed class Places(RoadwatchDb db)
{
    /// <summary>Shorter search text than this matches too much to be useful (and a trigram index can't serve it).</summary>
    public const int MinQueryLength = 3;

    /// <summary>Words of a query beyond this are ignored.</summary>
    private const int MaxWords = 6;

    /// <summary>
    /// Words shorter than this are ignored: a one-letter word becomes a LIKE that matches much of the table, so a query
    /// of several of them ("a e i o s t") would make Postgres rank most of the places for one anonymous request.
    /// </summary>
    private const int MinWordLength = 2;

    /// <summary>Two results with the same name closer than this are one place listed twice (by both sources, say).</summary>
    private const double SamePlaceMetres = 500;

    /// <summary>
    /// How much nearer a place called exactly what's typed counts than one whose name only starts with it. Not
    /// infinitely: "southam", typed on the way to "southampton", shouldn't put Southam 140 km away first.
    /// </summary>
    private const int ExactBoost = 4;

    /// <summary>
    /// Shorter text than this isn't searched for by likeness: with so few trigrams, most of what's alike is noise.
    /// </summary>
    private const int MinFuzzyLength = 5;

    /// <summary>
    /// Replaces every place with these, in one transaction. Searches wait while it runs (a few minutes, when the
    /// importer is asked to). Returns places loaded.
    /// </summary>
    public async Task<int> ReplaceAllAsync(IEnumerable<GazetteerEntry> places, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var tx = await conn.BeginTransactionAsync(ct);
            await conn.ExecAsync("""
                CREATE TEMP TABLE incoming_places (name text, name_key text, search text, kind text, locality text,
                    weight smallint, x double precision, y double precision, srid int) ON COMMIT DROP
                """, ct);

            await using (var w = await conn.BeginBinaryImportAsync(
                "COPY incoming_places (name, name_key, search, kind, locality, weight, x, y, srid) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var p in places)
                {
                    var key = PlaceText.Key(p.Name);
                    if (key.Length == 0) continue;
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(p.Name, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(key, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(PlaceText.Search(p.Name, p.Also), NpgsqlDbType.Text, ct);
                    await w.WriteAsync(p.Kind, NpgsqlDbType.Text, ct);
                    if (p.Locality is null) await w.WriteNullAsync(ct);
                    else await w.WriteAsync(p.Locality, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(p.Weight, NpgsqlDbType.Smallint, ct);
                    await w.WriteAsync(p.X, NpgsqlDbType.Double, ct);
                    await w.WriteAsync(p.Y, NpgsqlDbType.Double, ct);
                    await w.WriteAsync(p.Srid, NpgsqlDbType.Integer, ct);
                }
                await w.CompleteAsync(ct);
            }

            await conn.ExecAsync("TRUNCATE places RESTART IDENTITY", ct);
            var loaded = await conn.ExecAsync("""
                INSERT INTO places (name, name_key, search, kind, locality, weight, location)
                SELECT name, name_key, search, kind, locality, weight,
                       CASE WHEN srid = 27700 THEN ST_SetSRID(ST_MakePoint(x, y), 27700)
                            ELSE ST_Transform(ST_SetSRID(ST_MakePoint(x, y), srid), 27700) END
                FROM incoming_places
                """, ct);
            await tx.CommitAsync(ct);
            await conn.ExecAsync("ANALYZE places", ct);
            return loaded;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Places whose words start with what's typed, best first: names that start with it, then names with every typed
    /// word in them, then places found by another name (a brand, an operator). Within each, nearest
    /// <paramref name="near"/> first, with settlements reaching further (a city 30 km away before a street 3 km away)
    /// and the exact name a little further (car parks a little less far); with no <paramref name="near"/>, the biggest
    /// places first. A road listed in several sections by OS shows once. When nothing matches, places spelt nearly like
    /// what's typed ("macdonalds"), most alike first.
    /// </summary>
    public async Task<IReadOnlyList<PlaceMatch>> SearchAsync(string typed, LonLat? near, int limit = 8, CancellationToken ct = default)
    {
        var key = PlaceText.Key(typed.Length > PlaceText.MaxQueryLength ? typed[..PlaceText.MaxQueryLength] : typed);
        if (key.Length < MinQueryLength) return [];
        var words = key.Split(' ').Where(w => w.Length >= MinWordLength).Take(MaxWords).ToArray();
        if (words.Length == 0) return [];

        var ps = new List<NpgsqlParameter> { new("q", key), new("prefix", key + "%"), new("take", limit * 4), new("parking", OsmPlaces.Parking) };
        // Keys are only letters, digits and spaces, so nothing in them means anything to LIKE.
        ps.AddRange(words.Select((w, i) => new NpgsqlParameter($"w{i}", $"% {w}%")));
        var inSearch = string.Join(" AND ", words.Select((_, i) => $"search LIKE @w{i}"));
        var inName = string.Join(" AND ", words.Select((_, i) => $"' ' || name_key LIKE @w{i}"));
        string rank;
        if (near is { } n)
        {
            ps.Add(new NpgsqlParameter("lon", n.Lon));
            ps.Add(new NpgsqlParameter("lat", n.Lat));
            // A car park counts as three times as far: it's rarely what's meant, even when it's nearest.
            const string distance = "ST_Distance(location, ST_Transform(ST_SetSRID(ST_MakePoint(@lon, @lat), 4326), 27700)) / weight"
                                    + " * CASE WHEN kind = @parking THEN 3 ELSE 1 END";
            rank = $"CASE WHEN name_key = @q THEN {distance} / {ExactBoost} ELSE {distance} END";
        }
        else rank = $"-weight::float8 * CASE WHEN name_key = @q THEN {ExactBoost} ELSE 1 END";

        var rows = await FindAsync(inSearch, $"CASE WHEN name_key LIKE @prefix THEN 0 WHEN {inName} THEN 1 ELSE 2 END");
        if (rows.Count == 0 && key.Length >= MinFuzzyLength)
        {
            // <% is pg_trgm's word similarity (0.6 or more), served by the same trigram index as the LIKEs. As with those,
            // places alike by their own name come before places alike by another.
            rows = await FindAsync("@q <% search", "round((10 * (1 - word_similarity(@q, search)))::numeric)::int + CASE WHEN @q <% name_key THEN 0 ELSE 10 END");
        }

        Task<List<(PlaceMatch Match, string Key, double E, double N)>> FindAsync(string where, string tier) => db.ReadAsync($"""
            WITH m AS (
              SELECT name, name_key, kind, locality, location,
                     {tier} AS tier,
                     {rank} AS rank
              FROM places
              WHERE {where}
              ORDER BY tier, rank, name
              LIMIT @take
            )
            SELECT m.name, m.name_key, m.kind,
                   coalesce(m.locality, (SELECT s.name FROM places s WHERE s.weight > 1 ORDER BY s.location <-> m.location LIMIT 1)),
                   ST_X(g), ST_Y(g), ST_X(m.location), ST_Y(m.location)
            FROM m CROSS JOIN LATERAL ST_Transform(m.location, 4326) AS g
            ORDER BY m.tier, m.rank, m.name
            """,
            r => (Match: new PlaceMatch(r.GetString(0), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                    new LonLat(Math.Round(r.GetDouble(4), 6), Math.Round(r.GetDouble(5), 6))),
                Key: r.GetString(1), E: r.GetDouble(6), N: r.GetDouble(7)),
            ct, [.. ps.Select(p => p.Clone())]);

        // One place listed twice keeps its better-ranked listing, except that a shop beats its own car park (OSM
        // often names a car park after the shop it serves: "IKEA").
        var kept = new List<(PlaceMatch Match, string Key, double E, double N)>();
        foreach (var row in rows)
        {
            var same = kept.FindIndex(k => k.Key == row.Key && (double.Hypot(k.E - row.E, k.N - row.N) < SamePlaceMetres ||
                                                                 k.Match.Kind == OpenNames.Road && row.Match.Kind == OpenNames.Road && k.Match.Detail == row.Match.Detail));
            if (same < 0) kept.Add(row);
            else if (kept[same].Match.Kind == OsmPlaces.Parking && row.Match.Kind != OsmPlaces.Parking) kept[same] = row;
        }
        return [.. kept.Take(limit).Select(k => k.Match)];
    }
}
