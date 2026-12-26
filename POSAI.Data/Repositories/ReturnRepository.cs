using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Core.Enums;
using POSAI.Data.Database;

namespace POSAI.Data.Repositories;

public sealed class ReturnRepository : IReturnRepository
{
    private readonly SqliteConnectionFactory _factory;
    private readonly IBatchRepository        _batches;
    private readonly ICustomerRepository     _customers;
    private readonly ISettingsRepository     _settings;

    public ReturnRepository(
        SqliteConnectionFactory factory,
        IBatchRepository        batches,
        ICustomerRepository     customers,
        ISettingsRepository     settings)
    {
        _factory   = factory;
        _batches   = batches;
        _customers = customers;
        _settings  = settings;
    }

    public async Task<int> CommitReturnAsync(
        int originalInvoiceId, int? customerId,
        IReadOnlyList<ReturnLineRequest> lines, string? notes)
    {
        if (lines is null || lines.Count == 0)
            throw new InvalidOperationException("Return must have at least one line.");

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx   = (SqliteTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
        try
        {
            // 1. Generate return number atomically.
            var seqStr = await _settings.GetValueAsync(conn, tx, "NextReturnSeq").ConfigureAwait(false) ?? "1";
            var seq    = int.TryParse(seqStr, out var n) ? n : 1;
            var returnNo = $"RET-{DateTime.Today:yyyyMMdd}-{seq:D4}";

            // 2. Insert return header.
            var refundAmount = lines.Sum(l => Math.Round(l.UnitPrice * l.Quantity, 2));
            const string insHeader = @"
                INSERT INTO Returns (ReturnNo, OriginalInvoiceId, CustomerId, ReturnDate, RefundAmount, Notes)
                VALUES (@ReturnNo, @OriginalInvoiceId, @CustomerId, datetime('now'), @RefundAmount, @Notes);
                SELECT last_insert_rowid();";
            var returnId = await conn.ExecuteScalarAsync<int>(insHeader, new
            {
                ReturnNo          = returnNo,
                OriginalInvoiceId = originalInvoiceId,
                CustomerId        = customerId,
                RefundAmount      = refundAmount,
                Notes             = notes
            }, tx).ConfigureAwait(false);

            // 3. For each line: credit stock back to the ORIGINAL batch, log movement.
            foreach (var line in lines)
            {
                var targetBatchId = line.BatchId;
                if (targetBatchId is null)
                {
                    const string sqlFindBatch = @"
                        SELECT Id FROM Batches 
                         WHERE MedicineId = @MedicineId 
                         ORDER BY (QuantityOnHand > 0) DESC, ExpiryDate ASC, Id ASC 
                         LIMIT 1;";
                    var foundId = await conn.QuerySingleOrDefaultAsync<int?>(sqlFindBatch, new { MedicineId = line.MedicineId }, tx).ConfigureAwait(false);
                    if (foundId.HasValue)
                    {
                        targetBatchId = foundId.Value;
                    }
                }

                if (targetBatchId.HasValue)
                {
                    await _batches.IncrementQuantityAsync(conn, tx, targetBatchId.Value, line.Quantity).ConfigureAwait(false);
                }

                const string insItem = @"
                    INSERT INTO ReturnItems
                        (ReturnId, OriginalInvoiceItemId, MedicineId, BatchId, Quantity, UnitPrice, LineRefund)
                    VALUES
                        (@ReturnId, @OriginalInvoiceItemId, @MedicineId, @BatchId, @Quantity, @UnitPrice, @LineRefund);
                    SELECT last_insert_rowid();";
                await conn.ExecuteScalarAsync<int>(insItem, new
                {
                    ReturnId              = returnId,
                    OriginalInvoiceItemId = line.OriginalInvoiceItemId,
                    MedicineId            = line.MedicineId,
                    BatchId               = targetBatchId,
                    Quantity              = line.Quantity,
                    UnitPrice             = line.UnitPrice,
                    LineRefund            = Math.Round(line.UnitPrice * line.Quantity, 2)
                }, tx).ConfigureAwait(false);

                const string insMove = @"
                    INSERT INTO StockMovements
                        (MedicineId, BatchId, MovementType, QuantityDelta, ReferenceType, ReferenceId, Notes, MovedAt)
                    VALUES
                        (@MedicineId, @BatchId, @MovementType, @QuantityDelta, @ReferenceType, @ReferenceId, @Notes, datetime('now'));";
                await conn.ExecuteAsync(insMove, new
                {
                    MedicineId    = line.MedicineId,
                    BatchId       = targetBatchId,
                    MovementType  = StockMovementType.Return.ToString(),
                    QuantityDelta = line.Quantity,
                    ReferenceType = StockReferenceType.Return.ToString(),
                    ReferenceId   = returnId,
                    Notes         = $"Returned {line.Quantity} via {returnNo}"
                }, tx).ConfigureAwait(false);
            }

            // 4. Credit the customer's outstanding balance, if any.
            if (customerId.HasValue && refundAmount > 0m)
                await _customers.AdjustBalanceAsync(conn, tx, customerId.Value, -refundAmount).ConfigureAwait(false);

            // 5. Bump return sequence.
            await _settings.IncrementSequenceAsync(conn, tx, "NextReturnSeq").ConfigureAwait(false);

            await tx.CommitAsync().ConfigureAwait(false);
            return returnId;
        }
        catch
        {
            try { await tx.RollbackAsync().ConfigureAwait(false); } catch { }
            throw;
        }
    }

    public async Task<Return?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Return>(
            "SELECT * FROM Returns WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ReturnItem>> GetItemsForReturnAsync(int returnId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<ReturnItem>(
            "SELECT * FROM ReturnItems WHERE ReturnId = @R ORDER BY Id ASC;",
            new { R = returnId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Return>> GetRecentAsync(int limit = 100)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Return>(
            "SELECT * FROM Returns ORDER BY ReturnDate DESC LIMIT @L;",
            new { L = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<bool> IsInvoiceFullyReturnedAsync(int invoiceId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var hasRemaining = await conn.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (
                SELECT 1 
                  FROM InvoiceItems ii
                 WHERE ii.InvoiceId = @Id
                   AND (SELECT IFNULL(SUM(Quantity), 0) FROM ReturnItems WHERE OriginalInvoiceItemId = ii.Id) < ii.Quantity
            );", new { Id = invoiceId }).ConfigureAwait(false);
        return !hasRemaining;
    }

    public async Task<IReadOnlyList<ReturnSummaryItem>> GetTodayReturnsAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<ReturnSummaryItem>(@"
            SELECT r.ReturnNo,
                   i.InvoiceNo,
                   c.Name AS CustomerName,
                   r.ReturnDate,
                   r.RefundAmount,
                   r.Notes
              FROM Returns r
              JOIN Invoices i ON r.OriginalInvoiceId = i.Id
              LEFT JOIN Customers c ON r.CustomerId = c.Id
              ORDER BY r.ReturnDate DESC LIMIT 100;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ReturnItemDetail>> GetReturnItemsByNoAsync(string returnNo)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<ReturnItemDetail>(@"
            SELECT m.Name AS MedicineName,
                   b.BatchNo,
                   ri.Quantity,
                   ri.UnitPrice,
                   ri.LineRefund
              FROM ReturnItems ri
              JOIN Returns r ON ri.ReturnId = r.Id
              JOIN Medicines m ON ri.MedicineId = m.Id
              LEFT JOIN Batches b ON ri.BatchId = b.Id
             WHERE r.ReturnNo = @ReturnNo
             ORDER BY ri.Id ASC;", new { ReturnNo = returnNo }).ConfigureAwait(false);
        return rows.ToList();
    }
}
