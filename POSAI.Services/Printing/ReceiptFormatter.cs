using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Services.Settings;

namespace POSAI.Services.Printing;

/// <summary>
/// Turns a persisted <see cref="Invoice"/> + its <see cref="InvoiceItem"/>s
/// into a <see cref="Receipt"/> DTO ready for ESC/POS emission.
/// </summary>
public interface IReceiptFormatter
{
    Task<Receipt> BuildAsync(int invoiceId);
}

public sealed class ReceiptFormatter : IReceiptFormatter
{
    private readonly IInvoiceRepository _invoices;
    private readonly ISettingsService  _settings;
    private readonly POSAI.Data.Services.IPharmacyDataService _dataService;

    public ReceiptFormatter(IInvoiceRepository invoices, ISettingsService settings, POSAI.Data.Services.IPharmacyDataService dataService)
    {
        _invoices = invoices;
        _settings = settings;
        _dataService = dataService;
    }

    public async Task<Receipt> BuildAsync(int invoiceId)
    {
        var inv = await _invoices.GetByIdAsync(invoiceId).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Invoice not found: " + invoiceId);
        var items = await _invoices.GetItemsForInvoiceAsync(invoiceId).ConfigureAwait(false);

        var fbrSettings = await _dataService.GetFbrSettingsAsync().ConfigureAwait(false);

        var fbrInvNo = inv.FbrInvoiceNumber;
        var qrData = inv.FbrQrCodeData;
        byte[]? qrImageBytes = null;

        if (!string.IsNullOrWhiteSpace(qrData))
        {
            qrImageBytes = FBR.FbrQrCodeGenerator.GenerateQrCodeBytes(qrData, 140);
        }

        var r = new Receipt
        {
            StoreName     = await _settings.GetStoreNameAsync().ConfigureAwait(false),
            StoreAddress  = await _settings.GetStoreAddressAsync().ConfigureAwait(false),
            StorePhone    = await _settings.GetStorePhoneAsync().ConfigureAwait(false),
            TaxId         = await _settings.GetTaxIdAsync().ConfigureAwait(false),
            InvoiceNo     = inv.InvoiceNo,
            InvoiceDate   = inv.InvoiceDate,
            CustomerName  = inv.CustomerName,
            CustomerPhone = inv.CustomerPhone,
            Subtotal      = inv.Subtotal,
            DiscountTotal = inv.DiscountAmount,
            TaxTotal      = inv.TaxAmount,
            GrandTotal    = inv.GrandTotal,
            PaidAmount    = inv.PaidAmount,
            BalanceDue    = Math.Max(0m, inv.GrandTotal - inv.PaidAmount),
            PaymentMethod = inv.PaymentMethod.ToString(),
            FbrPosId      = fbrSettings?.FbrPosId,
            FbrInvoiceNo  = fbrInvNo,
            FbrQrCodeData = qrData,
            FbrQrCodeImage = qrImageBytes,
            IsFbrEnabled  = fbrSettings?.IsFbrEnabled ?? false,
            Footer        = "Returns accepted within 7 days with original receipt."
        };

        foreach (var it in items)
        {
            r.Items.Add(new ReceiptItemBlock
            {
                Name       = it.MedicineName,
                Quantity   = it.Quantity,
                UnitPrice  = it.UnitPrice,
                LineTotal  = it.LineTotal,
                BatchNo    = it.BatchNo,
                Expiry     = it.ExpiryDate,
                TaxPct     = it.TaxRatePct
            });
        }
        return r;
    }
}
