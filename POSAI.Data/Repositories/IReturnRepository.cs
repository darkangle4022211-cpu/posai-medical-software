using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface IReturnRepository
{
    Task<int> CommitReturnAsync(int originalInvoiceId, int? customerId,
                                System.Collections.Generic.IReadOnlyList<ReturnLineRequest> lines,
                                string? notes);

    Task<Return?>                          GetByIdAsync(int id);
    Task<IReadOnlyList<ReturnItem>>        GetItemsForReturnAsync(int returnId);
    Task<IReadOnlyList<Return>>            GetRecentAsync(int limit = 100);
    Task<bool>                             IsInvoiceFullyReturnedAsync(int invoiceId);
    Task<IReadOnlyList<ReturnSummaryItem>> GetTodayReturnsAsync();
    Task<IReadOnlyList<ReturnItemDetail>>  GetReturnItemsByNoAsync(string returnNo);
}

public class ReturnItemDetail
{
    public string  MedicineName { get; set; } = string.Empty;
    public string? BatchNo      { get; set; }
    public int     Quantity     { get; set; }
    public decimal UnitPrice    { get; set; }
    public decimal LineRefund   { get; set; }
}

public class ReturnLineRequest
{
    public int     OriginalInvoiceItemId { get; set; }
    public int     MedicineId            { get; set; }
    public int?    BatchId               { get; set; }
    public int     Quantity              { get; set; }
    public decimal UnitPrice             { get; set; }
}

public class ReturnSummaryItem
{
    public string   ReturnNo     { get; set; } = string.Empty;
    public string   InvoiceNo    { get; set; } = string.Empty;
    public string?  CustomerName { get; set; }
    public System.DateTime ReturnDate   { get; set; }
    public decimal  RefundAmount { get; set; }
    public string?  Notes        { get; set; }
}
