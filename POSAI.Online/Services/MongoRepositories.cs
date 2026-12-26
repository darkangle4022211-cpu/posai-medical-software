using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using MongoDB.Bson;
using MongoDB.Driver;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Core.Enums;
using POSAI.Data.Database;
using POSAI.Data.Repositories;

namespace POSAI.Online.Services;

#region Mongo BSON Documents
public class MongoMedicineDoc
{
    public ObjectId Id { get; set; }
    public int MedId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string? Manufacturer { get; set; }
    public string? Composition { get; set; }
    public string? PackSize { get; set; }
    public string? PackUnit { get; set; }
    public string Category { get; set; } = "Medical";
    public decimal TaxRatePct { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public string? AlertNote { get; set; }
    public string StoreId { get; set; } = string.Empty;
}

public class MongoBatchDoc
{
    public ObjectId Id { get; set; }
    public int BatchId { get; set; }
    public int MedicineId { get; set; }
    public string BatchNo { get; set; } = string.Empty;
    public DateTime ExpiryDate { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal MRP { get; set; }
    public int QuantityOnHand { get; set; }
    public string? SupplierName { get; set; }
    public int? SupplierId { get; set; }
    public string? PaymentMethod { get; set; }
    public bool IsActive { get; set; } = true;
    public string StoreId { get; set; } = string.Empty;
}

public class MongoCustomerDoc
{
    public ObjectId Id { get; set; }
    public int CustId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? Address { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string StoreId { get; set; } = string.Empty;
}

public class MongoCustomerPaymentDoc
{
    public ObjectId Id { get; set; }
    public int CustomerId { get; set; }
    public decimal Amount { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public string StoreId { get; set; } = string.Empty;
}

public class MongoSupplierDoc
{
    public ObjectId Id { get; set; }
    public int SuppId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string StoreId { get; set; } = string.Empty;
}

public class MongoSupplierTransactionDoc
{
    public ObjectId Id { get; set; }
    public int SupplierId { get; set; }
    public decimal Amount { get; set; }
    public string Type { get; set; } = "PAYMENT";
    public DateTime TransactionDate { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public string StoreId { get; set; } = string.Empty;
}

public class MongoInvoiceDoc
{
    public ObjectId Id { get; set; }
    public int InvId { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;
    public int? CustomerId { get; set; }
    public string PaymentMethod { get; set; } = "Cash";
    public decimal Subtotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal PaidAmount { get; set; }
    public string Status { get; set; } = "Completed";
    public string StoreId { get; set; } = string.Empty;
    public List<MongoInvoiceItemDoc> Items { get; set; } = new();
}

public class MongoInvoiceItemDoc
{
    public int MedicineId { get; set; }
    public int BatchId { get; set; }
    public string MedicineName { get; set; } = string.Empty;
    public string BatchNo { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal TaxRatePct { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal LineTotal { get; set; }
}

public class MongoHeldBillDoc
{
    public ObjectId Id { get; set; }
    public int BillId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string CartJson { get; set; } = "[]";
    public int? CustomerId { get; set; }
    public DateTime HeldAt { get; set; } = DateTime.UtcNow;
    public string StoreId { get; set; } = string.Empty;
}

public class MongoReturnDoc
{
    public ObjectId Id { get; set; }
    public int RetId { get; set; }
    public string ReturnNo { get; set; } = string.Empty;
    public int OriginalInvoiceId { get; set; }
    public int? CustomerId { get; set; }
    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;
    public decimal RefundAmount { get; set; }
    public decimal TaxRefunded { get; set; }
    public string? Notes { get; set; }
    public string StoreId { get; set; } = string.Empty;
    public List<MongoReturnItemDoc> Items { get; set; } = new();
}

public class MongoReturnItemDoc
{
    public int MedicineId { get; set; }
    public int? BatchId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineRefund { get; set; }
    public decimal LineTaxRefund { get; set; }
}

public class MongoExpenseDoc
{
    public ObjectId Id { get; set; }
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.UtcNow;
    public string StoreId { get; set; } = string.Empty;
}

public class MongoSettingDoc
{
    public ObjectId Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string StoreId { get; set; } = string.Empty;
}
#endregion

#region Repositories
public class MongoMedicineRepository : IMedicineRepository
{
    private readonly MongoDbContext _db;
    public MongoMedicineRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoMedicineDoc> Col => _db.Database.GetCollection<MongoMedicineDoc>("Medicines");

    public async Task<Medicine?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(m => m.MedId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<Medicine?> GetByBarcodeAsync(string barcode)
    {
        var doc = await Col.Find(m => m.Barcode == barcode).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<IReadOnlyList<Medicine>> SearchAsync(string query, int limit = 50)
    {
        var q = query.ToLower();
        var docs = await Col.Find(m => m.IsActive && (m.Name.ToLower().Contains(q) || (m.Barcode != null && m.Barcode.Contains(q)) || (m.Composition != null && m.Composition.ToLower().Contains(q))))
            .Limit(limit).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(m => m != null).ToList()!;
    }

    public async Task<IReadOnlyList<Medicine>> GetAllActiveAsync()
    {
        var docs = await Col.Find(m => m.IsActive).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(m => m != null).ToList()!;
    }

    public async Task<int> InsertAsync(Medicine m)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var medId = count + 1;
        var doc = new MongoMedicineDoc
        {
            MedId = medId,
            Name = m.Name,
            Barcode = m.Barcode,
            Manufacturer = m.Manufacturer,
            Composition = m.Composition,
            PackSize = m.PackSize,
            PackUnit = m.PackUnit,
            Category = string.IsNullOrWhiteSpace(m.Category) ? "Medical" : m.Category,
            TaxRatePct = m.TaxRatePct,
            ReorderLevel = m.ReorderLevel,
            IsActive = m.IsActive
        };
        await Col.InsertOneAsync(doc).ConfigureAwait(false);
        m.Id = medId;
        return medId;
    }

    public async Task UpdateAsync(Medicine m)
    {
        var update = Builders<MongoMedicineDoc>.Update
            .Set(x => x.Name, m.Name)
            .Set(x => x.Barcode, m.Barcode)
            .Set(x => x.Manufacturer, m.Manufacturer)
            .Set(x => x.Composition, m.Composition)
            .Set(x => x.PackSize, m.PackSize)
            .Set(x => x.PackUnit, m.PackUnit)
            .Set(x => x.Category, m.Category)
            .Set(x => x.TaxRatePct, m.TaxRatePct)
            .Set(x => x.ReorderLevel, m.ReorderLevel)
            .Set(x => x.IsActive, m.IsActive);
        await Col.UpdateOneAsync(x => x.MedId == m.Id, update).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(int id, bool active)
    {
        var update = Builders<MongoMedicineDoc>.Update.Set(x => x.IsActive, active);
        await Col.UpdateOneAsync(x => x.MedId == id, update).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MedicineSearchResult>> SearchWithStockAsync(string query, int limit = 50)
    {
        var meds = await SearchAsync(query, limit).ConfigureAwait(false);
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");

        var results = new List<MedicineSearchResult>();
        foreach (var m in meds)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.Id && b.IsActive && b.QuantityOnHand > 0 && b.ExpiryDate > DateTime.UtcNow)
                .Sort(Builders<MongoBatchDoc>.Sort.Ascending(b => b.ExpiryDate)).ToListAsync().ConfigureAwait(false);

            var totalStock = batches.Sum(b => b.QuantityOnHand);
            var earliestBatch = batches.FirstOrDefault();

            results.Add(new MedicineSearchResult
            {
                MedicineId = m.Id,
                Name = m.Name,
                Barcode = m.Barcode,
                Manufacturer = m.Manufacturer,
                Composition = m.Composition,
                Category = m.Category,
                TaxRatePct = m.TaxRatePct,
                TotalOnHand = totalStock,
                AvailableOnHand = totalStock,
                ExpiredOnHand = 0,
                EarliestExpiry = earliestBatch?.ExpiryDate.ToString("yyyy-MM-dd"),
                MRP = earliestBatch?.MRP ?? 0
            });
        }
        return results;
    }

    public async Task<(IReadOnlyList<MedicineSearchResult> Items, int TotalCount)> SearchWithStockPagedAsync(string query, string category, int page, int pageSize)
    {
        var q = (query ?? "").ToLower().Trim();
        var filterBuilder = Builders<MongoMedicineDoc>.Filter;
        var filter = filterBuilder.Eq(m => m.IsActive, true);
        
        if (!string.IsNullOrWhiteSpace(category) && category != "All")
        {
            filter &= filterBuilder.Eq(m => m.Category, category);
        }
        
        if (!string.IsNullOrEmpty(q))
        {
            filter &= filterBuilder.Or(
                filterBuilder.Regex(m => m.Name, new BsonRegularExpression(q, "i")),
                filterBuilder.Regex(m => m.Barcode, new BsonRegularExpression(q, "i")),
                filterBuilder.Regex(m => m.Manufacturer, new BsonRegularExpression(q, "i")),
                filterBuilder.Regex(m => m.Composition, new BsonRegularExpression(q, "i"))
            );
        }

        var totalCount = (int)await Col.CountDocumentsAsync(filter).ConfigureAwait(false);
        int offset = (page - 1) * pageSize;
        if (offset < 0) offset = 0;

        var docs = await Col.Find(filter)
            .Sort(Builders<MongoMedicineDoc>.Sort.Ascending(m => m.Name))
            .Skip(offset)
            .Limit(pageSize)
            .ToListAsync().ConfigureAwait(false);

        var meds = docs.Select(Map).Where(m => m != null).ToList();
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");

        var results = new List<MedicineSearchResult>();
        foreach (var m in meds)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.Id && b.IsActive && b.QuantityOnHand > 0 && b.ExpiryDate > DateTime.UtcNow)
                .Sort(Builders<MongoBatchDoc>.Sort.Ascending(b => b.ExpiryDate)).ToListAsync().ConfigureAwait(false);

            var totalStock = batches.Sum(b => b.QuantityOnHand);
            var earliestBatch = batches.FirstOrDefault();

            results.Add(new MedicineSearchResult
            {
                MedicineId = m!.Id,
                Name = m.Name,
                Barcode = m.Barcode,
                Manufacturer = m.Manufacturer,
                Composition = m.Composition,
                Category = m.Category,
                TaxRatePct = m.TaxRatePct,
                TotalOnHand = totalStock,
                AvailableOnHand = totalStock,
                ExpiredOnHand = 0,
                EarliestExpiry = earliestBatch?.ExpiryDate.ToString("yyyy-MM-dd"),
                MRP = earliestBatch?.MRP ?? 0
            });
        }
        return (results, totalCount);
    }

    public async Task<IReadOnlyList<MedicineSearchResult>> GetSoldOutItemsAsync()
    {
        var allMeds = await GetAllActiveAsync().ConfigureAwait(false);
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");

        var results = new List<MedicineSearchResult>();
        foreach (var m in allMeds)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.Id && b.IsActive && b.QuantityOnHand > 0).ToListAsync().ConfigureAwait(false);
            if (batches.Sum(b => b.QuantityOnHand) <= 0)
            {
                results.Add(new MedicineSearchResult
                {
                    MedicineId = m.Id,
                    Name = m.Name,
                    Barcode = m.Barcode,
                    Manufacturer = m.Manufacturer,
                    Composition = m.Composition,
                    Category = m.Category,
                    TaxRatePct = m.TaxRatePct,
                    TotalOnHand = 0,
                    AvailableOnHand = 0,
                    ExpiredOnHand = 0,
                    MRP = 0
                });
            }
        }
        return results;
    }

