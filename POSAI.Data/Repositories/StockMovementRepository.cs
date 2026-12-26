using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public sealed class StockMovementRepository : IStockMovementRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public StockMovementRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<IReadOnlyList<StockMovement>> GetForMedicineAsync(int medicineId, int limit = 200)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<StockMovement>(@"
            SELECT * FROM StockMovements
             WHERE MedicineId = @M
             ORDER BY MovedAt DESC
             LIMIT @L;", new { M = medicineId, L = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<NearExpiryRow>> GetNearExpiryAsync(int withinDays = 90)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT b.Id            AS BatchId,
                   m.Id            AS MedicineId,
                   m.Name          AS MedicineName,
                   b.BatchNo       AS BatchNo,
                   b.ExpiryDate    AS ExpiryDate,
                   b.QuantityOnHand AS QuantityOnHand
              FROM Batches b
              JOIN Medicines m ON m.Id = b.MedicineId
             WHERE b.QuantityOnHand > 0
               AND date(b.ExpiryDate) <= date('now', '+' || @Days || ' days')
             ORDER BY b.ExpiryDate ASC;";
        var rows = await conn.QueryAsync<NearExpiryRow>(sql, new { Days = withinDays }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<LowStockRow>> GetLowStockAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT m.Id            AS MedicineId,
                   m.Name          AS MedicineName,
                   m.Barcode       AS Barcode,
                   m.ReorderLevel  AS ReorderLevel,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id), 0) AS TotalOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) < date('now')), 0) AS ExpiredOnHand
              FROM Medicines m
             WHERE m.IsActive = 1
             ORDER BY m.Name COLLATE NOCASE;";
        var rows = await conn.QueryAsync<LowStockRow>(sql).ConfigureAwait(false);
        return rows
            .Where(r => r.ActiveOnHand <= r.ReorderLevel)
            .OrderBy(r => r.ActiveOnHand)
            .ToList();
    }

    public async Task<IReadOnlyList<NearExpiryRow>> GetAllBatchesAsync(string query)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        const string sql = @"
            SELECT b.Id            AS BatchId,
                   m.Id            AS MedicineId,
                   m.Name          AS MedicineName,
                   b.BatchNo       AS BatchNo,
                   b.ExpiryDate    AS ExpiryDate,
                   b.QuantityOnHand AS QuantityOnHand
              FROM Batches b
              JOIN Medicines m ON m.Id = b.MedicineId
             WHERE (m.Name LIKE @Q COLLATE NOCASE OR b.BatchNo LIKE @Q COLLATE NOCASE)
             ORDER BY m.Name COLLATE NOCASE, b.ExpiryDate ASC;";
        var rows = await conn.QueryAsync<NearExpiryRow>(sql, new { Q = like }).ConfigureAwait(false);
        return rows.ToList();
    }
}
