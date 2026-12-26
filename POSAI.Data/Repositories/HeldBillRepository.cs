using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public sealed class HeldBillRepository : IHeldBillRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public HeldBillRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<int> InsertAsync(SqliteConnection conn, SqliteTransaction tx, HeldBill h)
    {
        const string sql = @"
            INSERT INTO HeldBills (Label, CartJson, CustomerId, HeldAt)
            VALUES (@Label, @CartJson, @CustomerId, datetime('now'));
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, h, tx).ConfigureAwait(false);
    }

    public async Task<int> InsertAsync(HeldBill h)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await InsertAsync(conn, null, h).ConfigureAwait(false);
    }

    public async Task<HeldBill?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<HeldBill>(
            "SELECT * FROM HeldBills WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<HeldBillSummary>> GetSummariesAsync(int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT h.Id            AS Id,
                   h.Label         AS Label,
                   h.HeldAt        AS HeldAt,
                   IFNULL(c.Name, '') AS CustomerName,
                   (SELECT COUNT(*) FROM json_each(h.CartJson, '$.Lines')) AS ItemCount,
                   IFNULL((SELECT SUM(CAST(json_extract(j.value,'$.LineTotal') AS REAL))
                             FROM json_each(h.CartJson, '$.Lines') AS j), 0.0) AS GrandTotal
              FROM HeldBills h
              LEFT JOIN Customers c ON c.Id = h.CustomerId
             ORDER BY h.HeldAt DESC
             LIMIT @L;";
        var rows = await conn.QueryAsync<HeldBillSummary>(sql, new { L = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task DeleteAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync("DELETE FROM HeldBills WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }
}