    private static Medicine? Map(MongoMedicineDoc? doc)
    {
        if (doc == null) return null;
        return new Medicine
        {
            Id = doc.MedId,
            Name = doc.Name,
            Barcode = doc.Barcode,
            Manufacturer = doc.Manufacturer,
            Composition = doc.Composition,
            PackSize = doc.PackSize,
            PackUnit = doc.PackUnit,
            Category = doc.Category,
            TaxRatePct = doc.TaxRatePct,
            ReorderLevel = doc.ReorderLevel,
            IsActive = doc.IsActive
        };
    }
}

public class MongoBatchRepository : IBatchRepository
{
    private readonly MongoDbContext _db;
    public MongoBatchRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoBatchDoc> Col => _db.Database.GetCollection<MongoBatchDoc>("Batches");

    public async Task<Batch?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(b => b.BatchId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<IReadOnlyList<Batch>> GetBatchesForMedicineAsync(int medicineId)
    {
        var docs = await Col.Find(b => b.MedicineId == medicineId && b.IsActive)
            .Sort(Builders<MongoBatchDoc>.Sort.Ascending(b => b.ExpiryDate)).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(b => b != null).ToList()!;
    }

    public Task DecrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty)
    {
        return DecrementQuantityInternalAsync(batchId, qty);
    }

    public Task IncrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty)
    {
        return IncrementQuantityInternalAsync(batchId, qty);
    }

    public async Task DecrementQuantityInternalAsync(int batchId, int qty)
    {
        var update = Builders<MongoBatchDoc>.Update.Inc(x => x.QuantityOnHand, -qty);
        await Col.UpdateOneAsync(x => x.BatchId == batchId, update).ConfigureAwait(false);
    }

