using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Roadwatch.Data;

/// <summary>
/// Plain Npgsql commands on the context's connection, for the spatial SQL that EF can't express well.
/// EF still owns the connection's lifetime and the schema.
/// </summary>
internal static class RawSql
{
    public static async Task<List<T>> ReadAsync<T>(this RoadwatchDb db, string sql, Func<NpgsqlDataReader, T> map,
        CancellationToken ct, params NpgsqlParameter[] ps)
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

    public static async Task<int> ExecAsync(this RoadwatchDb db, string sql, CancellationToken ct, params NpgsqlParameter[] ps)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
            cmd.Parameters.AddRange(ps);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
