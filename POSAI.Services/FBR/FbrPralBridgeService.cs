using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Services;

namespace POSAI.Services.FBR;

public class FbrPralBridgeService : IFbrPralBridgeService
{
    private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
    private readonly IPharmacyDataService _dataService;

    public FbrPralBridgeService(IPharmacyDataService dataService)
    {
        _dataService = dataService;
    }

    public async Task<FbrSystemSettingsDto> GetSettingsAsync()
    {
        return await _dataService.GetFbrSettingsAsync().ConfigureAwait(false);
    }

    public async Task SaveSettingsAsync(FbrSystemSettingsDto settings)
    {
        await _dataService.SaveFbrSettingsAsync(settings).ConfigureAwait(false);
    }

    public async Task<FbrPostResult> PostInvoiceToFbrAsync(Invoice invoice, IEnumerable<InvoiceItem> items)
    {
        var settings = await GetSettingsAsync().ConfigureAwait(false);
        if (!settings.IsFbrEnabled)
        {
            return new FbrPostResult
            {
                Success = false,
                ErrorMessage = "FBR Integration is disabled in settings."
            };
        }

        int posId = int.TryParse(settings.FbrPosId, out var parsedPosId) ? parsedPosId : 100293;
        string pctCode = string.IsNullOrWhiteSpace(settings.DefaultPctCode) ? "3004.9000" : settings.DefaultPctCode;

        var payload = new FbrInvoicePayload
        {
            POSID = posId,
            USIN = invoice.InvoiceNo,
            DateTime = invoice.InvoiceDate.ToString("yyyy-MM-dd HH:mm:ss"),
            TotalQuantity = items.Sum(i => (double)i.Quantity),
            TotalBillAmount = (double)invoice.GrandTotal,
            TotalSaleValue = (double)invoice.Subtotal,
            TotalTaxCharged = (double)invoice.TaxAmount,
            Discount = (double)invoice.DiscountAmount,
            FurtherTax = 0.0,
            PaymentMode = invoice.PaymentMethod == POSAI.Core.Enums.PaymentMethod.Card ? 2 : 1,
            InvoiceType = 1,
            Items = items.Select(i => new FbrInvoiceItemPayload
            {
                ItemCode = i.MedicineId.ToString(),
                ItemName = i.MedicineName,
                Quantity = i.Quantity,
                PCTCode = pctCode,
                TaxRate = (double)i.TaxRatePct,
                SaleValue = (double)i.LineSubtotal,
                TotalAmount = (double)i.LineTotal,
                TaxCharged = (double)i.TaxAmount,
                Discount = (double)i.DiscountAmount,
                InvoiceType = 1
            }).ToList()
        };

        string jsonPayload = JsonSerializer.Serialize(payload);

        string endpoint = settings.IsSandboxMode
            ? "https://esp.fbr.gov.pk:8244/FBR/v1/api/Live/PostData"
            : "http://localhost:8524/api/IMSFiscal/PostData";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            if (!string.IsNullOrWhiteSpace(settings.BearerToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.BearerToken.Trim());
            }

            var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
            string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                string fbrInvoiceNo = ExtractFbrInvoiceNo(responseText, invoice.InvoiceNo);
                string qrData = $"FBR-POS:{posId}|USIN:{invoice.InvoiceNo}|FBRINV:{fbrInvoiceNo}";

                await _dataService.UpdateInvoiceFbrDataAsync(invoice.Id, fbrInvoiceNo, qrData).ConfigureAwait(false);

                return new FbrPostResult
                {
                    Success = true,
                    FbrInvoiceNumber = fbrInvoiceNo,
                    QrCodeData = qrData,
                    ResponseCode = ((int)response.StatusCode).ToString()
                };
            }
            else
            {
                // API returned non-success error -> Enqueue offline
                await _dataService.EnqueueFbrOfflineAsync(invoice.InvoiceNo, jsonPayload).ConfigureAwait(false);

                return new FbrPostResult
                {
                    Success = false,
                    ErrorMessage = $"FBR API Error ({(int)response.StatusCode}): {responseText}",
                    IsQueuedOffline = true
                };
            }
        }
        catch (Exception ex)
        {
            // Network unreachable / timeout -> Enqueue offline
            await _dataService.EnqueueFbrOfflineAsync(invoice.InvoiceNo, jsonPayload).ConfigureAwait(false);

            return new FbrPostResult
            {
                Success = false,
                ErrorMessage = $"Network Error: {ex.Message}. Invoice queued for offline sync.",
                IsQueuedOffline = true
            };
        }
    }

    public async Task<FbrPostResult> PostReturnToFbrAsync(Return returnDoc, IEnumerable<ReturnItem> items, Invoice originalInvoice)
    {
        var settings = await GetSettingsAsync().ConfigureAwait(false);
        if (!settings.IsFbrEnabled)
        {
            return new FbrPostResult
            {
                Success = false,
                ErrorMessage = "FBR Integration is disabled in settings."
            };
        }

        int posId = int.TryParse(settings.FbrPosId, out var parsedPosId) ? parsedPosId : 100293;
        string pctCode = string.IsNullOrWhiteSpace(settings.DefaultPctCode) ? "3004.9000" : settings.DefaultPctCode;

        var payload = new FbrInvoicePayload
        {
            POSID = posId,
            USIN = $"RET-{returnDoc.Id}",
            DateTime = returnDoc.ReturnDate.ToString("yyyy-MM-dd HH:mm:ss"),
            TotalQuantity = items.Sum(i => (double)i.Quantity),
            TotalBillAmount = (double)returnDoc.RefundAmount,
            TotalSaleValue = (double)(returnDoc.RefundAmount - returnDoc.TaxRefunded),
            TotalTaxCharged = (double)returnDoc.TaxRefunded,
            Discount = 0.0,
            FurtherTax = 0.0,
            PaymentMode = 1, // Defaulting to Cash for Returns for now
            InvoiceType = 2, // 2 = Return / Credit Note
            Items = items.Select(i => new FbrInvoiceItemPayload
            {
                ItemCode = i.MedicineId.ToString(),
                ItemName = i.MedicineName ?? $"Item {i.MedicineId}",
                Quantity = i.Quantity,
                PCTCode = pctCode,
                TaxRate = i.LineRefund > 0 ? (double)(i.LineTaxRefund / (i.LineRefund - i.LineTaxRefund)) * 100.0 : 0.0,
                SaleValue = (double)(i.LineRefund - i.LineTaxRefund),
                TotalAmount = (double)i.LineRefund,
                TaxCharged = (double)i.LineTaxRefund,
                Discount = 0.0,
                InvoiceType = 2 // 2 = Return / Credit Note
            }).ToList()
        };

        string jsonPayload = JsonSerializer.Serialize(payload);

        string endpoint = settings.IsSandboxMode
            ? "https://esp.fbr.gov.pk:8244/FBR/v1/api/Live/PostData"
            : "http://localhost:8524/api/IMSFiscal/PostData";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            if (!string.IsNullOrWhiteSpace(settings.BearerToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.BearerToken.Trim());
            }

            var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
            string responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                string fbrInvoiceNo = ExtractFbrInvoiceNo(responseText, $"RET-{returnDoc.Id}");
                string qrData = $"FBR-POS:{posId}|USIN:RET-{returnDoc.Id}|FBRINV:{fbrInvoiceNo}";

                return new FbrPostResult
                {
                    Success = true,
                    FbrInvoiceNumber = fbrInvoiceNo,
                    QrCodeData = qrData,
                    ResponseCode = ((int)response.StatusCode).ToString()
                };
            }
            else
            {
                await _dataService.EnqueueFbrOfflineAsync($"RET-{returnDoc.Id}", jsonPayload).ConfigureAwait(false);

                return new FbrPostResult
                {
                    Success = false,
                    ErrorMessage = $"FBR API Error ({(int)response.StatusCode}): {responseText}",
                    IsQueuedOffline = true
                };
            }
        }
        catch (Exception ex)
        {
            await _dataService.EnqueueFbrOfflineAsync($"RET-{returnDoc.Id}", jsonPayload).ConfigureAwait(false);

            return new FbrPostResult
            {
                Success = false,
                ErrorMessage = $"Network Error: {ex.Message}. Return queued for offline sync.",
                IsQueuedOffline = true
            };
        }
    }

    public async Task SyncOfflineQueueAsync()
    {
        var settings = await GetSettingsAsync().ConfigureAwait(false);
        if (!settings.IsFbrEnabled) return;

        var queue = await _dataService.GetPendingFbrQueueAsync().ConfigureAwait(false);
        if (queue == null || queue.Count == 0) return;

        string endpoint = settings.IsSandboxMode
            ? "https://esp.fbr.gov.pk:8244/FBR/v1/api/Live/PostData"
            : "http://localhost:8524/api/IMSFiscal/PostData";

        foreach (var item in queue)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Content = new StringContent(item.JsonPayload, Encoding.UTF8, "application/json");

                if (!string.IsNullOrWhiteSpace(settings.BearerToken))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.BearerToken.Trim());
                }

                var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    await _dataService.MarkFbrQueueSyncedAsync(item.QueueID).ConfigureAwait(false);
                }
            }
            catch
            {
                // Still offline, stop loop
                break;
            }
        }
    }

    private static string ExtractFbrInvoiceNo(string responseText, string defaultUsin)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseText);
            if (doc.RootElement.TryGetProperty("FBRInvoiceNumber", out var prop))
            {
                return prop.GetString() ?? $"FBR-{defaultUsin}";
            }
            if (doc.RootElement.TryGetProperty("InvoiceNumber", out var prop2))
            {
                return prop2.GetString() ?? $"FBR-{defaultUsin}";
            }
        }
        catch { }

        return $"FBR-{defaultUsin}";
    }
}