    public async Task IncrementQuantityInternalAsync(int batchId, int qty)
    {
        var update = Builders<MongoBatchDoc>.Update.Inc(x => x.QuantityOnHand, qty);
        await Col.UpdateOneAsync(x => x.BatchId == batchId, update).ConfigureAwait(false);
    }

    public Task<int> InsertAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b) => InsertAsync(b);
    public Task UpdateAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b) => UpdateAsync(b);

    public async Task<int> InsertAsync(Batch b)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var batchId = count + 1;
        var doc = new MongoBatchDoc
        {
            BatchId = batchId,
            MedicineId = b.MedicineId,
            BatchNo = b.BatchNo,
            ExpiryDate = b.ExpiryDate,
            PurchasePrice = b.PurchasePrice,
            MRP = b.MRP,
            QuantityOnHand = b.QuantityOnHand,
            SupplierId = b.SupplierId,
            PaymentMethod = b.PaymentMethod,
            IsActive = true
        };
        await Col.InsertOneAsync(doc).ConfigureAwait(false);
        b.Id = batchId;
        return batchId;
    }

    public async Task UpdateAsync(Batch b)
    {
        var update = Builders<MongoBatchDoc>.Update
            .Set(x => x.BatchNo, b.BatchNo)
            .Set(x => x.ExpiryDate, b.ExpiryDate)
            .Set(x => x.PurchasePrice, b.PurchasePrice)
            .Set(x => x.MRP, b.MRP)
            .Set(x => x.QuantityOnHand, b.QuantityOnHand)
            .Set(x => x.SupplierId, b.SupplierId)
            .Set(x => x.PaymentMethod, b.PaymentMethod);
        await Col.UpdateOneAsync(x => x.BatchId == b.Id, update).ConfigureAwait(false);
    }

    private static Batch? Map(MongoBatchDoc? doc)
    {
        if (doc == null) return null;
        return new Batch
        {
            Id = doc.BatchId,
            MedicineId = doc.MedicineId,
            BatchNo = doc.BatchNo,
            ExpiryDate = doc.ExpiryDate,
            PurchasePrice = doc.PurchasePrice,
            MRP = doc.MRP,
            QuantityOnHand = doc.QuantityOnHand,
            SupplierId = doc.SupplierId,
            PaymentMethod = doc.PaymentMethod
        };
    }
}

public class MongoCustomerRepository : ICustomerRepository
{
    private readonly MongoDbContext _db;
    private readonly SqliteConnectionFactory? _sqliteFactory;

    public MongoCustomerRepository(MongoDbContext db, SqliteConnectionFactory? sqliteFactory = null)
    {
        _db = db;
        _sqliteFactory = sqliteFactory;
    }

    private IMongoCollection<MongoCustomerDoc> Col => _db.Database.GetCollection<MongoCustomerDoc>("Customers");
    private IMongoCollection<MongoCustomerPaymentDoc> PayCol => _db.Database.GetCollection<MongoCustomerPaymentDoc>("CustomerPayments");

    public async Task<Customer?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(c => c.CustId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null && id > 0)
        {
            var all = await Col.Find(_ => true).ToListAsync().ConfigureAwait(false);
            doc = all.FirstOrDefault(c => Map(c)?.Id == id);
        }
        return Map(doc);
    }

    public async Task<IReadOnlyList<Customer>> GetAllActiveAsync()
    {
        var docs = await Col.Find(c => c.IsActive).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(c => c != null).ToList()!;
    }

    public async Task<IReadOnlyList<Customer>> SearchAsync(string query, int limit = 50)
    {
        var q = (query ?? "").ToLower().Trim();
        var docs = await Col.Find(c => c.IsActive && (string.IsNullOrEmpty(q) || c.Name.ToLower().Contains(q) || (c.Phone != null && c.Phone.Contains(q))))
            .Limit(limit).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(c => c != null).ToList()!;
    }

    public async Task<int> InsertAsync(Customer c)
    {
        var all = await Col.Find(_ => true).ToListAsync().ConfigureAwait(false);
        int maxId = all.Select(x => x.CustId).DefaultIfEmpty(0).Max();
        var custId = maxId + 1;
        var doc = new MongoCustomerDoc
        {
            CustId = custId,
            Name = c.Name,
            Phone = c.Phone ?? "",
            Address = c.Address,
            OpeningBalance = c.OpeningBalance,
            CurrentBalance = c.CurrentBalance,
            IsActive = c.IsActive
        };
        await Col.InsertOneAsync(doc).ConfigureAwait(false);
        c.Id = custId;
        return custId;
    }

    public async Task UpdateAsync(Customer c)
    {
        var update = Builders<MongoCustomerDoc>.Update
            .Set(x => x.CustId, c.Id)
            .Set(x => x.Name, c.Name)
            .Set(x => x.Phone, c.Phone ?? "")
            .Set(x => x.Address, c.Address)
            .Set(x => x.OpeningBalance, c.OpeningBalance)
            .Set(x => x.CurrentBalance, c.CurrentBalance)
            .Set(x => x.IsActive, c.IsActive);
        var res = await Col.UpdateOneAsync(x => x.CustId == c.Id, update).ConfigureAwait(false);
        if (res.MatchedCount == 0 && !string.IsNullOrWhiteSpace(c.Name))
        {
            await Col.UpdateOneAsync(x => x.Name == c.Name, update).ConfigureAwait(false);
        }
    }

    public async Task SetActiveAsync(int id, bool active)
    {
        var update = Builders<MongoCustomerDoc>.Update.Set(x => x.IsActive, active);
        await Col.UpdateOneAsync(x => x.CustId == id, update).ConfigureAwait(false);
    }

    public async Task AdjustBalanceAsync(SqliteConnection conn, SqliteTransaction tx, int customerId, decimal delta)
    {
        var (doc, resolvedId) = await ResolveCustomerDocAsync(customerId).ConfigureAwait(false);
        if (doc != null)
        {
            var newBalance = doc.CurrentBalance + delta;
            var update = Builders<MongoCustomerDoc>.Update.Set(x => x.CurrentBalance, newBalance);
            await Col.UpdateOneAsync(x => x.Id == doc.Id, update).ConfigureAwait(false);
        }
    }

    public Task RecordPaymentAsync(SqliteConnection conn, SqliteTransaction? tx, CustomerPayment p)
    {
        return RecordCustomerPaymentTransactionAsync(p.CustomerId, p.Amount, p.Notes);
    }

