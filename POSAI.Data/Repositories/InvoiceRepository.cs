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
using POSAI.Data.Services;

namespace POSAI.Data.Repositories;

public sealed class InvoiceRepository : IInvoiceRepository
{
    private readonly SqliteConnectionFactory _factory;
    private readonly IFefoAllocator         _fefo;
    private readonly IBatchRepository       _batches;
    private readonly ICustomerRepository    _customers;
    private readonly ISettingsRepository    _settings;

    public InvoiceRepository(
        SqliteConnectionFactory factory,
        IFefoAllocator         fefo,
        IBatchRepository       batches,
        ICustomerRepository    customers,
        ISettingsRepository    settings)
    {
        _factory   = factory;
        _fefo      = fefo;
        _batches   = batches;
        _customers = customers;
        _settings  = settings;
    }

    // ----------------------------------------------------------------------
    // Commit — the ACID heart of POSAI
    // ----------------------------------------------------------------------
    public async Task<CheckoutResult> CommitInvoiceAsync(CheckoutRequest req)
    {
        if (req is null) throw new ArgumentNullException(nameof(req));
        if (req.Lines is null || req.Lines.Count == 0)
            throw new InvalidOperationException("Cannot commit an empty cart.");

        // Use BEGIN IMMEDIATE so the FEFO walk + decrements are serialised against
        // any concurrent writer. With WAL and a single writer at a time this is
        // exactly what we want for a checkout — the cashier should never see a
        // stock race.
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx   = (SqliteTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);

        try
        {
            // ---- 1. Validate stock availability for each batch ----
            foreach (var line in req.Lines)
            {
                if (line.IsManualItem || line.BatchId is null) continue;

                const string checkStockSql = "SELECT QuantityOnHand FROM Batches WHERE Id = @Id;";
                int currentStock = await conn.ExecuteScalarAsync<int>(checkStockSql, new { Id = line.BatchId.Value }, tx).ConfigureAwait(false);
                if (currentStock < line.Quantity)
                {
                    throw new InvalidOperationException(
                        $"Insufficient stock for batch #{line.BatchId}: requested {line.Quantity}, available {currentStock}.");
                }
            }

            // ---- 2. Compute totals ----
            var lines = req.Lines.Select(l => new CartLineDto
            {
                MedicineId   = l.MedicineId,
                Quantity     = l.Quantity,
                UnitPrice    = l.UnitPrice,
                DiscountPct  = l.DiscountPct,
                TaxRatePct   = l.TaxRatePct,
                IsManualItem = l.IsManualItem
            }).ToList();
            var subtotal       = CartMath.Subtotal(lines);
            var perLineDisc    = CartMath.PerLineDiscountTotal(lines);
            var preBillDiscVal = CartMath.PreBillDiscountTotal(lines);
            var billDisc       = CartMath.BillDiscountAmount(lines, req.BillDiscountPct);
            var taxTotal       = CartMath.TaxAmount(lines);
            var grandTotal     = CartMath.GrandTotal(lines, req.BillDiscountPct);

            // ---- 3. Get next invoice number atomically ----
            var invoiceNo = await GetNextInvoiceNoAsync(conn, tx).ConfigureAwait(false);

            // ---- 4. Insert invoice header ----
            var paymentStatus = CartMath.Classify(grandTotal, req.PaidAmount, req.PaymentMethod == PaymentMethod.Credit);
            const string insertInvoice = @"
                INSERT INTO Invoices
                    (InvoiceNo, CustomerId, CustomerName, CustomerPhone, InvoiceDate,
                     Subtotal, DiscountAmount, TaxAmount, GrandTotal, PaidAmount,
                     PaymentStatus, PaymentMethod, Notes, CreatedAt)
                VALUES
                    (@InvoiceNo, @CustomerId, @CustomerName, @CustomerPhone, datetime('now'),
                     @Subtotal, @DiscountAmount, @TaxAmount, @GrandTotal, @PaidAmount,
                     @PaymentStatus, @PaymentMethod, @Notes, datetime('now'));
                SELECT last_insert_rowid();";

            var invoiceId = await conn.ExecuteScalarAsync<int>(insertInvoice, new
            {
                InvoiceNo      = invoiceNo,
                CustomerId     = req.CustomerId,
                CustomerName   = req.CustomerName,
                CustomerPhone  = req.CustomerPhone,
                Subtotal       = preBillDiscVal,
                DiscountAmount = perLineDisc + billDisc,
                TaxAmount      = taxTotal,
                GrandTotal     = grandTotal,
                PaidAmount     = req.PaidAmount,
                PaymentStatus  = paymentStatus.ToString(),
                PaymentMethod  = req.PaymentMethod.ToString(),
                Notes          = req.Notes
            }, tx).ConfigureAwait(false);

            // ---- 5. For each cart line, decrement stock + insert item(s) + log movement(s) ----
            int itemsCount = 0;
            foreach (var line in req.Lines)
            {
                if (line.IsManualItem || line.BatchId is null)
                {
                    // Manual out-of-stock item: no batch, no stock movement.
                    itemsCount += await InsertInvoiceItemAsync(conn, tx, invoiceId, line, null, line.Quantity).ConfigureAwait(false);
                    continue;
                }

                await _batches.DecrementQuantityAsync(conn, tx, line.BatchId.Value, line.Quantity).ConfigureAwait(false);
                itemsCount += await InsertInvoiceItemAsync(conn, tx, invoiceId, line, line.BatchId, line.Quantity).ConfigureAwait(false);
                await LogStockMovementAsync(conn, tx, line.MedicineId, line.BatchId.Value,
                    -line.Quantity, StockMovementType.Sale, StockReferenceType.Invoice, invoiceId,
                    $"Sold {line.Quantity} via {invoiceNo}").ConfigureAwait(false);
            }

            // ---- 6. Customer balance on credit ----
            var due = CartMath.DueAfterPayment(grandTotal, req.PaidAmount);
            if (req.CustomerId.HasValue && due > 0m)
                await _customers.AdjustBalanceAsync(conn, tx, req.CustomerId.Value, due).ConfigureAwait(false);

            // ---- 7. Bump invoice sequence ----
            await _settings.IncrementSequenceAsync(conn, tx, "NextInvoiceSeq").ConfigureAwait(false);

            // ---- 8. Commit ----
            await tx.CommitAsync().ConfigureAwait(false);

            return new CheckoutResult
            {
                InvoiceId   = invoiceId,
                InvoiceNo   = invoiceNo,
                GrandTotal  = grandTotal,
                ItemsCount  = itemsCount,
                InvoiceDate = DateTime.Now
            };
        }
        catch
        {
            try { await tx.RollbackAsync().ConfigureAwait(false); }
            catch { /* connection may already be closed; surface the original error */ }
            throw;
        }
    }

