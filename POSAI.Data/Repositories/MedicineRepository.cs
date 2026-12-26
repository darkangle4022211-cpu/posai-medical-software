using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public sealed class MedicineRepository : IMedicineRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public MedicineRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Medicine?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Medicine>(
            "SELECT * FROM Medicines WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<Medicine?> GetByBarcodeAsync(string barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode)) return null;
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QueryFirstOrDefaultAsync<Medicine?>(
            "SELECT * FROM Medicines WHERE Barcode = @B COLLATE NOCASE LIMIT 1;",
            new { B = barcode.Trim() }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Medicine>> SearchAsync(string query, int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        var rows = await conn.QueryAsync<Medicine>(@"
            SELECT * FROM Medicines
             WHERE IsActive = 1
               AND (Name LIKE @Q COLLATE NOCASE
                    OR Barcode LIKE @Q COLLATE NOCASE
                    OR Manufacturer LIKE @Q COLLATE NOCASE
                    OR Composition LIKE @Q COLLATE NOCASE)
             ORDER BY Name COLLATE NOCASE
             LIMIT @Lim;", new { Q = like, Lim = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Medicine>> GetAllActiveAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Medicine>(
            "SELECT * FROM Medicines WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<int> InsertAsync(Medicine m)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Medicines (Name, Barcode, Manufacturer, Composition, PackSize, PackUnit, Category,
                                   PiecesPerPack, TaxRatePct, ReorderLevel, IsActive, CreatedAt, UpdatedAt)
            VALUES (@Name, @Barcode, @Manufacturer, @Composition, @PackSize, @PackUnit, @Category,
                    @PiecesPerPack, @TaxRatePct, @ReorderLevel, @IsActive, datetime('now'), datetime('now'));
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, m).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Medicine m)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            UPDATE Medicines
               SET Name = @Name, Barcode = @Barcode, Manufacturer = @Manufacturer,
                   Composition = @Composition, PackSize = @PackSize, PackUnit = @PackUnit,
                   Category = @Category, PiecesPerPack = @PiecesPerPack,
                   TaxRatePct = @TaxRatePct, ReorderLevel = @ReorderLevel, IsActive = @IsActive,
                   UpdatedAt = datetime('now')
             WHERE Id = @Id;";
        await conn.ExecuteAsync(sql, m).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(int id, bool active)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Medicines SET IsActive = @A, UpdatedAt = datetime('now') WHERE Id = @Id;",
            new { A = active ? 1 : 0, Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MedicineSearchResult>> SearchWithStockAsync(string query, int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        const string sql = @"
            SELECT m.Id            AS MedicineId,
                   m.Name          AS Name,
                   m.Barcode       AS Barcode,
                   m.Manufacturer  AS Manufacturer,
                   m.Composition   AS Composition,
                   m.Category      AS Category,
                   IFNULL((SELECT MRP FROM Batches WHERE MedicineId = m.Id ORDER BY (QuantityOnHand > 0) DESC, ExpiryDate ASC, Id ASC LIMIT 1), 0) AS MRP,
                   m.TaxRatePct    AS TaxRatePct,
                   m.PiecesPerPack AS PiecesPerPack,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id), 0) AS TotalOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) >= date('now')), 0) AS AvailableOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) < date('now')), 0) AS ExpiredOnHand,
                   (SELECT MIN(ExpiryDate) FROM Batches WHERE MedicineId = m.Id AND QuantityOnHand > 0) AS EarliestExpiry
              FROM Medicines m
             WHERE m.IsActive = 1
               AND (m.Name LIKE @Q COLLATE NOCASE
                    OR m.Barcode LIKE @Q COLLATE NOCASE
                    OR m.Manufacturer LIKE @Q COLLATE NOCASE
                    OR m.Composition LIKE @Q COLLATE NOCASE)
             ORDER BY m.Name COLLATE NOCASE
             LIMIT @Lim;";
        var rows = await conn.QueryAsync<MedicineSearchResult>(sql, new { Q = like, Lim = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<(IReadOnlyList<MedicineSearchResult> Items, int TotalCount)> SearchWithStockPagedAsync(string query, string category, int page, int pageSize)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        var cat = string.IsNullOrWhiteSpace(category) ? "All" : category;
        int offset = (page - 1) * pageSize;
        if (offset < 0) offset = 0;

        const string sql = @"
            SELECT COUNT(*)
              FROM Medicines m
             WHERE m.IsActive = 1
               AND (@Cat = 'All' OR m.Category = @Cat COLLATE NOCASE)
               AND (m.Name LIKE @Q COLLATE NOCASE
                    OR m.Barcode LIKE @Q COLLATE NOCASE
                    OR m.Manufacturer LIKE @Q COLLATE NOCASE
                    OR m.Composition LIKE @Q COLLATE NOCASE);

            SELECT m.Id            AS MedicineId,
                   m.Name          AS Name,
                   m.Barcode       AS Barcode,
                   m.Manufacturer  AS Manufacturer,
                   m.Composition   AS Composition,
                   m.Category      AS Category,
                   IFNULL((SELECT MRP FROM Batches WHERE MedicineId = m.Id ORDER BY (QuantityOnHand > 0) DESC, ExpiryDate ASC, Id ASC LIMIT 1), 0) AS MRP,
                   m.TaxRatePct    AS TaxRatePct,
                   m.PiecesPerPack AS PiecesPerPack,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id), 0) AS TotalOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) >= date('now')), 0) AS AvailableOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) < date('now')), 0) AS ExpiredOnHand,
                   (SELECT MIN(ExpiryDate) FROM Batches WHERE MedicineId = m.Id AND QuantityOnHand > 0) AS EarliestExpiry
              FROM Medicines m
             WHERE m.IsActive = 1
               AND (@Cat = 'All' OR m.Category = @Cat COLLATE NOCASE)
               AND (m.Name LIKE @Q COLLATE NOCASE
                    OR m.Barcode LIKE @Q COLLATE NOCASE
                    OR m.Manufacturer LIKE @Q COLLATE NOCASE
                    OR m.Composition LIKE @Q COLLATE NOCASE)
             ORDER BY m.Name COLLATE NOCASE
             LIMIT @Lim OFFSET @Off;";

        using var multi = await conn.QueryMultipleAsync(sql, new { Q = like, Cat = cat, Lim = pageSize, Off = offset }).ConfigureAwait(false);
        var totalCount = await multi.ReadFirstAsync<int>().ConfigureAwait(false);
        var items = (await multi.ReadAsync<MedicineSearchResult>().ConfigureAwait(false)).ToList();

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<MedicineSearchResult>> GetSoldOutItemsAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT m.Id            AS MedicineId,
                   m.Name          AS Name,
                   m.Barcode       AS Barcode,
                   m.Manufacturer  AS Manufacturer,
                   m.Composition   AS Composition,
                   m.Category      AS Category,
                   IFNULL((SELECT MRP FROM Batches WHERE MedicineId = m.Id ORDER BY (QuantityOnHand > 0) DESC, ExpiryDate ASC, Id ASC LIMIT 1), 0) AS MRP,
                   m.TaxRatePct    AS TaxRatePct,
                   m.PiecesPerPack AS PiecesPerPack,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id), 0) AS TotalOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) >= date('now')), 0) AS AvailableOnHand,
                   IFNULL((SELECT SUM(QuantityOnHand) FROM Batches WHERE MedicineId = m.Id AND date(ExpiryDate) < date('now')), 0) AS ExpiredOnHand,
                   (SELECT MIN(ExpiryDate) FROM Batches WHERE MedicineId = m.Id AND QuantityOnHand > 0) AS EarliestExpiry
              FROM Medicines m
             WHERE m.IsActive = 1
               AND AvailableOnHand <= 0
             ORDER BY m.Name COLLATE NOCASE;";
        var rows = await conn.QueryAsync<MedicineSearchResult>(sql).ConfigureAwait(false);
        return rows.ToList();
    }
}
