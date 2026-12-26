using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Core.Enums;
using POSAI.Data.Database;

namespace POSAI.Data.Services;

public interface IPharmacyDataService
{
    Task MigrateDatabaseAsync();
    
    // Feature 1: Refused/Missed Sales Logger
    Task LogRefusedSaleAsync(string itemSearchText, int quantityRequested);
    Task<IReadOnlyList<RefusedSaleDto>> GetRecentRefusedSalesAsync();

    // Feature 2: Generic Substitution Finder
    Task<IReadOnlyList<GenericSubstitutionDto>> GetGenericSubstitutionsAsync(int medicineId);

    // Feature 3: Item Notes & Alerts
    Task<string?> GetAlertNoteAsync(int medicineId);
    Task SaveAlertNoteAsync(int medicineId, string? alertNote);

    // Feature 4: Institutional Quotations (Drafts)
    Task<int> SaveInvoiceAsDraftAsync(CheckoutRequest req);
    Task<IReadOnlyList<DraftInvoiceDto>> GetDraftInvoicesAsync();
    Task<CheckoutRequest> LoadDraftInvoiceAsync(int invoiceId);
    Task DeleteDraftInvoiceAsync(int invoiceId);

    // Feature 5: Supplier Accounts Payable
    Task<IReadOnlyList<SupplierDto>> GetAllSuppliersAsync();
    Task CreateSupplierAsync(string name, string? phone, string? contactPerson, string? address, decimal openingBalance);
    Task ProcessSupplierPaymentAsync(int supplierId, decimal amount, string? notes, string type = "PAYMENT");

    // Feature 6: Purchase Returns
    Task ProcessPurchaseReturnAsync(int batchId, int supplierId, int units, decimal creditAmount);
    Task<IReadOnlyList<PurchaseReturnReportDto>> GetPurchaseReturnsReportAsync();

    // Feature 7: Store Expenses Ledger
    Task LogExpenseAsync(string category, decimal amount, string? description);
    Task<IReadOnlyList<ExpenseDto>> GetRecentExpensesAsync();
    Task<IReadOnlyList<ExpenseDto>> GetExpensesByDateRangeAsync(DateTime from, DateTime to);
    Task<IReadOnlyList<MedicineAlertReportDto>> GetMedicineAlertsAsync();

    // Feature 9: Shortage Demand List
    Task<IReadOnlyList<ShortageDemandDto>> GetShortageDemandReportAsync();

    // Additional helpers
    Task<IReadOnlyList<BatchForReturnDto>> GetBatchesForReturnAsync();
    Task<IReadOnlyList<SupplierTransactionDto>> GetSupplierTransactionsAsync(int supplierId);

    // FBR Year-End Tax Management & Balance Sheet System
    Task<FbrTaxLedgerDto?> GetFbrTaxLedgerAsync(string fiscalYear);
    Task SaveFbrTaxLedgerAsync(FbrTaxLedgerDto ledger);
    Task<decimal> GetGrossSalesAsync(DateTime startDate, DateTime endDate);
    Task<decimal> GetActualTaxCollectedAsync(DateTime startDate, DateTime endDate);

    // User Security & Licensing
    Task<User?> GetUserAsync(string username);
    Task<IReadOnlyList<User>> GetAllUsersAsync();
    Task CreateUserAsync(User user);
    Task DeleteUserAsync(string username);
    Task PurgeAllExceptSuperadminAsync();
    Task UpdateUserLockoutStatusAsync(string username, bool isLocked);
    Task UpdateUserPasswordAsync(string username, string passwordHash);
    Task UpdateUserLicenseKeyAsync(string username, string licenseKey);
    Task<LicenseRegistryEntry?> GetLatestLicenseAsync();
    Task SaveLicenseAsync(LicenseRegistryEntry license);
    Task<DateTime?> GetLastInvoiceDateAsync();

    // FBR Live PRAL Integration
    Task<FbrSystemSettingsDto> GetFbrSettingsAsync();
    Task SaveFbrSettingsAsync(FbrSystemSettingsDto settings);
    Task EnqueueFbrOfflineAsync(string localInvoiceNumber, string jsonPayload);
    Task<IReadOnlyList<FbrOfflineQueueItem>> GetPendingFbrQueueAsync();
    Task MarkFbrQueueSyncedAsync(int queueId);
    Task UpdateInvoiceFbrDataAsync(int invoiceId, string fbrInvoiceNumber, string qrCodeData);
}

public class PharmacyDataService : IPharmacyDataService
{
    private readonly SqliteConnectionFactory _factory;
    private static readonly HttpClient _supabaseHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    private string? _supabaseUrl;
    private string? _supabaseKey;
    private bool _useSupabase;

    public PharmacyDataService(SqliteConnectionFactory factory)
    {
        _factory = factory;
        InitSupabaseConfig();
    }