    private static async Task<int> InsertInvoiceItemAsync(
        SqliteConnection conn, SqliteTransaction tx,
        int invoiceId, CheckoutLineRequest line, int? batchId, int qtyForThisSlice)
    {
        // Compute the line math for THIS slice (in case a single checkout line
        // consumes multiple batches).
        var subtotal = Math.Round(line.UnitPrice * qtyForThisSlice, 2);
        var discAmt  = Math.Round(subtotal * line.DiscountPct / 100m, 2);
        var taxable  = Math.Round(subtotal - discAmt, 2);
        var tax      = Math.Round(taxable * line.TaxRatePct / 100m, 2);
        var total    = Math.Round(taxable + tax, 2);

        const string sql = @"
            INSERT INTO InvoiceItems
                (InvoiceId, MedicineId, MedicineName, BatchId, BatchNo, ExpiryDate,
                 Quantity, UnitPrice, DiscountPct, DiscountAmount, LineSubtotal,
                 TaxRatePct, TaxAmount, LineTotal, IsManualItem)
            VALUES
                (@InvoiceId, @MedicineId, @MedicineName, @BatchId, @BatchNo, @ExpiryDate,
                 @Quantity, @UnitPrice, @DiscountPct, @DiscountAmount, @LineSubtotal,
                 @TaxRatePct, @TaxAmount, @LineTotal, @IsManualItem);
            SELECT last_insert_rowid();";

        // Snapshot name / batch fields from the master.
        string medName = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT Name FROM Medicines WHERE Id = @Id;", new { Id = line.MedicineId }, tx).ConfigureAwait(false) ?? "(deleted)";
        string? batchNo = null;
        DateTime? expiry = null;
        if (batchId is not null)
        {
            var b = await conn.QuerySingleOrDefaultAsync<Batch>(
                "SELECT * FROM Batches WHERE Id = @Id;", new { Id = batchId.Value }, tx).ConfigureAwait(false);
            if (b is not null) { batchNo = b.BatchNo; expiry = b.ExpiryDate; }
        }

        return await conn.ExecuteScalarAsync<int>(sql, new
        {
            InvoiceId      = invoiceId,
            MedicineId     = line.MedicineId,
            MedicineName   = medName,
            BatchId        = batchId,
            BatchNo        = batchNo,
            ExpiryDate     = expiry,
            Quantity       = qtyForThisSlice,
            UnitPrice      = line.UnitPrice,
            DiscountPct    = line.DiscountPct,
            DiscountAmount = discAmt,
            LineSubtotal   = subtotal,
            TaxRatePct     = line.TaxRatePct,
            TaxAmount      = tax,
            LineTotal      = total,
            IsManualItem   = line.IsManualItem ? 1 : 0
        }, tx).ConfigureAwait(false);
    }