    public Task RecordCustomerPaymentTransactionAsync(int customerId, decimal amountPaid, string? notes)
    {
        return RecordCustomerTransactionAsync(customerId, amountPaid, "PAYMENT", notes);
    }

    /// <summary>
    /// Finds the actual MongoDB document for a given customerId (which may be a hash-based ID
    /// from Map(), a sequential CustId, or even 0). Returns the document and its authoritative CustId.
    /// Also repairs CustId=0 documents by assigning a new sequential ID.
    /// </summary>
    private async Task<(MongoCustomerDoc? doc, int resolvedId)> ResolveCustomerDocAsync(int customerId)
    {
        // 1. Direct match by CustId
        var doc = await Col.Find(c => c.CustId == customerId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc != null) return (doc, doc.CustId);

        // 2. Try matching by Name through all docs (the hash-based ID from Map() won't match CustId)
        var allDocs = await Col.Find(_ => true).ToListAsync().ConfigureAwait(false);
        
        // Try hash-based ID match
        doc = allDocs.FirstOrDefault(d => {
            int hashId = d.CustId > 0 ? d.CustId : Math.Abs(d.Id.GetHashCode());
            if (hashId == 0) hashId = 1;
            return hashId == customerId;
        });

        if (doc == null && allDocs.Count == 1)
        {
            // Only one customer exists, use it
            doc = allDocs[0];
        }

        if (doc == null) return (null, customerId);

        // 3. Auto-repair: if CustId is 0, assign a proper sequential ID
        if (doc.CustId <= 0)
        {
            int maxId = allDocs.Where(x => x.CustId > 0).Select(x => x.CustId).DefaultIfEmpty(0).Max();
            int newId = maxId + 1;
            await Col.UpdateOneAsync(x => x.Id == doc.Id, 
                Builders<MongoCustomerDoc>.Update.Set(x => x.CustId, newId)).ConfigureAwait(false);
            doc.CustId = newId;
        }

        return (doc, doc.CustId);
    }

