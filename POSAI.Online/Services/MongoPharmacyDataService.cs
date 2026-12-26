using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Driver;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Services;
using POSAI.Online.Models;

namespace POSAI.Online.Services;

public class MongoPharmacyDataService : IPharmacyDataService
{
    private readonly MongoDbContext _db;

    public MongoPharmacyDataService(MongoDbContext db)
    {
        _db = db;
    }

    public Task MigrateDatabaseAsync()
    {
        return Task.CompletedTask;
    }

    // --- Users & Security ---
    public async Task<User?> GetUserAsync(string username)
    {
        var doc = await _db.Users.Find(u => u.Username.ToLower() == username.Trim().ToLower()).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return null;

        return new User
        {
            UserID = doc.Id != null ? Math.Abs(doc.Id.GetHashCode()) : 1,
            Username = doc.Username,
            PasswordHash = doc.PasswordHash,
            UserRole = doc.UserRole,
            CreatedBy = doc.CreatedBy,
            LicenseKey = doc.StoreId,
            IsLocked = doc.IsLocked ? 1 : 0
        };
    }

    public async Task<IReadOnlyList<User>> GetAllUsersAsync()
    {
        var docs = await _db.Users.Find(_ => true).ToListAsync().ConfigureAwait(false);
        return docs.Select(doc => new User
        {
            UserID = doc.Id != null ? Math.Abs(doc.Id.GetHashCode()) : 1,
            Username = doc.Username,
            PasswordHash = doc.PasswordHash,
            UserRole = doc.UserRole,
            CreatedBy = doc.CreatedBy,
            LicenseKey = doc.StoreId,
            IsLocked = doc.IsLocked ? 1 : 0
        }).ToList();
    }

    public async Task CreateUserAsync(User user)
    {
        var existing = await _db.Users.Find(u => u.Username.ToLower() == user.Username.Trim().ToLower()).FirstOrDefaultAsync().ConfigureAwait(false);
        if (existing != null)
        {
            throw new InvalidOperationException($"Username '{user.Username}' is already taken.");
        }

        var doc = new UserDoc
        {
            Username = user.Username.Trim(),
            PasswordHash = user.PasswordHash,
            UserRole = user.UserRole,
            CreatedBy = user.CreatedBy,
            StoreId = user.LicenseKey ?? string.Empty,
            IsLocked = user.IsLocked == 1,
            CreatedAt = DateTime.UtcNow
        };

        await _db.Users.InsertOneAsync(doc).ConfigureAwait(false);
    }

    public async Task DeleteUserAsync(string username)
    {
        await _db.Users.DeleteOneAsync(u => u.Username.ToLower() == username.Trim().ToLower()).ConfigureAwait(false);
    }

    public async Task PurgeAllExceptSuperadminAsync()
    {
        await _db.Users.DeleteManyAsync(u => u.Username.ToLower() != "superadmin").ConfigureAwait(false);
        var update = Builders<UserDoc>.Update.Set(u => u.UserRole, "SuperAdmin");
        await _db.Users.UpdateOneAsync(u => u.Username.ToLower() == "superadmin", update).ConfigureAwait(false);
    }

    public async Task UpdateUserLockoutStatusAsync(string username, bool isLocked)
    {
        var update = Builders<UserDoc>.Update.Set(u => u.IsLocked, isLocked);
        await _db.Users.UpdateOneAsync(u => u.Username.ToLower() == username.Trim().ToLower(), update).ConfigureAwait(false);
    }

    public async Task UpdateUserPasswordAsync(string username, string newPasswordHash)
    {
        var update = Builders<UserDoc>.Update.Set(u => u.PasswordHash, newPasswordHash);
        await _db.Users.UpdateOneAsync(u => u.Username.ToLower() == username.Trim().ToLower(), update).ConfigureAwait(false);
    }

