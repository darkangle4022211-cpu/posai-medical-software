using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Database;

namespace POSAI.Data.Services;

/// <summary>
/// FEFO = "First Expiry, First Out". Given a medicine and a requested quantity,
/// this allocator walks the available batches in <c>ExpiryDate ASC, Id ASC</c>
/// order and produces a list of batch slices that sum to (or fall short of) the
/// requested quantity.
///
/// All queries hit the <c>IX_Batches_Medicine_FEFO</c> index. This is a
/// read-only allocator — it does not mutate anything. The actual decrement
/// happens inside <c>InvoiceRepository.CommitInvoiceAsync</c> under a
/// <c>BEGIN IMMEDIATE</c> transaction so the walk and the decrement are
/// serialised correctly.
/// </summary>
public interface IFefoAllocator
{
    Task<FefoAllocationResult> AllocateAsync(SqliteConnection conn, int medicineId, int requestedQuantity);
    Task<IReadOnlyList<BatchWithMedicine>> GetExpiringBatchesAsync(SqliteConnection conn, int withinDays);
    Task<IReadOnlyList<BatchWithMedicine>> GetAllActiveBatchesForMedicineAsync(SqliteConnection conn, int medicineId);
}

public sealed class FefoAllocator : IFefoAllocator
{
    public async Task<FefoAllocationResult> AllocateAsync(SqliteConnection conn, int medicineId, int requestedQuantity)
    {
        const string sql = @"
            SELECT Id, MedicineId, SupplierId, BatchNo, ExpiryDate,
                   QuantityOnHand, PurchasePrice, MRP, CreatedAt, UpdatedAt
              FROM Batches
             WHERE MedicineId = @Mid 
               AND QuantityOnHand > 0 
               AND date(ExpiryDate) >= date('now')
             ORDER BY ExpiryDate ASC, Id ASC;";

        var rows = (await conn.QueryAsync<Batch>(sql, new { Mid = medicineId }).ConfigureAwait(false)).ToList();

        var result = new FefoAllocationResult { Requested = requestedQuantity };
        var remaining = requestedQuantity;
        foreach (var b in rows)
        {
            if (remaining <= 0) break;
            var take = System.Math.Min(remaining, b.QuantityOnHand);
            if (take <= 0) continue;

            // MRP and tax rate are loaded from Medicine in the call site, but for
            // allocation the unit price is simply the batch's MRP. Tax comes from
            // the medicine master, fetched by the caller and passed via the
            // CheckoutLineRequest at commit time. This method only decides
            // *which batches* and *how many units per batch*.
            result.Allocations.Add(new StockAllocation
            {
                BatchId       = b.Id,
                BatchNo       = b.BatchNo,
                ExpiryDate    = b.ExpiryDate,
                UnitPrice     = b.MRP,
                QuantityTaken = take
            });
            remaining -= take;
        }
        return result;
    }

    public async Task<IReadOnlyList<BatchWithMedicine>> GetExpiringBatchesAsync(SqliteConnection conn, int withinDays)
    {
        const string sqlBatches = @"
            SELECT Id, MedicineId, SupplierId, BatchNo, ExpiryDate,
                   QuantityOnHand, PurchasePrice, MRP, CreatedAt, UpdatedAt
              FROM Batches
             WHERE QuantityOnHand > 0
               AND date(ExpiryDate) <= date('now', '+' || @Days || ' days')
             ORDER BY ExpiryDate ASC;";
        var batches = (await conn.QueryAsync<Batch>(sqlBatches, new { Days = withinDays }).ConfigureAwait(false)).ToList();
        if (batches.Count == 0) return Array.Empty<BatchWithMedicine>();

        var medIds = batches.Select(b => b.MedicineId).Distinct().ToList();
        const string sqlMeds = "SELECT Id, Name, Barcode, Manufacturer, Composition, " +
                               "PackSize, PackUnit, TaxRatePct, ReorderLevel, IsActive, " +
                               "CreatedAt, UpdatedAt " +
                               "FROM Medicines WHERE Id IN @Ids;";
        var meds = (await conn.QueryAsync<Medicine>(sqlMeds, new { Ids = medIds }).ConfigureAwait(false))
            .ToDictionary(m => m.Id);

        return batches
            .Select(b => new BatchWithMedicine
            {
                Batch    = b,
                Medicine = meds.TryGetValue(b.MedicineId, out var m)
                            ? m
                            : new Medicine { Id = b.MedicineId, Name = "(unknown medicine)" }
            })
            .ToList();
    }

    public async Task<IReadOnlyList<BatchWithMedicine>> GetAllActiveBatchesForMedicineAsync(SqliteConnection conn, int medicineId)
    {
        const string sqlBatches = @"
            SELECT Id, MedicineId, SupplierId, BatchNo, ExpiryDate,
                   QuantityOnHand, PurchasePrice, MRP, CreatedAt, UpdatedAt
              FROM Batches
             WHERE MedicineId = @Mid
             ORDER BY ExpiryDate ASC;";
        var batches = (await conn.QueryAsync<Batch>(sqlBatches, new { Mid = medicineId }).ConfigureAwait(false)).ToList();
        if (batches.Count == 0) return Array.Empty<BatchWithMedicine>();

        const string sqlMed = @"
            SELECT Id, Name, Barcode, Manufacturer, Composition,
                   PackSize, PackUnit, TaxRatePct, ReorderLevel, IsActive,
                   CreatedAt, UpdatedAt
              FROM Medicines
             WHERE Id = @Mid;";
        var med = await conn.QuerySingleOrDefaultAsync<Medicine>(sqlMed, new { Mid = medicineId }).ConfigureAwait(false);
        if (med is null) return Array.Empty<BatchWithMedicine>();

        return batches.Select(b => new BatchWithMedicine { Batch = b, Medicine = med }).ToList();
    }
}