    public async Task RecordCustomerTransactionAsync(int customerId, decimal amount, string transactionType, string? notes)
    {
        var logPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug_transaction.log");
        void Log(string msg) { try { System.IO.File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\n"); } catch { } }

        Log($"=== START RecordCustomerTransactionAsync(customerId={customerId}, amount={amount}, type={transactionType}) ===");

        bool isAdd = transactionType == "ADD_UDHAAR" || transactionType == "CHARGE" || transactionType == "Add Debt / Udhaar";
        decimal balanceDelta = isAdd ? amount : -amount;
        decimal payRecordAmount = isAdd ? -amount : amount;

        Log($"isAdd={isAdd}, balanceDelta={balanceDelta}, payRecordAmount={payRecordAmount}");

        // Resolve the actual document regardless of what ID was passed
        var (doc, resolvedId) = await ResolveCustomerDocAsync(customerId).ConfigureAwait(false);

        Log($"ResolveCustomerDocAsync => doc={(doc != null ? $"Name={doc.Name}, CustId={doc.CustId}, MongoId={doc.Id}, CurrentBalance={doc.CurrentBalance}" : "NULL")}, resolvedId={resolvedId}");

        if (doc != null)
        {
            var newBalance = doc.CurrentBalance + balanceDelta;
            var update = Builders<MongoCustomerDoc>.Update.Set(x => x.CurrentBalance, newBalance);
            var result = await Col.UpdateOneAsync(x => x.Id == doc.Id, update).ConfigureAwait(false);
            Log($"MongoDB UpdateOneAsync => MatchedCount={result.MatchedCount}, ModifiedCount={result.ModifiedCount}");
            customerId = resolvedId;

            // Verify the update
            var verifyDoc = await Col.Find(x => x.Id == doc.Id).FirstOrDefaultAsync().ConfigureAwait(false);
            Log($"VERIFY after update => CurrentBalance={verifyDoc?.CurrentBalance}");
        }
        else
        {
            Log("WARNING: doc is NULL, skipping MongoDB balance update!");
        }

        // Store the payment record with the resolved ID
        var payDoc = new MongoCustomerPaymentDoc
        {
            CustomerId = resolvedId,
            Amount = payRecordAmount,
            PaymentDate = DateTime.UtcNow,
            Notes = notes
        };
        await PayCol.InsertOneAsync(payDoc).ConfigureAwait(false);
        Log($"Payment record inserted: CustomerId={resolvedId}, Amount={payRecordAmount}");

        if (_sqliteFactory != null)
        {
            try
            {
                await using var conn = await _sqliteFactory.OpenAsync().ConfigureAwait(false);
                var sqliteRows = await conn.ExecuteAsync(@"
                    UPDATE Customers
                       SET CurrentBalance = MAX(0, CurrentBalance + @Delta),
                           UpdatedAt      = datetime('now')
                     WHERE Id = @CustomerId;",
                    new { CustomerId = resolvedId, Delta = balanceDelta }).ConfigureAwait(false);
                Log($"SQLite UPDATE Customers => {sqliteRows} rows affected");

                await conn.ExecuteAsync(@"
                    INSERT INTO CustomerPayments (CustomerId, Amount, PaymentDate, Notes)
                    VALUES (@CustomerId, @Amount, datetime('now'), @Notes);",
                    new { CustomerId = resolvedId, Amount = payRecordAmount, Notes = notes }).ConfigureAwait(false);
                Log("SQLite INSERT CustomerPayments done");
            }
            catch (Exception ex) { Log($"SQLite ERROR: {ex.Message}"); }
        }
        else
        {
            Log("WARNING: _sqliteFactory is NULL");
        }

        Log("=== END RecordCustomerTransactionAsync ===\n");
    }

    public async Task<IReadOnlyList<CustomerOutstandingRow>> GetOutstandingAsync()
    {
        var docs = await Col.Find(c => c.IsActive && c.CurrentBalance > 0).ToListAsync().ConfigureAwait(false);
        var result = new List<CustomerOutstandingRow>();
        foreach (var c in docs)
        {
            // Auto-repair CustId if needed
            if (c.CustId <= 0)
            {
                var allDocs = await Col.Find(_ => true).ToListAsync().ConfigureAwait(false);
                int maxId = allDocs.Where(x => x.CustId > 0).Select(x => x.CustId).DefaultIfEmpty(0).Max();
                int newId = maxId + 1;
                await Col.UpdateOneAsync(x => x.Id == c.Id,
                    Builders<MongoCustomerDoc>.Update.Set(x => x.CustId, newId)).ConfigureAwait(false);
                c.CustId = newId;
            }
            var mapped = Map(c);
            if (mapped != null)
            {
                result.Add(new CustomerOutstandingRow
                {
                    CustomerId = mapped.Id,
                    CustomerName = mapped.Name,
                    Phone = mapped.Phone,
                    CurrentBalance = mapped.CurrentBalance
                });
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<CustomerPayment>> GetPaymentsAsync(int customerId, int limit = 100)
    {
        // Resolve the actual document to get the authoritative CustId
        var (doc, resolvedId) = await ResolveCustomerDocAsync(customerId).ConfigureAwait(false);
        
        // Search for payments matching either the passed ID or the resolved ID
        var filter = Builders<MongoCustomerPaymentDoc>.Filter.In(
            p => p.CustomerId, new[] { customerId, resolvedId }.Distinct());

        var docs = await PayCol.Find(filter)
            .Sort(Builders<MongoCustomerPaymentDoc>.Sort.Descending(p => p.PaymentDate))
            .Limit(limit).ToListAsync().ConfigureAwait(false);

        return docs.Select(p => new CustomerPayment
        {
            Id = Math.Abs(p.Id.GetHashCode()),
            CustomerId = resolvedId,
            Amount = p.Amount,
            PaymentDate = p.PaymentDate,
            Notes = p.Notes
        }).ToList();
    }

    private static Customer? Map(MongoCustomerDoc? doc)
    {
        if (doc == null) return null;
        int custId = doc.CustId;
        if (custId <= 0)
        {
            custId = Math.Abs(doc.Id.GetHashCode());
            if (custId == 0) custId = 1;
        }
        return new Customer
        {
            Id = custId,
            Name = doc.Name,
            Phone = doc.Phone,
            Address = doc.Address,
            OpeningBalance = doc.OpeningBalance,
            CurrentBalance = doc.CurrentBalance,
            IsActive = doc.IsActive
        };
    }
}

public class MongoSupplierRepository : ISupplierRepository
{
    private readonly MongoDbContext _db;
    public MongoSupplierRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoSupplierDoc> Col => _db.Database.GetCollection<MongoSupplierDoc>("Suppliers");

    public async Task<Supplier?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(s => s.SuppId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<IReadOnlyList<Supplier>> GetAllActiveAsync()
    {
        var docs = await Col.Find(s => s.IsActive).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(s => s != null).ToList()!;
    }

    public async Task<IReadOnlyList<Supplier>> SearchAsync(string query, int limit = 50)
    {
        var q = query.ToLower();
        var docs = await Col.Find(s => s.IsActive && (s.Name.ToLower().Contains(q) || (s.Phone != null && s.Phone.Contains(q))))
            .Limit(limit).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(s => s != null).ToList()!;
    }

    public async Task<int> InsertAsync(Supplier s)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var suppId = count + 1;
        var doc = new MongoSupplierDoc
        {
            SuppId = suppId,
            Name = s.Name,
            ContactPerson = s.ContactPerson,
            Phone = s.Phone,
            Address = s.Address,
            OpeningBalance = s.OpeningBalance,
            CurrentBalance = s.CurrentBalance,
            IsActive = s.IsActive
        };
        await Col.InsertOneAsync(doc).ConfigureAwait(false);
        s.Id = suppId;
        return suppId;
    }

    public async Task UpdateAsync(Supplier s)
    {
        var update = Builders<MongoSupplierDoc>.Update
            .Set(x => x.Name, s.Name)
            .Set(x => x.ContactPerson, s.ContactPerson)
            .Set(x => x.Phone, s.Phone)
            .Set(x => x.Address, s.Address)
            .Set(x => x.OpeningBalance, s.OpeningBalance)
            .Set(x => x.CurrentBalance, s.CurrentBalance)
            .Set(x => x.IsActive, s.IsActive);
        await Col.UpdateOneAsync(x => x.SuppId == s.Id, update).ConfigureAwait(false);
    }

    private static Supplier? Map(MongoSupplierDoc? doc)
    {
        if (doc == null) return null;
        return new Supplier
        {
            Id = doc.SuppId,
            Name = doc.Name,
            ContactPerson = doc.ContactPerson,
            Phone = doc.Phone,
            Address = doc.Address,
            OpeningBalance = doc.OpeningBalance,
            CurrentBalance = doc.CurrentBalance,
            IsActive = doc.IsActive
        };
    }
}

public class MongoInvoiceRepository : IInvoiceRepository
{
    private readonly MongoDbContext _db;
    public MongoInvoiceRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoInvoiceDoc> Col => _db.Database.GetCollection<MongoInvoiceDoc>("Invoices");
    private IMongoCollection<MongoBatchDoc> BatchCol => _db.Database.GetCollection<MongoBatchDoc>("Batches");
    private IMongoCollection<MongoCustomerDoc> CustCol => _db.Database.GetCollection<MongoCustomerDoc>("Customers");

    public async Task<CheckoutResult> CommitInvoiceAsync(CheckoutRequest req)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var invId = count + 1;
        var invoiceNo = $"INV-{DateTime.Now:yyyyMMdd}-{invId:D4}";

        decimal subtotal = req.Lines.Sum(l => l.UnitPrice * l.Quantity * (1 - l.DiscountPct / 100m));
        decimal taxAmount = req.Lines.Sum(l => (l.UnitPrice * l.Quantity * (1 - l.DiscountPct / 100m)) * (l.TaxRatePct / 100m));
        var grandTotal = subtotal + taxAmount;
        var invoiceDoc = new MongoInvoiceDoc
        {
            InvId = invId,
            InvoiceNo = invoiceNo,
            InvoiceDate = DateTime.UtcNow,
            CustomerId = req.CustomerId,
            PaymentMethod = req.PaymentMethod.ToString(),
            Subtotal = subtotal,
            TaxAmount = taxAmount,
            DiscountAmount = req.Lines.Sum(l => l.UnitPrice * l.Quantity * (l.DiscountPct / 100m)),
            GrandTotal = grandTotal,
            PaidAmount = req.PaidAmount,
            Status = "Completed"
        };

        foreach (var line in req.Lines)
        {
            var qtyToDeduct = line.Quantity;
            if (line.BatchId.HasValue)
            {
                var batchUpdate = Builders<MongoBatchDoc>.Update.Inc(x => x.QuantityOnHand, -qtyToDeduct);
                await BatchCol.UpdateOneAsync(b => b.BatchId == line.BatchId.Value, batchUpdate).ConfigureAwait(false);
            }

            invoiceDoc.Items.Add(new MongoInvoiceItemDoc
            {
                MedicineId = line.MedicineId,
                BatchId = line.BatchId ?? 0,
                MedicineName = line.MedicineName ?? "Unknown Item",
                BatchNo = line.BatchNo ?? "",
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                PurchasePrice = 0,
                TaxRatePct = line.TaxRatePct,
                DiscountAmount = line.UnitPrice * line.Quantity * (line.DiscountPct / 100m),
                LineTotal = (line.UnitPrice * line.Quantity * (1 - line.DiscountPct / 100m)) * (1 + line.TaxRatePct / 100m)
            });
        }

        await Col.InsertOneAsync(invoiceDoc).ConfigureAwait(false);

        if (req.CustomerId.HasValue)
        {
            var remainingDue = grandTotal - req.PaidAmount;
            if (remainingDue > 0)
            {
                var customer = await CustCol.Find(c => c.CustId == req.CustomerId.Value).FirstOrDefaultAsync().ConfigureAwait(false);
                if (customer != null)
                {
                    var custUpdate = Builders<MongoCustomerDoc>.Update.Set(c => c.CurrentBalance, customer.CurrentBalance + remainingDue);
                    await CustCol.UpdateOneAsync(c => c.Id == customer.Id, custUpdate).ConfigureAwait(false);
                }
            }
        }

        return new CheckoutResult
        {
            InvoiceId = invId,
            InvoiceNo = invoiceNo,
            InvoiceDate = invoiceDoc.InvoiceDate,
            GrandTotal = grandTotal,
            ItemsCount = req.Lines.Count
        };
    }

    public async Task<Invoice?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(i => i.InvId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<IReadOnlyList<InvoiceItem>> GetItemsForInvoiceAsync(int invoiceId)
    {
        var doc = await Col.Find(i => i.InvId == invoiceId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return new List<InvoiceItem>();
        return doc.Items.Select(item => new InvoiceItem
        {
            InvoiceId = invoiceId,
            MedicineId = item.MedicineId,
            BatchId = item.BatchId,
            MedicineName = item.MedicineName,
            BatchNo = item.BatchNo,
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            TaxRatePct = item.TaxRatePct,
            DiscountAmount = item.DiscountAmount,
            LineTotal = item.LineTotal
        }).ToList();
    }

    public Task<IReadOnlyList<InvoiceItem>> GetRemainingItemsForInvoiceAsync(int invoiceId) => GetItemsForInvoiceAsync(invoiceId);

    public async Task<IReadOnlyList<Invoice>> GetInvoicesForDateAsync(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        var docs = await Col.Find(i => i.InvoiceDate >= start && i.InvoiceDate < end).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(i => i != null).ToList()!;
    }

    public async Task<IReadOnlyList<Invoice>> GetInvoicesAfterDateAsync(DateTime date)
    {
        var docs = await Col.Find(i => i.InvoiceDate >= date).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(i => i != null).ToList()!;
    }

    public async Task<Invoice?> GetByInvoiceNoAsync(string invoiceNo)
    {
        var doc = await Col.Find(i => i.InvoiceNo == invoiceNo).FirstOrDefaultAsync().ConfigureAwait(false);
        return Map(doc);
    }

    public async Task<IReadOnlyList<Invoice>> GetAllInvoicesAsync()
    {
        var docs = await Col.Find(_ => true).Sort(Builders<MongoInvoiceDoc>.Sort.Descending(i => i.InvoiceDate)).ToListAsync().ConfigureAwait(false);
        return docs.Select(Map).Where(i => i != null).ToList()!;
    }

    public async Task<IReadOnlyList<DailySalesSummary>> GetDailySummaryAsync(DateTime from, DateTime to)
    {
        var docs = await Col.Find(i => i.InvoiceDate >= from && i.InvoiceDate <= to).ToListAsync().ConfigureAwait(false);
        var grouped = docs.GroupBy(i => i.InvoiceDate.Date).Select(g => new DailySalesSummary
        {
            Date = g.Key,
            InvoiceCount = g.Count(),
            Subtotal = g.Sum(x => x.Subtotal),
            TaxTotal = g.Sum(x => x.TaxAmount),
            DiscountTotal = g.Sum(x => x.DiscountAmount),
            GrandTotal = g.Sum(x => x.GrandTotal),
            CashTotal = g.Where(x => x.PaymentMethod == "Cash").Sum(x => x.GrandTotal),
            CreditTotal = g.Where(x => x.PaymentMethod == "Credit").Sum(x => x.GrandTotal)
        }).OrderByDescending(s => s.Date).ToList();
        return grouped;
    }

    public async Task<IReadOnlyList<ItemSalesRow>> GetItemSalesAsync(DateTime from, DateTime to, int limit = 200)
    {
        var docs = await Col.Find(i => i.InvoiceDate >= from && i.InvoiceDate <= to).ToListAsync().ConfigureAwait(false);
        var items = docs.SelectMany(d => d.Items).GroupBy(item => item.MedicineName).Select(g => new ItemSalesRow
        {
            MedicineName = g.Key,
            QuantitySold = g.Sum(x => x.Quantity),
            GrossTotal = g.Sum(x => x.LineTotal)
        }).OrderByDescending(r => r.GrossTotal).Take(limit).ToList();
        return items;
    }

    public async Task<string> GetNextInvoiceNoAsync()
    {
        var count = await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        return $"INV-{DateTime.Now:yyyyMMdd}-{(count + 1):D4}";
    }

    public async Task<int> GetCountByDateAsync(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return (int)await Col.CountDocumentsAsync(i => i.InvoiceDate >= start && i.InvoiceDate < end).ConfigureAwait(false);
    }

    private static Invoice? Map(MongoInvoiceDoc? doc)
    {
        if (doc == null) return null;
        Enum.TryParse<PaymentMethod>(doc.PaymentMethod, out var pm);
        return new Invoice
        {
            Id = doc.InvId,
            InvoiceNo = doc.InvoiceNo,
            InvoiceDate = doc.InvoiceDate,
            CustomerId = doc.CustomerId,
            PaymentMethod = pm,
            Subtotal = doc.Subtotal,
            TaxAmount = doc.TaxAmount,
            DiscountAmount = doc.DiscountAmount,
            GrandTotal = doc.GrandTotal,
            PaidAmount = doc.PaidAmount
        };
    }
}

public class MongoHeldBillRepository : IHeldBillRepository
{
    private readonly MongoDbContext _db;
    public MongoHeldBillRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoHeldBillDoc> Col => _db.Database.GetCollection<MongoHeldBillDoc>("HeldBills");

    public Task<int> InsertAsync(SqliteConnection conn, SqliteTransaction tx, HeldBill h) => InsertAsync(h);

    public async Task<int> InsertAsync(HeldBill h)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var billId = count + 1;
        var doc = new MongoHeldBillDoc
        {
            BillId = billId,
            Label = h.Label ?? "",
            HeldAt = DateTime.UtcNow,
            CartJson = h.CartJson ?? "[]"
        };
        await Col.InsertOneAsync(doc).ConfigureAwait(false);
        h.Id = billId;
        return billId;
    }

    public async Task<HeldBill?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(b => b.BillId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return null;
        return new HeldBill
        {
            Id = doc.BillId,
            Label = doc.Label,
            HeldAt = doc.HeldAt,
            CartJson = doc.CartJson
        };
    }

    public async Task<IReadOnlyList<HeldBillSummary>> GetSummariesAsync(int limit = 50)
    {
        var docs = await Col.Find(_ => true).Sort(Builders<MongoHeldBillDoc>.Sort.Descending(b => b.HeldAt)).Limit(limit).ToListAsync().ConfigureAwait(false);
        return docs.Select(d => new HeldBillSummary
        {
            Id = d.BillId,
            Label = d.Label,
            HeldAt = d.HeldAt
        }).ToList();
    }

    public async Task DeleteAsync(int id)
    {
        await Col.DeleteOneAsync(b => b.BillId == id).ConfigureAwait(false);
    }
}

public class MongoReturnRepository : IReturnRepository
{
    private readonly MongoDbContext _db;
    public MongoReturnRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoReturnDoc> Col => _db.Database.GetCollection<MongoReturnDoc>("Returns");

    public async Task<int> CommitReturnAsync(int originalInvoiceId, int? customerId, IReadOnlyList<ReturnLineRequest> lines, string? notes)
    {
        var count = (int)await Col.CountDocumentsAsync(_ => true).ConfigureAwait(false);
        var retId = count + 1;
        var returnNo = $"RET-{DateTime.Now:yyyyMMdd}-{retId:D4}";

        // Fetch original invoice to find exact taxes
        var invCol = _db.Database.GetCollection<MongoInvoiceDoc>("Invoices");
        var originalInvoice = await invCol.Find(i => i.InvId == originalInvoiceId).FirstOrDefaultAsync().ConfigureAwait(false);

        decimal totalRefundBase = 0;
        decimal totalTaxRefund = 0;
        var doc = new MongoReturnDoc
        {
            RetId = retId,
            ReturnNo = returnNo,
            OriginalInvoiceId = originalInvoiceId,
            CustomerId = customerId,
            ReturnDate = DateTime.UtcNow,
            Notes = notes
        };

        foreach (var l in lines)
        {
            // Find the original item to check its tax rate and discount
            var originalItem = originalInvoice?.Items.FirstOrDefault(i => i.MedicineId == l.MedicineId && i.BatchId == (l.BatchId ?? 0));
            
            // If discount was applied, the refunded unit price base should probably reflect that, 
            // but since ReturnLineRequest already has a UnitPrice, we will trust the provided UnitPrice 
            // and just apply the original TaxRatePct to it.
            decimal lineTaxRate = originalItem?.TaxRatePct ?? 0;
            decimal lineRefundBase = l.UnitPrice * l.Quantity;
            decimal lineTaxRefund = lineRefundBase * (lineTaxRate / 100m);
            
            totalRefundBase += lineRefundBase;
            totalTaxRefund += lineTaxRefund;

            doc.Items.Add(new MongoReturnItemDoc
            {
                MedicineId = l.MedicineId,
                BatchId = l.BatchId,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                LineRefund = lineRefundBase,
                LineTaxRefund = lineTaxRefund
            });
            
            // Add stock back to the batch
            var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
            var batchUpdate = Builders<MongoBatchDoc>.Update.Inc(b => b.QuantityOnHand, l.Quantity);
            await batchesCol.UpdateOneAsync(b => b.BatchId == l.BatchId, batchUpdate).ConfigureAwait(false);
        }

        doc.RefundAmount = totalRefundBase;
        doc.TaxRefunded = totalTaxRefund;

        await Col.InsertOneAsync(doc).ConfigureAwait(false);

        // Credit the customer's balance by the FULL refund amount (base + tax)
        decimal grandTotalRefund = totalRefundBase + totalTaxRefund;
        if (customerId.HasValue && grandTotalRefund > 0)
        {
            var custCol = _db.Database.GetCollection<MongoCustomerDoc>("Customers");
            var customer = await custCol.Find(c => c.CustId == customerId.Value).FirstOrDefaultAsync().ConfigureAwait(false);
            if (customer != null)
            {
                var custUpdate = Builders<MongoCustomerDoc>.Update.Set(c => c.CurrentBalance, customer.CurrentBalance - grandTotalRefund);
                await custCol.UpdateOneAsync(c => c.Id == customer.Id, custUpdate).ConfigureAwait(false);
            }
        }

        return retId;
    }

    public async Task<Return?> GetByIdAsync(int id)
    {
        var doc = await Col.Find(r => r.RetId == id).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return null;
        return new Return
        {
            Id = doc.RetId,
            ReturnNo = doc.ReturnNo,
            OriginalInvoiceId = doc.OriginalInvoiceId,
            CustomerId = doc.CustomerId,
            ReturnDate = doc.ReturnDate,
            RefundAmount = doc.RefundAmount,
            Notes = doc.Notes
        };
    }

    public async Task<IReadOnlyList<ReturnItem>> GetItemsForReturnAsync(int returnId)
    {
        var doc = await Col.Find(r => r.RetId == returnId).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return new List<ReturnItem>();
        return doc.Items.Select(item => new ReturnItem
        {
            ReturnId = returnId,
            MedicineId = item.MedicineId,
            BatchId = item.BatchId,
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            LineRefund = item.LineRefund
        }).ToList();
    }

    public async Task<IReadOnlyList<Return>> GetRecentAsync(int limit = 100)
    {
        var docs = await Col.Find(_ => true).Sort(Builders<MongoReturnDoc>.Sort.Descending(r => r.ReturnDate)).Limit(limit).ToListAsync().ConfigureAwait(false);
        return docs.Select(d => new Return
        {
            Id = d.RetId,
            ReturnNo = d.ReturnNo,
            OriginalInvoiceId = d.OriginalInvoiceId,
            CustomerId = d.CustomerId,
            ReturnDate = d.ReturnDate,
            RefundAmount = d.RefundAmount,
            Notes = d.Notes
        }).ToList();
    }

    public async Task<bool> IsInvoiceFullyReturnedAsync(int invoiceId)
    {
        var ret = await Col.Find(r => r.OriginalInvoiceId == invoiceId).FirstOrDefaultAsync().ConfigureAwait(false);
        return ret != null;
    }

    public async Task<IReadOnlyList<ReturnSummaryItem>> GetTodayReturnsAsync()
    {
        var start = DateTime.UtcNow.Date;
        var docs = await Col.Find(r => r.ReturnDate >= start).ToListAsync().ConfigureAwait(false);
        return docs.Select(d => new ReturnSummaryItem
        {
            ReturnNo = d.ReturnNo,
            InvoiceNo = $"INV-{d.OriginalInvoiceId}",
            ReturnDate = d.ReturnDate,
            RefundAmount = d.RefundAmount,
            Notes = d.Notes
        }).ToList();
    }

    public async Task<IReadOnlyList<ReturnItemDetail>> GetReturnItemsByNoAsync(string returnNo)
    {
        var doc = await Col.Find(r => r.ReturnNo == returnNo).FirstOrDefaultAsync().ConfigureAwait(false);
        if (doc == null) return new List<ReturnItemDetail>();

        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var details = new List<ReturnItemDetail>();
        foreach (var item in doc.Items)
        {
            var med = await medsCol.Find(m => m.MedId == item.MedicineId).FirstOrDefaultAsync().ConfigureAwait(false);
            details.Add(new ReturnItemDetail
            {
                MedicineName = med?.Name ?? "Medicine",
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                LineRefund = item.LineRefund
            });
        }
        return details;
    }
}

public class MongoStockMovementRepository : IStockMovementRepository
{
    private readonly MongoDbContext _db;
    public MongoStockMovementRepository(MongoDbContext db) => _db = db;

    public Task<IReadOnlyList<StockMovement>> GetForMedicineAsync(int medicineId, int limit = 200)
    {
        return Task.FromResult<IReadOnlyList<StockMovement>>(new List<StockMovement>());
    }

    public async Task<IReadOnlyList<NearExpiryRow>> GetNearExpiryAsync(int withinDays = 90)
    {
        var threshold = DateTime.UtcNow.AddDays(withinDays);
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");

        var batches = await batchesCol.Find(b => b.IsActive && b.QuantityOnHand > 0 && b.ExpiryDate <= threshold)
            .Sort(Builders<MongoBatchDoc>.Sort.Ascending(b => b.ExpiryDate)).ToListAsync().ConfigureAwait(false);

        var list = new List<NearExpiryRow>();
        foreach (var b in batches)
        {
            var med = await medsCol.Find(m => m.MedId == b.MedicineId).FirstOrDefaultAsync().ConfigureAwait(false);
            list.Add(new NearExpiryRow
            {
                BatchId = b.BatchId,
                MedicineId = b.MedicineId,
                MedicineName = med?.Name ?? "Medicine",
                BatchNo = b.BatchNo,
                ExpiryDate = b.ExpiryDate,
                QuantityOnHand = b.QuantityOnHand
            });
        }
        return list;
    }

    public async Task<IReadOnlyList<LowStockRow>> GetLowStockAsync()
    {
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");

        var meds = await medsCol.Find(m => m.IsActive).ToListAsync().ConfigureAwait(false);
        var list = new List<LowStockRow>();

        foreach (var m in meds)
        {
            var batches = await batchesCol.Find(b => b.MedicineId == m.MedId && b.IsActive && b.QuantityOnHand > 0).ToListAsync().ConfigureAwait(false);
            var currentStock = batches.Sum(b => b.QuantityOnHand);
            if (currentStock <= m.ReorderLevel)
            {
                list.Add(new LowStockRow
                {
                    MedicineId = m.MedId,
                    MedicineName = m.Name,
                    ReorderLevel = m.ReorderLevel,
                    TotalOnHand = currentStock,
                    ExpiredOnHand = 0
                });
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<NearExpiryRow>> GetAllBatchesAsync(string query)
    {
        var batchesCol = _db.Database.GetCollection<MongoBatchDoc>("Batches");
        var medsCol = _db.Database.GetCollection<MongoMedicineDoc>("Medicines");

        var batches = await batchesCol.Find(b => b.IsActive)
            .Sort(Builders<MongoBatchDoc>.Sort.Ascending(b => b.ExpiryDate)).ToListAsync().ConfigureAwait(false);

        var list = new List<NearExpiryRow>();
        foreach (var b in batches)
        {
            var med = await medsCol.Find(m => m.MedId == b.MedicineId).FirstOrDefaultAsync().ConfigureAwait(false);
            list.Add(new NearExpiryRow
            {
                BatchId = b.BatchId,
                MedicineId = b.MedicineId,
                MedicineName = med?.Name ?? "Medicine",
                BatchNo = b.BatchNo,
                ExpiryDate = b.ExpiryDate,
                QuantityOnHand = b.QuantityOnHand
            });
        }
        return list;
    }
}

public class MongoBackupLogRepository : IBackupLogRepository
{
    public Task<int> InsertAsync(BackupLogEntry e) => Task.FromResult(1);
    public Task UpdateRemoteInfoAsync(int id, string remoteFileId, string? remoteUrl) => Task.CompletedTask;
    public Task<IReadOnlyList<BackupLogEntry>> GetRecentAsync(int limit = 50) => Task.FromResult<IReadOnlyList<BackupLogEntry>>(new List<BackupLogEntry>());
}

public class MongoSettingsRepository : ISettingsRepository
{
    private readonly MongoDbContext _db;
    public MongoSettingsRepository(MongoDbContext db) => _db = db;
    private IMongoCollection<MongoSettingDoc> Col => _db.Database.GetCollection<MongoSettingDoc>("Settings");

    public async Task<string?> GetValueAsync(string key)
    {
        var doc = await Col.Find(s => s.Key == key).FirstOrDefaultAsync().ConfigureAwait(false);
        return doc?.Value;
    }

    public Task<string?> GetValueAsync(SqliteConnection conn, SqliteTransaction? tx, string key) => GetValueAsync(key);

    public async Task SetValueAsync(string key, string value)
    {
        var update = Builders<MongoSettingDoc>.Update.Set(s => s.Value, value);
        var opts = new UpdateOptions { IsUpsert = true };
        await Col.UpdateOneAsync(s => s.Key == key, update, opts).ConfigureAwait(false);
    }

    public async Task IncrementSequenceAsync(SqliteConnection conn, SqliteTransaction? tx, string key)
    {
        var current = await GetValueAsync(key).ConfigureAwait(false);
        var val = int.TryParse(current, out var n) ? n + 1 : 1;
        await SetValueAsync(key, val.ToString()).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SettingEntry>> GetAllAsync()
    {
        var docs = await Col.Find(_ => true).ToListAsync().ConfigureAwait(false);
        return docs.Select(d => new SettingEntry { Key = d.Key, Value = d.Value }).ToList();
    }
}
#endregion