    private void InitSupabaseConfig()
    {
        try
        {
            var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "supabase.txt");
            if (File.Exists(configPath))
            {
                var lines = File.ReadAllLines(configPath);
                if (lines.Length >= 2)
                {
                    var url = lines[0].Trim();
                    var key = lines[1].Trim();
                    if (!string.IsNullOrWhiteSpace(url) && !url.Contains("your-project-id") &&
                        !string.IsNullOrWhiteSpace(key) && !key.Contains("your-anon-key"))
                    {
                        _supabaseUrl = url.TrimEnd('/');
                        _supabaseKey = key;
                        _useSupabase = true;
                        return;
                    }
                }
            }
            else
            {
                File.WriteAllLines(configPath, new[]
                {
                    "https://your-project-id.supabase.co",
                    "your-anon-key-here"
                });
            }
        }
        catch
        {
            // Fail silent
        }
        _useSupabase = false;
    }

    private async Task<HttpResponseMessage> SendSupabaseRequestAsync(HttpMethod method, string path, string? jsonContent = null)
    {
        var req = new HttpRequestMessage(method, $"{_supabaseUrl}/rest/v1/{path}");
        req.Headers.Add("apikey", _supabaseKey);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _supabaseKey);
        
        if (jsonContent != null)
        {
            req.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
        }
        
        return await _supabaseHttpClient.SendAsync(req).ConfigureAwait(false);
    }

    public async Task MigrateDatabaseAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
        try
        {
            // A. Alerts & Notes addition to Medicines table
            try
            {
                await conn.ExecuteAsync("ALTER TABLE Medicines ADD COLUMN AlertNote TEXT NULL;", transaction: tx).ConfigureAwait(false);
            }
            catch (SqliteException) { /* Column already exists */ }

            // A1. Add missing columns to Medicines table
            string[] medicineColumns = {
                "Composition TEXT NULL",
                "TaxRatePct REAL NOT NULL DEFAULT 0",
                "PackSize TEXT NULL",
                "PackUnit TEXT NULL",
                "ReorderLevel INTEGER NOT NULL DEFAULT 0",
                "IsActive INTEGER NOT NULL DEFAULT 1"
            };

            foreach (var col in medicineColumns)
            {
                try
                {
                    await conn.ExecuteAsync($"ALTER TABLE Medicines ADD COLUMN {col};", transaction: tx).ConfigureAwait(false);
                }
                catch (SqliteException) { /* Column already exists */ }
            }

            // A2. LicenseKey column on Users table
            try
            {
                await conn.ExecuteAsync("ALTER TABLE Users ADD COLUMN LicenseKey TEXT NULL;", transaction: tx).ConfigureAwait(false);
            }
            catch (SqliteException) { /* Column already exists */ }

            // B. Refused Sales Log Table
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS RefusedSales (
                    RefusedSaleID INTEGER PRIMARY KEY AUTOINCREMENT,
                    ItemSearchText TEXT NOT NULL,
                    QuantityRequested INTEGER NOT NULL,
                    Timestamp TEXT NOT NULL
                );", transaction: tx).ConfigureAwait(false);

            // C. Suppliers & Accounts Payable Ledgers
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS SupplierLedger (
                    LedgerID INTEGER PRIMARY KEY AUTOINCREMENT,
                    SupplierID INTEGER NOT NULL,
                    TransactionType TEXT NOT NULL,
                    Amount REAL NOT NULL,
                    RunningBalance REAL NOT NULL,
                    Timestamp TEXT NOT NULL,
                    FOREIGN KEY(SupplierID) REFERENCES Suppliers(Id)
                );", transaction: tx).ConfigureAwait(false);

            // D. Purchase Returns Table
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS PurchaseReturns (
                    ReturnID INTEGER PRIMARY KEY AUTOINCREMENT,
                    BatchID INTEGER NOT NULL,
                    SupplierID INTEGER NOT NULL,
                    UnitsReturned INTEGER NOT NULL,
                    CreditAmount REAL NOT NULL,
                    Timestamp TEXT NOT NULL,
                    FOREIGN KEY(BatchID) REFERENCES Batches(Id),
                    FOREIGN KEY(SupplierID) REFERENCES Suppliers(Id)
                );", transaction: tx).ConfigureAwait(false);

            // E. Store Expenses Ledger
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS Expenses (
                    ExpenseID INTEGER PRIMARY KEY AUTOINCREMENT,
                    Category TEXT NOT NULL,
                    Amount REAL NOT NULL,
                    Description TEXT,
                    Timestamp TEXT NOT NULL
                );", transaction: tx).ConfigureAwait(false);

            // F. Status addition to Invoices table (0 = Quote/Draft, 1 = Finalized Invoice)
            try
            {
                await conn.ExecuteAsync("ALTER TABLE Invoices ADD COLUMN Status INTEGER NOT NULL DEFAULT 1;", transaction: tx).ConfigureAwait(false);
            }
            catch (SqliteException) { /* Column already exists */ }

            // G. Clean up empty/whitespace ExpiryDate values in InvoiceItems to NULL
            await conn.ExecuteAsync("UPDATE InvoiceItems SET ExpiryDate = NULL WHERE ExpiryDate = '' OR ExpiryDate = ' ';", transaction: tx).ConfigureAwait(false);

            // H. FbrTaxLedger Table for tax sheets
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS FbrTaxLedger (
                    FiscalYear TEXT PRIMARY KEY,
                    GrossSales REAL DEFAULT 0.0,
                    ExemptMedicalSales REAL DEFAULT 0.0,
                    DeclaredCostOfGoods REAL DEFAULT 0.0,
                    CommercialRent REAL DEFAULT 0.0,
                    StaffWages REAL DEFAULT 0.0,
                    UtilityBills REAL DEFAULT 0.0,
                    MiscellaneousDeductions REAL DEFAULT 0.0,
                    SalesTaxRate REAL DEFAULT 18.0,
                    TaxWithheldPaid REAL DEFAULT 0.0
                );", transaction: tx).ConfigureAwait(false);

            // I. Users and LicenseRegistry Tables
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS Users (
                    UserID INTEGER PRIMARY KEY AUTOINCREMENT,
                    Username TEXT NOT NULL UNIQUE,
                    PasswordHash TEXT NOT NULL,
                    UserRole TEXT NOT NULL
                );", transaction: tx).ConfigureAwait(false);

            try
            {
                await conn.ExecuteAsync("ALTER TABLE Users ADD COLUMN CreatedBy TEXT;", transaction: tx).ConfigureAwait(false);
            }
            catch { /* column already exists */ }

            try
            {
                await conn.ExecuteAsync("ALTER TABLE Users ADD COLUMN IsLocked INTEGER DEFAULT 0;", transaction: tx).ConfigureAwait(false);
            }
            catch { /* column already exists */ }

            try
            {
                await conn.ExecuteAsync("ALTER TABLE Users ADD COLUMN LicenseKey TEXT;", transaction: tx).ConfigureAwait(false);
            }
            catch { /* column already exists */ }

            // Retrospective migration for CreatedBy column
            await conn.ExecuteAsync("UPDATE Users SET CreatedBy = 'superadmin' WHERE UserRole = 'Manager' AND CreatedBy IS NULL;", transaction: tx).ConfigureAwait(false);
            await conn.ExecuteAsync("UPDATE Users SET CreatedBy = (SELECT Username FROM Users WHERE UserRole = 'Manager' LIMIT 1) WHERE UserRole = 'Employee' AND CreatedBy IS NULL;", transaction: tx).ConfigureAwait(false);

            // J. FBR Integration Tables
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS FbrSystemSettings (
                    SettingID INTEGER PRIMARY KEY AUTOINCREMENT,
                    FbrPosId TEXT DEFAULT '',
                    BearerToken TEXT DEFAULT '',
                    IsSandboxMode INTEGER DEFAULT 1,
                    IsFbrEnabled INTEGER DEFAULT 0,
                    DefaultPctCode TEXT DEFAULT '3004.9000'
                );", transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS FbrOfflineQueue (
                    QueueID INTEGER PRIMARY KEY AUTOINCREMENT,
                    LocalInvoiceNumber TEXT NOT NULL,
                    JsonPayload TEXT NOT NULL,
                    CreatedAt TEXT NOT NULL,
                    IsSynced INTEGER DEFAULT 0
                );", transaction: tx).ConfigureAwait(false);

            try
            {
                await conn.ExecuteAsync("ALTER TABLE Invoices ADD COLUMN FbrInvoiceNumber TEXT NULL;", transaction: tx).ConfigureAwait(false);
            }
            catch (SqliteException) { /* column already exists */ }

            try
            {
                await conn.ExecuteAsync("ALTER TABLE Invoices ADD COLUMN FbrQrCodeData TEXT NULL;", transaction: tx).ConfigureAwait(false);
            }
            catch (SqliteException) { /* column already exists */ }

            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS LicenseRegistry (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    EncryptedKey TEXT NOT NULL,
                    ExpirationDate TEXT NOT NULL,
                    IsBlocked INTEGER DEFAULT 0
                );", transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync().ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Feature 1: Refused/Missed Sales Logger
    public async Task LogRefusedSaleAsync(string itemSearchText, int quantityRequested)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO RefusedSales (ItemSearchText, QuantityRequested, Timestamp)
            VALUES (@Text, @Qty, datetime('now'));";
        await conn.ExecuteAsync(sql, new { Text = itemSearchText, Qty = quantityRequested }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RefusedSaleDto>> GetRecentRefusedSalesAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT RefusedSaleID, ItemSearchText, QuantityRequested, datetime(Timestamp, 'localtime') AS Timestamp
              FROM RefusedSales
             ORDER BY RefusedSaleID DESC
             LIMIT 50;";
        var rows = await conn.QueryAsync<RefusedSaleDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    // Feature 2: Generic Substitution Finder
    public async Task<IReadOnlyList<GenericSubstitutionDto>> GetGenericSubstitutionsAsync(int medicineId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT p.Name AS MedicineName, b.BatchNo, b.QuantityOnHand, b.MRP, b.ExpiryDate
              FROM Batches b
             INNER JOIN Medicines p ON b.MedicineId = p.Id
             WHERE p.Composition = (SELECT Composition FROM Medicines WHERE Id = @CurrentID)
               AND b.QuantityOnHand > 0
               AND date(b.ExpiryDate) >= date('now')
               AND p.Id <> @CurrentID
             ORDER BY b.ExpiryDate ASC;";
        var rows = await conn.QueryAsync<GenericSubstitutionDto>(sql, new { CurrentID = medicineId }).ConfigureAwait(false);
        return rows.ToList();
    }

    // Feature 3: Item Notes & Alerts
    public async Task<string?> GetAlertNoteAsync(int medicineId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT AlertNote FROM Medicines WHERE Id = @Id;", new { Id = medicineId }).ConfigureAwait(false);
    }

    public async Task SaveAlertNoteAsync(int medicineId, string? alertNote)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Medicines SET AlertNote = @Note, UpdatedAt = datetime('now') WHERE Id = @Id;",
            new { Id = medicineId, Note = alertNote }).ConfigureAwait(false);
    }

    // Feature 4: Institutional Quotations (Drafts)
    public async Task<int> SaveInvoiceAsDraftAsync(CheckoutRequest req)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
        try
        {
            // We save invoice with Status = 0 (Draft) and a specific prefix-less or draft identifier No
            string invoiceNo = "DRAFT-" + DateTime.Now.ToString("yyyyMMdd") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper();
            
            // Calculate totals
            decimal subtotal = req.Lines.Sum(l => l.Quantity * l.UnitPrice);
            decimal tax = req.Lines.Sum(l => Math.Round(l.Quantity * l.UnitPrice * (l.TaxRatePct / 100m), 2));
            decimal grandTotal = Math.Round((subtotal - (subtotal * req.BillDiscountPct / 100m)) + tax, 2);

            const string insHeader = @"
                INSERT INTO Invoices (InvoiceNo, CustomerId, CustomerName, CustomerPhone, InvoiceDate,
                                      Subtotal, DiscountAmount, TaxAmount, GrandTotal, PaidAmount,
                                      PaymentStatus, PaymentMethod, Notes, Status)
                VALUES (@InvNo, @CustId, @CustName, @CustPhone, datetime('now'),
                        @Sub, @Disc, @Tax, @Grand, 0.0,
                        'Quote', @PayMethod, @Notes, 0);
                SELECT last_insert_rowid();";

            var invId = await conn.ExecuteScalarAsync<int>(insHeader, new
            {
                InvNo = invoiceNo,
                CustId = req.CustomerId,
                CustName = req.CustomerName,
                CustPhone = req.CustomerPhone,
                Sub = subtotal,
                Disc = subtotal * req.BillDiscountPct / 100m,
                Tax = tax,
                Grand = grandTotal,
                PayMethod = req.PaymentMethod.ToString(),
                Notes = req.Notes
            }, tx).ConfigureAwait(false);

            foreach (var l in req.Lines)
            {
                const string insItem = @"
                    INSERT INTO InvoiceItems (InvoiceId, MedicineId, MedicineName, BatchId, BatchNo, ExpiryDate,
                                              Quantity, UnitPrice, DiscountPct, DiscountAmount, LineSubtotal,
                                              TaxRatePct, TaxAmount, LineTotal, IsManualItem)
                    VALUES (@InvId, @MedId, COALESCE(@MedName, (SELECT Name FROM Medicines WHERE Id = @MedId), 'Custom Item'), @BatchId, COALESCE(@BatchNo, 'DRAFT'), NULL,
                            @Qty, @Price, @DiscPct, 0.0, @Sub,
                            @TaxPct, @TaxAmt, @Total, @IsManual);";

                decimal lineSub = l.Quantity * l.UnitPrice;
                decimal lineTax = Math.Round(lineSub * (l.TaxRatePct / 100m), 2);
                
                await conn.ExecuteAsync(insItem, new
                {
                    InvId = invId,
                    MedId = l.MedicineId,
                    MedName = l.MedicineName,
                    BatchId = l.BatchId,
                    BatchNo = l.BatchNo,
                    Qty = l.Quantity,
                    Price = l.UnitPrice,
                    DiscPct = l.DiscountPct,
                    Sub = lineSub,
                    TaxPct = l.TaxRatePct,
                    TaxAmt = lineTax,
                    Total = lineSub + lineTax,
                    IsManual = l.IsManualItem ? 1 : 0
                }, tx).ConfigureAwait(false);
            }

            await tx.CommitAsync().ConfigureAwait(false);
            return invId;
        }
        catch
        {
            await tx.RollbackAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<DraftInvoiceDto>> GetDraftInvoicesAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT Id, InvoiceNo, CustomerName, datetime(InvoiceDate, 'localtime') AS InvoiceDate, GrandTotal, Notes
              FROM Invoices
             WHERE Status = 0
             ORDER BY Id DESC;";
        var rows = await conn.QueryAsync<DraftInvoiceDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<CheckoutRequest> LoadDraftInvoiceAsync(int invoiceId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        
        var header = await conn.QuerySingleOrDefaultAsync<Invoice>(
            "SELECT * FROM Invoices WHERE Id = @Id AND Status = 0;", new { Id = invoiceId }).ConfigureAwait(false);
        if (header is null) throw new InvalidOperationException("Draft invoice not found.");

        var items = await conn.QueryAsync<InvoiceItem>(
            "SELECT * FROM InvoiceItems WHERE InvoiceId = @Id;", new { Id = invoiceId }).ConfigureAwait(false);

        var req = new CheckoutRequest
        {
            CustomerId = header.CustomerId,
            CustomerName = header.CustomerName,
            CustomerPhone = header.CustomerPhone,
            BillDiscountPct = header.DiscountAmount > 0 && header.Subtotal > 0 ? (header.DiscountAmount / header.Subtotal * 100m) : 0m,
            PaymentMethod = PaymentMethod.Cash, // default back to cash
            PaidAmount = 0m,
            Notes = header.Notes,
            Lines = items.Select(i => new CheckoutLineRequest
            {
                MedicineId = i.MedicineId,
                MedicineName = i.MedicineName,
                BatchId = i.BatchId,
                BatchNo = i.BatchNo,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice,
                DiscountPct = i.DiscountPct,
                TaxRatePct = i.TaxRatePct,
                IsManualItem = i.IsManualItem
            }).ToList()
        };

        return req;
    }

    public async Task DeleteDraftInvoiceAsync(int invoiceId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        using var tx = conn.BeginTransaction();
        try
        {
            await conn.ExecuteAsync("DELETE FROM InvoiceItems WHERE InvoiceId = @Id;", new { Id = invoiceId }, tx).ConfigureAwait(false);
            await conn.ExecuteAsync("DELETE FROM Invoices WHERE Id = @Id AND Status = 0;", new { Id = invoiceId }, tx).ConfigureAwait(false);
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    // Feature 5: Supplier Accounts Payable
    public async Task<IReadOnlyList<SupplierDto>> GetAllSuppliersAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT Id AS SupplierId, Name AS SupplierName, Phone AS ContactNumber, CurrentBalance
              FROM Suppliers
             WHERE IsActive = 1
             ORDER BY Name ASC;";
        var rows = await conn.QueryAsync<SupplierDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task CreateSupplierAsync(string name, string? phone, string? contactPerson, string? address, decimal openingBalance)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Suppliers (Name, Phone, ContactPerson, Address, OpeningBalance, CurrentBalance, IsActive, CreatedAt)
            VALUES (@Name, @Phone, @ContactPerson, @Address, @Bal, @Bal, 1, datetime('now'));";
        await conn.ExecuteAsync(sql, new { Name = name, Phone = phone, ContactPerson = contactPerson, Address = address, Bal = (double)openingBalance }).ConfigureAwait(false);
    }

    public async Task ProcessSupplierPaymentAsync(int supplierId, decimal amount, string? notes, string type = "PAYMENT")
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
        try
        {
            // Get current supplier balance
            double currentBalance = await conn.QuerySingleAsync<double>(
                "SELECT CurrentBalance FROM Suppliers WHERE Id = @Id;", new { Id = supplierId }, tx).ConfigureAwait(false);

            double newBalance = currentBalance;
            if (type.Equals("PAYMENT", System.StringComparison.OrdinalIgnoreCase))
            {
                newBalance -= (double)amount;
            }
            else // PURCHASE
            {
                newBalance += (double)amount;
            }

            // Update supplier balance
            await conn.ExecuteAsync(
                "UPDATE Suppliers SET CurrentBalance = @Bal WHERE Id = @Id;",
                new { Id = supplierId, Bal = newBalance }, tx).ConfigureAwait(false);

            // Log ledger transaction
            const string sqlLedger = @"
                INSERT INTO SupplierLedger (SupplierID, TransactionType, Amount, RunningBalance, Timestamp)
                VALUES (@SupId, @Type, @Amt, @RunBal, datetime('now'));";
            await conn.ExecuteAsync(sqlLedger, new
            {
                SupId = supplierId,
                Type = type.ToUpperInvariant(),
                Amt = (double)amount,
                RunBal = newBalance
            }, tx).ConfigureAwait(false);

            await tx.CommitAsync().ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Feature 6: Purchase Returns
    public async Task ProcessPurchaseReturnAsync(int batchId, int supplierId, int units, decimal creditAmount)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
        try
        {
            // 1. Get batch medicine ID and check stock count
            var batch = await conn.QuerySingleOrDefaultAsync<Batch>(
                "SELECT * FROM Batches WHERE Id = @Id;", new { Id = batchId }, tx).ConfigureAwait(false);
            if (batch is null) throw new InvalidOperationException("Batch not found.");
            if (batch.QuantityOnHand < units) throw new InvalidOperationException("Insufficient stock in batch to return.");

            // 2. Subtract stock counts from Batches
            await conn.ExecuteAsync(
                "UPDATE Batches SET QuantityOnHand = QuantityOnHand - @Qty, UpdatedAt = datetime('now') WHERE Id = @Id;",
                new { Id = batchId, Qty = units }, tx).ConfigureAwait(false);

            // 3. Log the purchase return
            const string sqlReturn = @"
                INSERT INTO PurchaseReturns (BatchID, SupplierID, UnitsReturned, CreditAmount, Timestamp)
                VALUES (@BatchId, @SupId, @Units, @Amt, datetime('now'));";
            var returnId = await conn.ExecuteScalarAsync<int>(sqlReturn, new
            {
                BatchId = batchId,
                SupId = supplierId,
                Units = units,
                Amt = (double)creditAmount
            }, tx).ConfigureAwait(false);

            // 4. Log to stock movements ledger
            const string sqlMove = @"
                INSERT INTO StockMovements (MedicineId, BatchId, MovementType, QuantityDelta, ReferenceType, ReferenceId, Notes, MovedAt)
                VALUES (@MedId, @BatchId, 'Return', @Qty, 'Purchase', @RefId, 'Purchase Return', datetime('now'));";
            await conn.ExecuteAsync(sqlMove, new
            {
                MedId = batch.MedicineId,
                BatchId = batchId,
                Qty = -units,
                RefId = returnId
            }, tx).ConfigureAwait(false);

            // 5. Decrement what we owe the supplier (Supplier CurrentBalance)
            double supplierBal = await conn.QuerySingleAsync<double>(
                "SELECT CurrentBalance FROM Suppliers WHERE Id = @Id;", new { Id = supplierId }, tx).ConfigureAwait(false);

            double newBal = supplierBal - (double)creditAmount;

            await conn.ExecuteAsync(
                "UPDATE Suppliers SET CurrentBalance = @Bal WHERE Id = @Id;",
                new { Id = supplierId, Bal = newBal }, tx).ConfigureAwait(false);

            // 6. Log Ledger credit transaction
            const string sqlLedger = @"
                INSERT INTO SupplierLedger (SupplierID, TransactionType, Amount, RunningBalance, Timestamp)
                VALUES (@SupId, 'RETURN', @Amt, @RunBal, datetime('now'));";
            await conn.ExecuteAsync(sqlLedger, new
            {
                SupId = supplierId,
                Amt = (double)creditAmount,
                RunBal = newBal
            }, tx).ConfigureAwait(false);

            await tx.CommitAsync().ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<PurchaseReturnReportDto>> GetPurchaseReturnsReportAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT pr.ReturnID AS ReturnId,
                   IFNULL(s.Name, 'N/A') AS SupplierName,
                   IFNULL(m.Name, 'N/A') AS MedicineName,
                   IFNULL(b.BatchNo, 'N/A') AS BatchNumber,
                   pr.UnitsReturned,
                   pr.CreditAmount,
                   pr.Timestamp
              FROM PurchaseReturns pr
              LEFT JOIN Batches b ON b.Id = pr.BatchID
              LEFT JOIN Medicines m ON m.Id = b.MedicineId
              LEFT JOIN Suppliers s ON s.Id = pr.SupplierID
             ORDER BY pr.Timestamp DESC;";
        var rows = await conn.QueryAsync<PurchaseReturnReportDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    // Feature 7: Store Expenses Ledger
    public async Task LogExpenseAsync(string category, decimal amount, string? description)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Expenses (Category, Amount, Description, Timestamp)
            VALUES (@Cat, @Amt, @Desc, datetime('now'));";
        await conn.ExecuteAsync(sql, new { Cat = category, Amt = (double)amount, Desc = description }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ExpenseDto>> GetRecentExpensesAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT ExpenseID, Category, Amount, Description, datetime(Timestamp, 'localtime') AS Timestamp
              FROM Expenses
             ORDER BY ExpenseID DESC
             LIMIT 50;";
        var rows = await conn.QueryAsync<ExpenseDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ExpenseDto>> GetExpensesByDateRangeAsync(DateTime from, DateTime to)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT ExpenseID, Category, Amount, Description, datetime(Timestamp, 'localtime') AS Timestamp
              FROM Expenses
             WHERE date(Timestamp, 'localtime') >= date(@F) AND date(Timestamp, 'localtime') <= date(@T)
             ORDER BY ExpenseID DESC;";
        var rows = await conn.QueryAsync<ExpenseDto>(sql, new { F = from.ToString("yyyy-MM-dd"), T = to.ToString("yyyy-MM-dd") }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<MedicineAlertReportDto>> GetMedicineAlertsAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT Id AS MedicineId, Name AS MedicineName, IFNULL(Barcode, '') AS Barcode, AlertNote, datetime(UpdatedAt, 'localtime') AS UpdatedAt
              FROM Medicines
             WHERE AlertNote IS NOT NULL AND TRIM(AlertNote) != ''
             ORDER BY Name ASC;";
        var rows = await conn.QueryAsync<MedicineAlertReportDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<BatchForReturnDto>> GetBatchesForReturnAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT b.Id, b.MedicineId, m.Name AS MedicineName, b.BatchNo, b.QuantityOnHand, b.ExpiryDate, b.MRP
              FROM Batches b
             INNER JOIN Medicines m ON b.MedicineId = m.Id
             WHERE b.QuantityOnHand > 0
             ORDER BY m.Name ASC, b.ExpiryDate ASC;";
        var rows = await conn.QueryAsync<BatchForReturnDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<SupplierTransactionDto>> GetSupplierTransactionsAsync(int supplierId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT LedgerID, TransactionType, Amount, RunningBalance, datetime(Timestamp, 'localtime') AS Timestamp
              FROM SupplierLedger
             WHERE SupplierID = @Id
             ORDER BY LedgerID DESC;";
        var rows = await conn.QueryAsync<SupplierTransactionDto>(sql, new { Id = supplierId }).ConfigureAwait(false);
        return rows.ToList();
    }
    public async Task<FbrTaxLedgerDto?> GetFbrTaxLedgerAsync(string fiscalYear)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "SELECT * FROM FbrTaxLedger WHERE FiscalYear = @FiscalYear;";
        return await conn.QueryFirstOrDefaultAsync<FbrTaxLedgerDto>(sql, new { FiscalYear = fiscalYear }).ConfigureAwait(false);
    }

    public async Task SaveFbrTaxLedgerAsync(FbrTaxLedgerDto ledger)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO FbrTaxLedger (
                FiscalYear, GrossSales, ExemptMedicalSales, DeclaredCostOfGoods, 
                CommercialRent, StaffWages, UtilityBills, MiscellaneousDeductions, 
                SalesTaxRate, TaxWithheldPaid
            ) VALUES (
                @FiscalYear, @GrossSales, @ExemptMedicalSales, @DeclaredCostOfGoods, 
                @CommercialRent, @StaffWages, @UtilityBills, @MiscellaneousDeductions, 
                @SalesTaxRate, @TaxWithheldPaid
            ) ON CONFLICT(FiscalYear) DO UPDATE SET
                GrossSales = excluded.GrossSales,
                ExemptMedicalSales = excluded.ExemptMedicalSales,
                DeclaredCostOfGoods = excluded.DeclaredCostOfGoods,
                CommercialRent = excluded.CommercialRent,
                StaffWages = excluded.StaffWages,
                UtilityBills = excluded.UtilityBills,
                MiscellaneousDeductions = excluded.MiscellaneousDeductions,
                SalesTaxRate = excluded.SalesTaxRate,
                TaxWithheldPaid = excluded.TaxWithheldPaid;";
        await conn.ExecuteAsync(sql, ledger).ConfigureAwait(false);
    }

    public async Task<decimal> GetGrossSalesAsync(DateTime startDate, DateTime endDate)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        
        string invSql = @"SELECT COALESCE(SUM(GrandTotal), 0.0) FROM Invoices WHERE InvoiceDate >= @Start AND InvoiceDate <= @End AND Status = 1;";
        string retSql = @"SELECT COALESCE(SUM(RefundAmount), 0.0) FROM Returns WHERE ReturnDate >= @Start AND ReturnDate <= @End;";
        
        var startStr = startDate.ToString("yyyy-MM-dd HH:mm:ss");
        var endStr = endDate.ToString("yyyy-MM-dd HH:mm:ss");

        var invSum = await conn.ExecuteScalarAsync<decimal>(invSql, new { Start = startStr, End = endStr }).ConfigureAwait(false);
        
        decimal retSum = 0;
        try { retSum = await conn.ExecuteScalarAsync<decimal>(retSql, new { Start = startStr, End = endStr }).ConfigureAwait(false); }
        catch { /* Table might not exist in sqlite yet */ }

        return invSum - retSum;
    }

    public async Task<decimal> GetActualTaxCollectedAsync(DateTime startDate, DateTime endDate)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        
        string invSql = @"SELECT COALESCE(SUM(TaxAmount), 0.0) FROM Invoices WHERE InvoiceDate >= @Start AND InvoiceDate <= @End AND Status = 1;";
        string retSql = @"SELECT COALESCE(SUM(TaxRefunded), 0.0) FROM Returns WHERE ReturnDate >= @Start AND ReturnDate <= @End;";
        
        var startStr = startDate.ToString("yyyy-MM-dd HH:mm:ss");
        var endStr = endDate.ToString("yyyy-MM-dd HH:mm:ss");

        decimal invSum = 0;
        try { invSum = await conn.ExecuteScalarAsync<decimal>(invSql, new { Start = startStr, End = endStr }).ConfigureAwait(false); }
        catch { /* Column might not exist */ }
        
        decimal retSum = 0;
        try { retSum = await conn.ExecuteScalarAsync<decimal>(retSql, new { Start = startStr, End = endStr }).ConfigureAwait(false); }
        catch { /* Column might not exist */ }

        return invSum - retSum;
    }
    // Feature 9: Shortage Demand List
    public async Task<IReadOnlyList<ShortageDemandDto>> GetShortageDemandReportAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT m.Id AS MedicineId,
                   m.Name AS MedicineName,
                   m.Composition,
                   m.ReorderLevel,
                   (SELECT IFNULL(SUM(QuantityOnHand), 0) FROM Batches WHERE MedicineId = m.Id AND (ExpiryDate IS NULL OR ExpiryDate = '' OR date(ExpiryDate) >= date('now'))) AS TotalOnHand,
                   (SELECT IFNULL(SUM(QuantityRequested), 0) FROM RefusedSales WHERE ItemSearchText = m.Name OR ItemSearchText = m.Barcode) AS RefusedQtyRequested
              FROM Medicines m
             WHERE (SELECT IFNULL(SUM(QuantityOnHand), 0) FROM Batches WHERE MedicineId = m.Id AND (ExpiryDate IS NULL OR ExpiryDate = '' OR date(ExpiryDate) >= date('now'))) < m.ReorderLevel
                OR EXISTS (SELECT 1 FROM RefusedSales WHERE ItemSearchText = m.Name OR ItemSearchText = m.Barcode)
             ORDER BY m.Name ASC;";
        var rows = await conn.QueryAsync<ShortageDemandDto>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<User?> GetUserAsync(string username)
    {
        if (_useSupabase)
        {
            try
            {
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Get, $"Users?Username=eq.{Uri.EscapeDataString(username)}").ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var users = JsonSerializer.Deserialize<List<User>>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    return users?.FirstOrDefault();
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "SELECT * FROM Users WHERE Username = @Username COLLATE NOCASE LIMIT 1;";
        return await conn.QueryFirstOrDefaultAsync<User>(sql, new { Username = username }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<User>> GetAllUsersAsync()
    {
        if (_useSupabase)
        {
            try
            {
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Get, "Users?select=*").ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var users = JsonSerializer.Deserialize<List<User>>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    return users ?? new List<User>();
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT * FROM Users 
            ORDER BY 
                CASE 
                    WHEN UserRole = 'SuperAdmin' THEN 1 
                    WHEN UserRole = 'Manager' THEN 2 
                    ELSE 3 
                END, 
                CreatedBy ASC, 
                Username ASC;";
        var list = await conn.QueryAsync<User>(sql).ConfigureAwait(false);
        return list.ToList();
    }

    public async Task CreateUserAsync(User user)
    {
        if (_useSupabase)
        {
            try
            {
                var payload = new
                {
                    Username = user.Username,
                    PasswordHash = user.PasswordHash,
                    UserRole = user.UserRole,
                    CreatedBy = user.CreatedBy,
                    LicenseKey = user.LicenseKey,
                    IsLocked = user.IsLocked
                };
                var json = JsonSerializer.Serialize(payload);
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Post, "Users", json).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase insert failed: {resp.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "INSERT INTO Users (Username, PasswordHash, UserRole, CreatedBy, LicenseKey, IsLocked) VALUES (@Username, @PasswordHash, @UserRole, @CreatedBy, @LicenseKey, @IsLocked);";
        await conn.ExecuteAsync(sql, user).ConfigureAwait(false);
    }

    public async Task DeleteUserAsync(string username)
    {
        if (_useSupabase)
        {
            try
            {
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Delete, $"Users?Username=eq.{Uri.EscapeDataString(username)}").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase delete failed: {resp.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "DELETE FROM Users WHERE Username = @Username COLLATE NOCASE;";
        await conn.ExecuteAsync(sql, new { Username = username }).ConfigureAwait(false);
    }

    public async Task PurgeAllExceptSuperadminAsync()
    {
        if (_useSupabase)
        {
            try
            {
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Delete, "Users?Username=neq.superadmin").ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase purge failed: {resp.StatusCode} - {body}");
                }

                var updatePayload = new { UserRole = "SuperAdmin" };
                var json = JsonSerializer.Serialize(updatePayload);
                using var respUpdate = await SendSupabaseRequestAsync(HttpMethod.Patch, "Users?Username=eq.superadmin", json).ConfigureAwait(false);
                if (!respUpdate.IsSuccessStatusCode)
                {
                    var body = await respUpdate.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase update superadmin role failed: {respUpdate.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sqlDelete = "DELETE FROM Users WHERE Username <> 'superadmin' COLLATE NOCASE;";
        await conn.ExecuteAsync(sqlDelete).ConfigureAwait(false);

        const string sqlUpdate = "UPDATE Users SET UserRole = 'SuperAdmin' WHERE Username = 'superadmin' COLLATE NOCASE;";
        await conn.ExecuteAsync(sqlUpdate).ConfigureAwait(false);
    }

    public async Task UpdateUserLockoutStatusAsync(string username, bool isLocked)
    {
        if (_useSupabase)
        {
            try
            {
                var payload = new { IsLocked = isLocked ? 1 : 0 };
                var json = JsonSerializer.Serialize(payload);
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Patch, $"Users?Username=eq.{Uri.EscapeDataString(username)}", json).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase update lockout failed: {resp.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "UPDATE Users SET IsLocked = @IsLocked WHERE Username = @Username COLLATE NOCASE;";
        await conn.ExecuteAsync(sql, new { Username = username, IsLocked = isLocked ? 1 : 0 }).ConfigureAwait(false);
    }

    public async Task UpdateUserPasswordAsync(string username, string passwordHash)
    {
        if (_useSupabase)
        {
            try
            {
                var payload = new { PasswordHash = passwordHash };
                var json = JsonSerializer.Serialize(payload);
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Patch, $"Users?Username=eq.{Uri.EscapeDataString(username)}", json).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase update password failed: {resp.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "UPDATE Users SET PasswordHash = @PasswordHash WHERE Username = @Username COLLATE NOCASE;";
        await conn.ExecuteAsync(sql, new { Username = username, PasswordHash = passwordHash }).ConfigureAwait(false);
    }

    public async Task UpdateUserLicenseKeyAsync(string username, string licenseKey)
    {
        if (_useSupabase)
        {
            try
            {
                var payload = new { LicenseKey = licenseKey };
                var json = JsonSerializer.Serialize(payload);
                using var resp = await SendSupabaseRequestAsync(HttpMethod.Patch, $"Users?Username=eq.{Uri.EscapeDataString(username)}", json).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException($"Supabase update license key failed: {resp.StatusCode} - {body}");
                }
                return;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to contact Supabase server: " + ex.Message, ex);
            }
        }

        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "UPDATE Users SET LicenseKey = @LicenseKey WHERE Username = @Username COLLATE NOCASE;";
        await conn.ExecuteAsync(sql, new { Username = username, LicenseKey = licenseKey }).ConfigureAwait(false);
    }

    public async Task<LicenseRegistryEntry?> GetLatestLicenseAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "SELECT * FROM LicenseRegistry ORDER BY LicenseID DESC LIMIT 1;";
        return await conn.QueryFirstOrDefaultAsync<LicenseRegistryEntry>(sql).ConfigureAwait(false);
    }

    public async Task SaveLicenseAsync(LicenseRegistryEntry license)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "INSERT INTO LicenseRegistry (EncryptedKey, ExpirationDate, IsBlocked) VALUES (@EncryptedKey, @ExpirationDate, @IsBlocked);";
        await conn.ExecuteAsync(sql, license).ConfigureAwait(false);
    }

    public async Task<DateTime?> GetLastInvoiceDateAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = "SELECT MAX(InvoiceDate) FROM Invoices;";
        var dateStr = await conn.ExecuteScalarAsync<string>(sql).ConfigureAwait(false);
        if (string.IsNullOrEmpty(dateStr)) return null;
        if (DateTime.TryParse(dateStr, out var dt)) return dt;
        return null;
    }

    public async Task<FbrSystemSettingsDto> GetFbrSettingsAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var settings = await conn.QueryFirstOrDefaultAsync<FbrSystemSettingsDto>("SELECT * FROM FbrSystemSettings LIMIT 1;").ConfigureAwait(false);
        if (settings == null)
        {
            settings = new FbrSystemSettingsDto();
            await conn.ExecuteAsync(@"
                INSERT INTO FbrSystemSettings (FbrPosId, BearerToken, IsSandboxMode, IsFbrEnabled, DefaultPctCode)
                VALUES (@FbrPosId, @BearerToken, @IsSandboxMode, @IsFbrEnabled, @DefaultPctCode);", settings).ConfigureAwait(false);
        }
        return settings;
    }

    public async Task SaveFbrSettingsAsync(FbrSystemSettingsDto settings)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM FbrSystemSettings;").ConfigureAwait(false);
        if (count == 0)
        {
            await conn.ExecuteAsync(@"
                INSERT INTO FbrSystemSettings (FbrPosId, BearerToken, IsSandboxMode, IsFbrEnabled, DefaultPctCode)
                VALUES (@FbrPosId, @BearerToken, @IsSandboxMode, @IsFbrEnabled, @DefaultPctCode);", settings).ConfigureAwait(false);
        }
        else
        {
            await conn.ExecuteAsync(@"
                UPDATE FbrSystemSettings
                SET FbrPosId = @FbrPosId,
                    BearerToken = @BearerToken,
                    IsSandboxMode = @IsSandboxMode,
                    IsFbrEnabled = @IsFbrEnabled,
                    DefaultPctCode = @DefaultPctCode;", settings).ConfigureAwait(false);
        }
    }

    public async Task EnqueueFbrOfflineAsync(string localInvoiceNumber, string jsonPayload)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(@"
            INSERT INTO FbrOfflineQueue (LocalInvoiceNumber, JsonPayload, CreatedAt, IsSynced)
            VALUES (@LocalInvoiceNumber, @JsonPayload, @CreatedAt, 0);", new
        {
            LocalInvoiceNumber = localInvoiceNumber,
            JsonPayload = jsonPayload,
            CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<FbrOfflineQueueItem>> GetPendingFbrQueueAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var items = await conn.QueryAsync<FbrOfflineQueueItem>("SELECT * FROM FbrOfflineQueue WHERE IsSynced = 0 ORDER BY QueueID ASC;").ConfigureAwait(false);
        return items.ToList();
    }

    public async Task MarkFbrQueueSyncedAsync(int queueId)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync("UPDATE FbrOfflineQueue SET IsSynced = 1 WHERE QueueID = @QueueID;", new { QueueID = queueId }).ConfigureAwait(false);
    }

    public async Task UpdateInvoiceFbrDataAsync(int invoiceId, string fbrInvoiceNumber, string qrCodeData)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(@"
            UPDATE Invoices
            SET FbrInvoiceNumber = @FbrInvoiceNumber,
                FbrQrCodeData = @FbrQrCodeData
            WHERE Id = @Id;", new
        {
            Id = invoiceId,
            FbrInvoiceNumber = fbrInvoiceNumber,
            FbrQrCodeData = qrCodeData
        }).ConfigureAwait(false);
    }
}

// ----------------------------------------------------------------------------
//  DTOs needed for the 9 business modules
// ----------------------------------------------------------------------------
public class RefusedSaleDto
{
    public int RefusedSaleID { get; set; }
    public string ItemSearchText { get; set; } = string.Empty;
    public int QuantityRequested { get; set; }
    public string Timestamp { get; set; } = string.Empty;
}

public class GenericSubstitutionDto
{
    public string MedicineName { get; set; } = string.Empty;
    public string BatchNo { get; set; } = string.Empty;
    public int QuantityOnHand { get; set; }
    public decimal MRP { get; set; }
    public string ExpiryDate { get; set; } = string.Empty;
}

public class DraftInvoiceDto
{
    public int Id { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public string InvoiceDate { get; set; } = string.Empty;
    public decimal GrandTotal { get; set; }
    public string? Notes { get; set; }
}

public class SupplierDto
{
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? ContactNumber { get; set; }
    public decimal CurrentBalance { get; set; }

    public string Name => SupplierName;
    public string Phone => ContactNumber ?? string.Empty;
    public override string ToString() => SupplierName;
}

public class ExpenseDto
{
    public int ExpenseID { get; set; }
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public string Timestamp { get; set; } = string.Empty;
}

public class MedicineAlertReportDto
{
    public int MedicineId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public string Barcode { get; set; } = string.Empty;
    public string AlertNote { get; set; } = string.Empty;
    public string UpdatedAt { get; set; } = string.Empty;
}

public class ShortageDemandDto
{
    public int MedicineId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public string? Composition { get; set; }
    public int ReorderLevel { get; set; }
    public int TotalOnHand { get; set; }
    public int RefusedQtyRequested { get; set; }
}

public class PurchaseReturnReportDto
{
    public int ReturnId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string MedicineName { get; set; } = string.Empty;
    public string BatchNumber { get; set; } = string.Empty;
    public int UnitsReturned { get; set; }
    public decimal CreditAmount { get; set; }
    public string Timestamp { get; set; } = string.Empty;
}

public class SupplierTransactionDto
{
    public int LedgerID { get; set; }
    public string TransactionType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal RunningBalance { get; set; }
    public string Timestamp { get; set; } = string.Empty;
}

public class BatchForReturnDto
{
    public int Id { get; set; }
    public int MedicineId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public string BatchNo { get; set; } = string.Empty;
    public int QuantityOnHand { get; set; }
    public string ExpiryDate { get; set; } = string.Empty;
    public decimal MRP { get; set; }
}
