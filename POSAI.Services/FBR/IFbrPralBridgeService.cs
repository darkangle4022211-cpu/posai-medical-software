using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Services.FBR;

public interface IFbrPralBridgeService
{
    Task<FbrPostResult> PostInvoiceToFbrAsync(Invoice invoice, IEnumerable<InvoiceItem> items);
    Task<FbrPostResult> PostReturnToFbrAsync(Return returnDoc, IEnumerable<ReturnItem> items, Invoice originalInvoice);
    Task<FbrSystemSettingsDto> GetSettingsAsync();
    Task SaveSettingsAsync(FbrSystemSettingsDto settings);
    Task SyncOfflineQueueAsync();
}
