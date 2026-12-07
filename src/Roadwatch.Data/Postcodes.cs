using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Roadwatch.Core.Postcodes;

namespace Roadwatch.Data;

/// <summary>A postcode and its centre, for a map.</summary>
public sealed record PostcodePlace(string Postcode, LonLat Point);

/// <summary>
/// Postcodes from OS Code-Point Open, looked up in our own database (ADR 0010). The postcodes people type are usually
/// their home and work, so like the points they draw (ADR 0008) they never go to a third-party geocoder.
/// </summary>
public sealed class Postcodes(RoadwatchDb db)
{
    /// <summary>
    /// Replaces every postcode with this release's, in one transaction: Code-Point Open drops terminated postcodes, so
    /// an upsert would keep them for ever. Lookups wait while it runs (a few seconds, once a quarter at most).
    /// </summary>
    /// <returns>Postcodes loaded.</returns>
    public async Task<int> ReplaceAllAsync(IEnumerable<PostcodePoint> postcodes, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conn = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var tx = await conn.BeginTransactionAsync(ct);
            await conn.ExecAsync("CREATE TEMP TABLE incoming_postcodes (postcode text, e double precision, n double precision) ON COMMIT DROP", ct);

            await using (var w = await conn.BeginBinaryImportAsync("COPY incoming_postcodes (postcode, e, n) FROM STDIN (FORMAT BINARY)", ct))
            {
                foreach (var p in postcodes)
                {
                    await w.StartRowAsync(ct);
                    await w.WriteAsync(p.Postcode, NpgsqlDbType.Text, ct);
                    await w.WriteAsync(p.Easting, NpgsqlDbType.Double, ct);
                    await w.WriteAsync(p.Northing, NpgsqlDbType.Double, ct);
                }
                await w.CompleteAsync(ct);
            }

            await conn.ExecAsync("TRUNCATE postcodes", ct);
            var loaded = await conn.ExecAsync("""
                INSERT INTO postcodes (postcode, location)
                SELECT DISTINCT ON (postcode) postcode, ST_SetSRID(ST_MakePoint(e, n), 27700)
                FROM incoming_postcodes ORDER BY postcode
                """, ct);
            await tx.CommitAsync(ct);
            return loaded;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>A postcode's centre in longitude and latitude; null if it isn't one we have, or isn't a postcode.</summary>
    public async Task<PostcodePlace?> FindAsync(string typed, CancellationToken ct = default)
    {
        if (Postcode.Normalise(typed) is not { } postcode) return null;
        var found = await db.ReadAsync("""
            SELECT ST_X(g), ST_Y(g) FROM (SELECT ST_Transform(location, 4326) AS g FROM postcodes WHERE postcode = @p) x
            """, r => new LonLat(Math.Round(r.GetDouble(0), 6), Math.Round(r.GetDouble(1), 6)), ct, new NpgsqlParameter("p", postcode));
        return found.Count == 0 ? null : new PostcodePlace(postcode, found[0]);
    }
}
