using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface IInvoiceRepository
{
    /// <summary>
    /// ACID commit: allocate batches FEFO, decrement stock, persist invoice + items,
    /// log stock movements, update customer balance. Rolls back on any failure.
    /// </summary>
    Task<CheckoutResult> CommitInvoiceAsync(CheckoutRequest req);

    Task<Invoice?>                                  GetByIdAsync(int id);
    Task<IReadOnlyList<InvoiceItem>>                GetItemsForInvoiceAsync(int invoiceId);
    Task<IReadOnlyList<InvoiceItem>>                GetRemainingItemsForInvoiceAsync(int invoiceId);
    Task<IReadOnlyList<Invoice>>                    GetInvoicesForDateAsync(System.DateTime date);
    Task<IReadOnlyList<Invoice>>                    GetInvoicesAfterDateAsync(System.DateTime date);
    Task<Invoice?>                                  GetByInvoiceNoAsync(string invoiceNo);
    Task<IReadOnlyList<Invoice>>                    GetAllInvoicesAsync();
    Task<IReadOnlyList<DailySalesSummary>>          GetDailySummaryAsync(System.DateTime from, System.DateTime to);
    Task<IReadOnlyList<ItemSalesRow>>               GetItemSalesAsync(System.DateTime from, System.DateTime to, int limit = 200);
    Task<string>                                    GetNextInvoiceNoAsync();
    Task<int>                                       GetCountByDateAsync(System.DateTime date);
}