    private static async Task LogStockMovementAsync(
        SqliteConnection conn, SqliteTransaction tx,
        int medicineId, int? batchId, int qtyDelta,
        StockMovementType type, StockReferenceType refType, int? refId, string notes)
    {
        const string sql = @"
            INSERT INTO StockMovements
                (MedicineId, BatchId, MovementType, QuantityDelta, ReferenceType, ReferenceId, Notes, MovedAt)
            VALUES
                (@MedicineId, @BatchId, @MovementType, @QuantityDelta, @ReferenceType, @ReferenceId, @Notes, datetime('now'));";
        await conn.ExecuteAsync(sql, new
        {
            MedicineId    = medicineId,
            BatchId       = batchId,
            MovementType  = type.ToString(),
            QuantityDelta = qtyDelta,
            ReferenceType = refType.ToString(),
            ReferenceId   = refId,
            Notes         = notes
        }, tx).ConfigureAwait(false);
    }

    public async Task<string> GetNextInvoiceNoAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await GetNextInvoiceNoAsync(conn, null).ConfigureAwait(false);
    }

    private static async Task<string> GetNextInvoiceNoAsync(SqliteConnection conn, SqliteTransaction? tx)
    {
        var prefix = await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT Value FROM Settings WHERE Key = 'InvoicePrefix';", transaction: tx).ConfigureAwait(false) ?? "INV";
        var seqStr = await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT Value FROM Settings WHERE Key = 'NextInvoiceSeq';", transaction: tx).ConfigureAwait(false) ?? "1";
        var seq = int.TryParse(seqStr, out var n) ? n : 1;
        return $"{prefix}-{DateTime.Today:yyyyMMdd}-{seq:D4}";
    }

    // ----------------------------------------------------------------------
    // Read paths
    // ----------------------------------------------------------------------
    public async Task<Invoice?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Invoice>(
            "SELECT * FROM Invoices WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<InvoiceItem>> GetItemsForInvoiceAsync(int invoiceId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<InvoiceItem>(
            "SELECT * FROM InvoiceItems WHERE InvoiceId = @I ORDER BY Id ASC;",
            new { I = invoiceId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<InvoiceItem>> GetRemainingItemsForInvoiceAsync(int invoiceId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<InvoiceItem>(@"
            SELECT ii.Id,
                   ii.InvoiceId,
                   ii.MedicineId,
                   ii.MedicineName,
                   ii.BatchId,
                   ii.BatchNo,
                   ii.UnitPrice,
                   ii.TaxRatePct,
                   ii.DiscountPct,
                   ii.IsManualItem,
                   ii.Quantity - IFNULL((SELECT SUM(Quantity) FROM ReturnItems WHERE OriginalInvoiceItemId = ii.Id), 0) AS Quantity
              FROM InvoiceItems ii
             WHERE ii.InvoiceId = @I
             ORDER BY ii.Id ASC;",
            new { I = invoiceId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Invoice>> GetInvoicesForDateAsync(DateTime date)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Invoice>(@"
            SELECT i.*,
                   (SELECT group_concat(MedicineName, ', ') FROM InvoiceItems WHERE InvoiceId = i.Id) AS MedicinesList
              FROM Invoices i
             WHERE date(i.InvoiceDate, 'localtime') = date(@D)
               AND EXISTS (
                   SELECT 1 
                     FROM InvoiceItems ii
                    WHERE ii.InvoiceId = i.Id
                      AND (SELECT IFNULL(SUM(Quantity), 0) FROM ReturnItems WHERE OriginalInvoiceItemId = ii.Id) < ii.Quantity
               )
             ORDER BY i.InvoiceDate DESC;",
            new { D = date.ToString("yyyy-MM-dd") }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Invoice>> GetInvoicesAfterDateAsync(DateTime date)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Invoice>(@"
            SELECT i.*,
                   (SELECT group_concat(MedicineName, ', ') FROM InvoiceItems WHERE InvoiceId = i.Id) AS MedicinesList
              FROM Invoices i
             WHERE date(i.InvoiceDate, 'localtime') >= date(@D)
               AND EXISTS (
                   SELECT 1 
                     FROM InvoiceItems ii
                    WHERE ii.InvoiceId = i.Id
                      AND (SELECT IFNULL(SUM(Quantity), 0) FROM ReturnItems WHERE OriginalInvoiceItemId = ii.Id) < ii.Quantity
               )
             ORDER BY i.InvoiceDate DESC;",
            new { D = date.ToString("yyyy-MM-dd") }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<Invoice?> GetByInvoiceNoAsync(string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo)) return null;
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var term = invoiceNo.Trim();

        // 1. Exact match first
        var exact = await conn.QuerySingleOrDefaultAsync<Invoice>(
            "SELECT * FROM Invoices WHERE InvoiceNo = @N COLLATE NOCASE;",
            new { N = term }).ConfigureAwait(false);
        if (exact is not null) return exact;

        // 2. If user typed without 'INV-' prefix (e.g. 20260728-0002)
        if (!term.StartsWith("INV-", StringComparison.OrdinalIgnoreCase))
        {
            var withInv = "INV-" + term;
            var invMatch = await conn.QueryFirstOrDefaultAsync<Invoice>(
                "SELECT * FROM Invoices WHERE InvoiceNo = @N COLLATE NOCASE OR InvoiceNo LIKE '%' || @N COLLATE NOCASE ORDER BY InvoiceDate DESC LIMIT 1;",
                new { N = withInv }).ConfigureAwait(false);
            if (invMatch is not null) return invMatch;
        }

        // 3. Partial suffix/like match (e.g. '0002' or '2')
        var formattedTerm = term;
        if (int.TryParse(term, out var num))
        {
            formattedTerm = num.ToString("D4");
        }

        return await conn.QueryFirstOrDefaultAsync<Invoice>(
            "SELECT * FROM Invoices WHERE InvoiceNo LIKE '%' || @N COLLATE NOCASE OR InvoiceNo LIKE '%' || @N2 COLLATE NOCASE ORDER BY InvoiceDate DESC LIMIT 1;",
            new { N = term, N2 = formattedTerm }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DailySalesSummary>> GetDailySummaryAsync(DateTime from, DateTime to)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
         const string sql = @"
             SELECT date(InvoiceDate, 'localtime')         AS Date,
                    COUNT(*)                  AS InvoiceCount,
                    IFNULL(SUM(Subtotal),0)   AS Subtotal,
                    IFNULL(SUM(TaxAmount),0)  AS TaxTotal,
                    IFNULL(SUM(DiscountAmount),0) AS DiscountTotal,
                    IFNULL(SUM(GrandTotal),0) AS GrandTotal,
                    IFNULL(SUM(CASE WHEN PaymentMethod='Cash'  THEN PaidAmount ELSE 0 END),0) AS CashTotal,
                    IFNULL(SUM(CASE WHEN PaymentMethod='Credit' THEN (GrandTotal - PaidAmount) ELSE 0 END),0) AS CreditTotal
               FROM Invoices
              WHERE date(InvoiceDate, 'localtime') BETWEEN date(@F) AND date(@T)
              GROUP BY date(InvoiceDate, 'localtime')
              ORDER BY date(InvoiceDate, 'localtime') DESC;";
        var rows = await conn.QueryAsync<DailySalesSummary>(
            sql, new { F = from.ToString("yyyy-MM-dd"), T = to.ToString("yyyy-MM-dd") }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ItemSalesRow>> GetItemSalesAsync(DateTime from, DateTime to, int limit = 200)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT ii.MedicineId      AS MedicineId,
                   ii.MedicineName    AS MedicineName,
                   SUM(ii.Quantity)   AS QuantitySold,
                   SUM(ii.LineTotal)  AS GrossTotal,
                   SUM(ii.TaxAmount)  AS TaxCollected
              FROM InvoiceItems ii
              JOIN Invoices i ON i.Id = ii.InvoiceId
             WHERE date(i.InvoiceDate, 'localtime') BETWEEN date(@F) AND date(@T)
             GROUP BY ii.MedicineId, ii.MedicineName
             ORDER BY GrossTotal DESC
             LIMIT @L;";
        var rows = await conn.QueryAsync<ItemSalesRow>(sql, new
        {
            F = from.ToString("yyyy-MM-dd"),
            T = to.ToString("yyyy-MM-dd"),
            L = limit
        }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<int> GetCountByDateAsync(DateTime date)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
         return await conn.ExecuteScalarAsync<int>(
             "SELECT COUNT(*) FROM Invoices WHERE date(InvoiceDate, 'localtime') = date(@D);",
             new { D = date.ToString("yyyy-MM-dd") }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Invoice>> GetAllInvoicesAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Invoice>(@"
            SELECT i.*,
                   (SELECT group_concat(MedicineName, ', ') FROM InvoiceItems WHERE InvoiceId = i.Id) AS MedicinesList
              FROM Invoices i
             ORDER BY i.InvoiceDate DESC;").ConfigureAwait(false);
        return rows.ToList();
    }
}