    public async Task UpdateUserLicenseKeyAsync(string username, string licenseKey)
    {
        var update = Builders<UserDoc>.Update.Set(u => u.StoreId, licenseKey ?? string.Empty);
        await _db.Users.UpdateOneAsync(u => u.Username.ToLower() == username.Trim().ToLower(), update).ConfigureAwait(false);
    }

    // --- Refused Sales ---
    public async Task LogRefusedSaleAsync(string itemSearchText, int quantityRequested)
    {
        try
        {
            var col = _db.Database.GetCollection<BsonDocument>("RefusedSales");
            var doc = new BsonDocument
            {
                { "ItemSearchText", itemSearchText },
                { "QuantityRequested", quantityRequested },
                { "Timestamp", DateTime.UtcNow.ToString("o") }
            };
            await col.InsertOneAsync(doc).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task<IReadOnlyList<RefusedSaleDto>> GetRecentRefusedSalesAsync()
    {
        var list = new List<RefusedSaleDto>();
        try
        {
            var col = _db.Database.GetCollection<BsonDocument>("RefusedSales");
            var docs = await col.Find(_ => true)
                .Sort(Builders<BsonDocument>.Sort.Descending("Timestamp"))
                .Limit(100)
                .ToListAsync().ConfigureAwait(false);

            foreach (var d in docs)
            {
                list.Add(new RefusedSaleDto
                {
                    RefusedSaleID = d.Contains("_id") ? Math.Abs(d["_id"].GetHashCode()) : 1,
                    ItemSearchText = d.Contains("ItemSearchText") ? d["ItemSearchText"].AsString : "",
                    QuantityRequested = d.Contains("QuantityRequested") ? d["QuantityRequested"].AsInt32 : 1,
                    Timestamp = d.Contains("Timestamp") ? d["Timestamp"].AsString : DateTime.Now.ToString("o")
                });
            }
        }
        catch { }
        return list;
    }

    // --- Generic Substitutions ---
    public async Task<IReadOnlyList<GenericSubstitutionDto>> GetGenericSubstitutionsAsync(int medicineId)
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var target = await medsCol.Find(m => m.MedId == medicineId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (target == null || string.IsNullOrWhiteSpace(target.Composition)) return new List<GenericSubstitutionDto>();

        var comp = target.Composition.ToLower();
        var matches = await medsCol.Find(m => m.MedId != medicineId && m.IsActive && m.Composition != null && m.Composition.ToLower().Contains(comp))
            .ToListAsync().ConfigureAwait(false);

        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
        var list = new List<GenericSubstitutionDto>();

        foreach (var m in matches)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.MedId && b.IsActive && b.QuantityOnHand > 0).ToListAsync().ConfigureAwait(false);
            var stock = batches.Sum(b => b.QuantityOnHand);
            var firstBatch = batches.FirstOrDefault();

            list.Add(new GenericSubstitutionDto
            {
                MedicineName = m.Name,
                BatchNo = firstBatch?.BatchNo ?? "",
                QuantityOnHand = stock,
                MRP = firstBatch?.MRP ?? 0,
                ExpiryDate = firstBatch?.ExpiryDate.ToString("yyyy-MM-dd") ?? ""
            });
        }
        return list;
    }

