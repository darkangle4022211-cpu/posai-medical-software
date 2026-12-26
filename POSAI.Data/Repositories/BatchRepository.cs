using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public sealed class BatchRepository : IBatchRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public BatchRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Batch?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Batch>(
            "SELECT * FROM Batches WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Batch>> GetBatchesForMedicineAsync(int medicineId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Batch>(
            "SELECT * FROM Batches WHERE MedicineId = @M ORDER BY ExpiryDate ASC, Id ASC;",
            new { M = medicineId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task DecrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty)
    {
        if (qty <= 0) return;
        const string sql = @"
            UPDATE Batches
               SET QuantityOnHand = QuantityOnHand - @Q,
                   UpdatedAt      = datetime('now')
             WHERE Id = @Id
               AND QuantityOnHand >= @Q;";
        var n = await conn.ExecuteAsync(sql, new { Q = qty, Id = batchId }, tx).ConfigureAwait(false);
        if (n == 0)
            throw new InvalidOperationException(
                $"Insufficient stock in batch {batchId}: tried to take {qty} but the row was either missing or short.");
    }

    public async Task IncrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty)
    {
        if (qty <= 0) return;
        const string sql = @"
            UPDATE Batches
               SET QuantityOnHand = QuantityOnHand + @Q,
                   UpdatedAt      = datetime('now')
             WHERE Id = @Id;";
        await conn.ExecuteAsync(sql, new { Q = qty, Id = batchId }, tx).ConfigureAwait(false);
    }

    public async Task<int> InsertAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b)
    {
        const string sql = @"
            INSERT INTO Batches (MedicineId, SupplierId, BatchNo, ExpiryDate, QuantityOnHand,
                                 PurchasePrice, MRP, PaymentMethod, CreatedAt, UpdatedAt)
            VALUES (@MedicineId, @SupplierId, @BatchNo, @ExpiryDate, @QuantityOnHand,
                    @PurchasePrice, @MRP, @PaymentMethod, datetime('now'), datetime('now'));
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, b, tx).ConfigureAwait(false);
    }

    public async Task UpdateAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b)
    {
        const string sql = @"
            UPDATE Batches
               SET MedicineId     = @MedicineId,
                   SupplierId     = @SupplierId,
                   BatchNo        = @BatchNo,
                   ExpiryDate     = @ExpiryDate,
                   QuantityOnHand = @QuantityOnHand,
                   PurchasePrice  = @PurchasePrice,
                   MRP            = @MRP,
                   PaymentMethod  = @PaymentMethod,
                   UpdatedAt      = datetime('now')
             WHERE Id = @Id;";
        await conn.ExecuteAsync(sql, b, tx).ConfigureAwait(false);
    }

    public async Task<int> InsertAsync(Batch b)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await InsertAsync(conn, null, b).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Batch b)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await UpdateAsync(conn, null, b).ConfigureAwait(false);
    }
}