    // --- Item Notes & Alerts ---
    public async Task<string?> GetAlertNoteAsync(int medicineId)
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var med = await medsCol.Find(m => m.MedId == medicineId).FirstOrDefaultAsync().ConfigureAwait(false);
        return med?.AlertNote;
    }

    public async Task SaveAlertNoteAsync(int medicineId, string? alertNote)
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var update = Builders<MongoMedicineDoc>.Update.Set(m => m.AlertNote, alertNote);
        await medsCol.UpdateOneAsync(m => m.MedId == medicineId, update).ConfigureAwait(false);
    }

    // --- Draft Invoices ---
    public async Task<int> SaveInvoiceAsDraftAsync(CheckoutRequest req)
    {
        var col = _db.Database.GetCollection<BsonDocument>("DraftInvoices");
        var count = (int)await col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var draftId = count + 1;
        var doc = new BsonDocument
        {
            { "DraftId", draftId },
            { "ReqJson", System.Text.Json.JsonSerializer.Serialize(req) },
            { "CreatedAt", DateTime.UtcNow.ToString("o") }
        };
        await col.InsertOneAsync(doc).ConfigureAwait(false);
        return draftId;
    }

    public async Task<IReadOnlyList<DraftInvoiceDto>> GetDraftInvoicesAsync()
    {
        var col = _db.Database.GetCollection<BsonDocument>("DraftInvoices");
        var docs = await col.Find(_ => true).ToListAsync().ConfigureAwait(false);
        var list = new List<DraftInvoiceDto>();
        foreach (var d in docs)
        {
            var req = System.Text.Json.JsonSerializer.Deserialize<CheckoutRequest>(d["ReqJson"].AsString);
            var grandTotal = req?.Lines.Sum(l => l.UnitPrice * l.Quantity) ?? 0;
            list.Add(new DraftInvoiceDto
            {
                Id = d["DraftId"].AsInt32,
                InvoiceNo = $"DRAFT-{d["DraftId"].AsInt32:D4}",
                CustomerName = req?.CustomerId?.ToString() ?? "Walk-in Customer",
                InvoiceDate = d["CreatedAt"].AsString,
                GrandTotal = grandTotal
            });
        }
        return list;
    }

    public async Task<CheckoutRequest> LoadDraftInvoiceAsync(int invoiceId)
    {
        var col = _db.Database.GetCollection<BsonDocument>("DraftInvoices");
        var doc = await col.Find(Builders<BsonDocument>.Filter.Eq("DraftId", invoiceId)).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) throw new InvalidOperationException("Draft invoice not found");
        var req = System.Text.Json.JsonSerializer.Deserialize<CheckoutRequest>(doc["ReqJson"].AsString);
        await col.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("DraftId", invoiceId)).ConfigureAwait(false);
        return req!;
    }

    public async Task DeleteDraftInvoiceAsync(int invoiceId)
    {
        var col = _db.Database.GetCollection<BsonDocument>("DraftInvoices");
        await col.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("DraftId", invoiceId)).ConfigureAwait(false);
    }

    // --- Suppliers ---
    public async Task<IReadOnlyList<SupplierDto>> GetAllSuppliersAsync()
    {
        var suppCol = _db.Database.GetCollection<MongoSupplierDoc>("Suppliers");
        var docs = await suppCol.Find(s => s.IsActive).ToListAsync().ConfigureAwait(false);
        return docs.Select(s => new SupplierDto
        {
            SupplierId = s.SuppId,
            SupplierName = s.Name,
            ContactNumber = s.Phone,
            CurrentBalance = s.CurrentBalance
        }).ToList();
    }

    public async Task CreateSupplierAsync(string name, string? phone, string? contactPerson, string? address, decimal openingBalance)
    {
        var suppCol = _db.Database.GetCollection<MongoSupplierDoc>("Suppliers");
        var count = (int)await suppCol.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var doc = new MongoSupplierDoc
        {
            SuppId = count + 1,
            Name = name,
            Phone = phone,
            ContactPerson = contactPerson,
            Address = address,
            OpeningBalance = openingBalance,
            CurrentBalance = openingBalance,
            IsActive = true
        };
        await suppCol.InsertOneAsync(doc).ConfigureAwait(false);
    }

    public async Task ProcessSupplierPaymentAsync(int supplierId, decimal amount, string? notes, string type = "PAYMENT")
    {
        var suppCol = _db.Database.GetCollection<MongoSupplierDoc>("Suppliers");
        var supplier = await suppCol.Find(s => s.SuppId == supplierId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (supplier != null)
        {
            decimal balanceDelta = (type == "PAYMENT" || type == "RETURN_CREDIT") ? -amount : amount;
            var update = Builders<MongoSupplierDoc>.Update.Set(s => s.CurrentBalance, supplier.CurrentBalance + balanceDelta);
            await suppCol.UpdateOneAsync(s => s.Id == supplier.Id, update).ConfigureAwait(false);
        }

        var txCol = _db.Database.GetCollection<MongoSupplierTransactionDoc>("SupplierTransactions");
        var txDoc = new MongoSupplierTransactionDoc
        {
            SupplierId = supplierId,
            Amount = amount,
            Type = type,
            TransactionDate = DateTime.UtcNow,
            Notes = notes
        };
        await txCol.InsertOneAsync(txDoc).ConfigureAwait(false);
    }

    public async Task ProcessPurchaseReturnAsync(int batchId, int supplierId, int units, decimal creditAmount)
    {
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
        var batchUpdate = Builders<MongoBatchDoc>.Update.Inc(b => b.QuantityOnHand, -units);
        await batchesCol.UpdateOneAsync(b => b.BatchId == batchId, batchUpdate).ConfigureAwait(false);

        await ProcessSupplierPaymentAsync(supplierId, creditAmount, $"Purchase Return for Batch #{batchId}", "RETURN_CREDIT").ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PurchaseReturnReportDto>> GetPurchaseReturnsReportAsync()
    {
        var list = new List<PurchaseReturnReportDto>();
        return await Task.FromResult<IReadOnlyList<PurchaseReturnReportDto>>(list).ConfigureAwait(false);
    }

    // --- Expenses ---
    public async Task LogExpenseAsync(string category, decimal amount, string? description)
    {
        var expCol = _db.Database.GetCollection<MongoExpenseDoc>("Expenses");
        var doc = new MongoExpenseDoc
        {
            Category = category,
            Amount = amount,
            Description = description,
            ExpenseDate = DateTime.UtcNow
        };
        await expCol.InsertOneAsync(doc).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ExpenseDto>> GetRecentExpensesAsync()
    {
        var expCol = _db.Database.GetCollection<MongoExpenseDoc>("Expenses");
        var docs = await expCol.Find(_ => true).Sort(Builders<MongoExpenseDoc>.Sort.Descending(e => e.ExpenseDate)).Limit(100).ToListAsync().ConfigureAwait(false);
        return docs.Select(e => new ExpenseDto
        {
            ExpenseID = Math.Abs(e.Id.GetHashCode()),
            Category = e.Category,
            Amount = e.Amount,
            Description = e.Description,
            Timestamp = e.ExpenseDate.ToString("o")
        }).ToList();
    }

    public async Task<IReadOnlyList<ExpenseDto>> GetExpensesByDateRangeAsync(DateTime from, DateTime to)
    {
        var expCol = _db.Database.GetCollection<MongoExpenseDoc>("Expenses");
        var startDate = from.Date;
        var endDate = to.Date.AddDays(1).AddTicks(-1);
        var docs = await expCol.Find(e => e.ExpenseDate >= startDate && e.ExpenseDate <= endDate)
            .Sort(Builders<MongoExpenseDoc>.Sort.Descending(e => e.ExpenseDate))
            .ToListAsync().ConfigureAwait(false);

        return docs.Select(e => new ExpenseDto
        {
            ExpenseID = Math.Abs(e.Id.GetHashCode()),
            Category = e.Category,
            Amount = e.Amount,
            Description = e.Description,
            Timestamp = e.ExpenseDate.ToString("yyyy-MM-dd HH:mm")
        }).ToList();
    }

    public async Task<IReadOnlyList<MedicineAlertReportDto>> GetMedicineAlertsAsync()
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var docs = await medsCol.Find(m => m.IsActive && m.AlertNote != null && m.AlertNote != "")
            .Sort(Builders<MongoMedicineDoc>.Sort.Ascending(m => m.Name))
            .ToListAsync().ConfigureAwait(false);

        return docs.Select(m => new MedicineAlertReportDto
        {
            MedicineId = m.MedId,
            MedicineName = m.Name,
            Barcode = m.Barcode ?? "",
            AlertNote = m.AlertNote ?? "",
            UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
        }).ToList();
    }

    // --- Shortage Demand & Reports ---
    public async Task<IReadOnlyList<ShortageDemandDto>> GetShortageDemandReportAsync()
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");

        var meds = await medsCol.Find(m => m.IsActive).ToListAsync().ConfigureAwait(false);
        var list = new List<ShortageDemandDto>();

        foreach (var m in meds)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.MedId && b.IsActive && b.QuantityOnHand > 0).ToListAsync().ConfigureAwait(false);
            var stock = batches.Sum(b => b.QuantityOnHand);
            if (stock <= m.ReorderLevel)
            {
                list.Add(new ShortageDemandDto
                {
                    MedicineId = m.MedId,
                    MedicineName = m.Name,
                    Composition = m.Composition,
                    ReorderLevel = m.ReorderLevel,
                    TotalOnHand = stock,
                    RefusedQtyRequested = Math.Max(0, m.ReorderLevel - stock + 10)
                });
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<BatchForReturnDto>> GetBatchesForReturnAsync()
    {
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");

        var batches = await batchesCol.Find(b => b.IsActive && b.QuantityOnHand > 0).ToListAsync().ConfigureAwait(false);
        var list = new List<BatchForReturnDto>();

        foreach (var b in batches)
        {
            var med = await medsCol.Find(m => m.MedId == b.MedicineId).FirstOrDefaultAsync().ConfigureAwait(false);
            list.Add(new BatchForReturnDto
            {
                Id = b.BatchId,
                MedicineId = b.MedicineId,
                MedicineName = med?.Name ?? "Medicine",
                BatchNo = b.BatchNo,
                ExpiryDate = b.ExpiryDate.ToString("yyyy-MM-dd"),
                QuantityOnHand = b.QuantityOnHand,
                MRP = b.MRP
            });
        }
        return list;
    }

    public async Task<IReadOnlyList<SupplierTransactionDto>> GetSupplierTransactionsAsync(int supplierId)
    {
        var txCol = _db.Database.GetCollection<MongoSupplierTransactionDoc>("SupplierTransactions");
        var docs = await txCol.Find(t => t.SupplierId == supplierId)
            .Sort(Builders<MongoSupplierTransactionDoc>.Sort.Ascending(t => t.TransactionDate))
            .ToListAsync().ConfigureAwait(false);

        var suppCol = _db.Database.GetCollection<MongoSupplierDoc>("Suppliers");
        var supplier = await suppCol.Find(s => s.SuppId == supplierId).FirstOrDefaultAsync().ConfigureAwait(false);
        decimal runningBalance = supplier?.OpeningBalance ?? 0m;

        var dtos = new List<SupplierTransactionDto>();
        foreach (var t in docs)
        {
            if (t.Type == "PAYMENT" || t.Type == "RETURN_CREDIT")
                runningBalance -= t.Amount;
            else
                runningBalance += t.Amount;

            dtos.Add(new SupplierTransactionDto
            {
                LedgerID = Math.Abs(t.Id.GetHashCode()),
                TransactionType = t.Type,
                Amount = t.Amount,
                RunningBalance = runningBalance,
                Timestamp = t.TransactionDate.ToString("o")
            });
        }

        dtos.Reverse();
        return dtos;
    }

    // --- FBR Tax & Sales ---
    public async Task<FbrTaxLedgerDto?> GetFbrTaxLedgerAsync(string fiscalYear)
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrTaxLedgers");
        var doc = await col.Find(Builders<BsonDocument>.Filter.Eq("FiscalYear", fiscalYear)).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return null;

        return new FbrTaxLedgerDto
        {
            FiscalYear = fiscalYear,
            GrossSales = doc.Contains("GrossSales") ? Convert.ToDecimal(doc["GrossSales"].AsDouble) : 0,
            TaxWithheldPaid = doc.Contains("TaxWithheldPaid") ? Convert.ToDecimal(doc["TaxWithheldPaid"].AsDouble) : 0
        };
    }

    public async Task SaveFbrTaxLedgerAsync(FbrTaxLedgerDto ledger)
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrTaxLedgers");
        var filter = Builders<BsonDocument>.Filter.Eq("FiscalYear", ledger.FiscalYear);
        var doc = new BsonDocument
        {
            { "FiscalYear", ledger.FiscalYear },
            { "GrossSales", Convert.ToDouble(ledger.GrossSales) },
            { "TaxWithheldPaid", Convert.ToDouble(ledger.TaxWithheldPaid) }
        };
        await col.ReplaceOneAsync(filter, doc, new ReplaceOptions { IsUpsert = true }).ConfigureAwait(false);
    }

    public async Task<decimal> GetGrossSalesAsync(DateTime startDate, DateTime endDate)
    {
        var invCol = _db.Database.GetCollection<MongoInvoiceDoc>("Invoices");
        var retCol = _db.Database.GetCollection<MongoReturnDoc>("Returns");
        
        var invDocs = await invCol.Find(i => i.InvoiceDate >= startDate && i.InvoiceDate <= endDate).ToListAsync().ConfigureAwait(false);
        var retDocs = await retCol.Find(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate).ToListAsync().ConfigureAwait(false);
        
        return invDocs.Sum(i => i.GrandTotal) - retDocs.Sum(r => r.RefundAmount);
    }

    public async Task<decimal> GetActualTaxCollectedAsync(DateTime startDate, DateTime endDate)
    {
        var invCol = _db.Database.GetCollection<MongoInvoiceDoc>("Invoices");
        var retCol = _db.Database.GetCollection<MongoReturnDoc>("Returns");
        
        var invDocs = await invCol.Find(i => i.InvoiceDate >= startDate && i.InvoiceDate <= endDate).ToListAsync().ConfigureAwait(false);
        var retDocs = await retCol.Find(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate).ToListAsync().ConfigureAwait(false);
        
        return invDocs.Sum(i => i.TaxAmount) - retDocs.Sum(r => r.TaxRefunded);
    }

    public async Task<LicenseRegistryEntry?> GetLatestLicenseAsync()
    {
        var col = _db.Database.GetCollection<BsonDocument>("LicenseRegistry");
        var doc = await col.Find(_ => true).Sort(Builders<BsonDocument>.Sort.Descending("_id")).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return null;

        return new LicenseRegistryEntry
        {
            LicenseID = 1,
            EncryptedKey = doc.Contains("EncryptedKey") ? doc["EncryptedKey"].AsString : "",
            ExpirationDate = doc.Contains("ExpirationDate") ? doc["ExpirationDate"].AsString : DateTime.Now.AddYears(1).ToString("yyyy-MM-dd"),
            IsBlocked = doc.Contains("IsBlocked") && doc["IsBlocked"].AsBoolean ? 1 : 0
        };
    }

    public async Task SaveLicenseAsync(LicenseRegistryEntry license)
    {
        var col = _db.Database.GetCollection<BsonDocument>("LicenseRegistry");
        var doc = new BsonDocument
        {
            { "EncryptedKey", license.EncryptedKey },
            { "ExpirationDate", license.ExpirationDate },
            { "IsBlocked", license.IsBlocked == 1 }
        };
        await col.InsertOneAsync(doc).ConfigureAwait(false);
    }

    public async Task<DateTime?> GetLastInvoiceDateAsync()
    {
        var invCol = _db.Database.GetCollection<BsonDocument>("Invoices");
        var doc = await invCol.Find(_ => true).Sort(Builders<BsonDocument>.Sort.Descending("InvoiceDate")).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc != null && doc.Contains("InvoiceDate") && DateTime.TryParse(doc["InvoiceDate"].AsString, out var dt))
        {
            return dt;
        }
        return null;
    }

    public async Task<FbrSystemSettingsDto> GetFbrSettingsAsync()
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrSystemSettings");
        var doc = await col.Find(_ => true).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null)
        {
            var defaults = new FbrSystemSettingsDto();
            var bdoc = new BsonDocument
            {
                { "FbrPosId", defaults.FbrPosId },
                { "BearerToken", defaults.BearerToken },
                { "IsSandboxMode", defaults.IsSandboxMode },
                { "IsFbrEnabled", defaults.IsFbrEnabled },
                { "DefaultPctCode", defaults.DefaultPctCode }
            };
            await col.InsertOneAsync(bdoc).ConfigureAwait(false);
            return defaults;
        }

        return new FbrSystemSettingsDto
        {
            FbrPosId = doc.Contains("FbrPosId") ? doc["FbrPosId"].AsString : "",
            BearerToken = doc.Contains("BearerToken") ? doc["BearerToken"].AsString : "",
            IsSandboxMode = doc.Contains("IsSandboxMode") && doc["IsSandboxMode"].AsBoolean,
            IsFbrEnabled = doc.Contains("IsFbrEnabled") && doc["IsFbrEnabled"].AsBoolean,
            DefaultPctCode = doc.Contains("DefaultPctCode") ? doc["DefaultPctCode"].AsString : "3004.9000"
        };
    }

    public async Task SaveFbrSettingsAsync(FbrSystemSettingsDto settings)
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrSystemSettings");
        var update = Builders<BsonDocument>.Update
            .Set("FbrPosId", settings.FbrPosId ?? "")
            .Set("BearerToken", settings.BearerToken ?? "")
            .Set("IsSandboxMode", settings.IsSandboxMode)
            .Set("IsFbrEnabled", settings.IsFbrEnabled)
            .Set("DefaultPctCode", settings.DefaultPctCode ?? "3004.9000");

        await col.UpdateOneAsync(FilterDefinition<BsonDocument>.Empty, update, new UpdateOptions { IsUpsert = true }).ConfigureAwait(false);
    }

    public async Task EnqueueFbrOfflineAsync(string localInvoiceNumber, string jsonPayload)
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrOfflineQueue");
        var doc = new BsonDocument
        {
            { "LocalInvoiceNumber", localInvoiceNumber },
            { "JsonPayload", jsonPayload },
            { "CreatedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
            { "IsSynced", false }
        };
        await col.InsertOneAsync(doc).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<FbrOfflineQueueItem>> GetPendingFbrQueueAsync()
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrOfflineQueue");
        var filter = Builders<BsonDocument>.Filter.Eq("IsSynced", false);
        var docs = await col.Find(filter).ToListAsync().ConfigureAwait(false);

        var list = new List<FbrOfflineQueueItem>();
        int idCounter = 1;
        foreach (var d in docs)
        {
            list.Add(new FbrOfflineQueueItem
            {
                QueueID = idCounter++,
                LocalInvoiceNumber = d.Contains("LocalInvoiceNumber") ? d["LocalInvoiceNumber"].AsString : "",
                JsonPayload = d.Contains("JsonPayload") ? d["JsonPayload"].AsString : "",
                CreatedAt = d.Contains("CreatedAt") ? d["CreatedAt"].AsString : "",
                IsSynced = false
            });
        }
        return list;
    }

    public async Task MarkFbrQueueSyncedAsync(int queueId)
    {
        var col = _db.Database.GetCollection<BsonDocument>("FbrOfflineQueue");
        var update = Builders<BsonDocument>.Update.Set("IsSynced", true);
        await col.UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, update).ConfigureAwait(false);
    }

    public async Task UpdateInvoiceFbrDataAsync(int invoiceId, string fbrInvoiceNumber, string qrCodeData)
    {
        var invCol = _db.Database.GetCollection<BsonDocument>("Invoices");
        var filter = Builders<BsonDocument>.Filter.Eq("Id", invoiceId);
        var update = Builders<BsonDocument>.Update
            .Set("FbrInvoiceNumber", fbrInvoiceNumber)
            .Set("FbrQrCodeData", qrCodeData);

        await invCol.UpdateOneAsync(filter, update).ConfigureAwait(false);
    }
}
