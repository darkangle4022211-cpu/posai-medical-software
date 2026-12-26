using System;
using POSAI.Core.Enums;

namespace POSAI.Core.Domain;

/// <summary>
/// A completed sale. Tax / price / discount are all snapshotted onto each
/// <see cref="InvoiceItem"/> so historical invoices survive master-data changes.
/// </summary>
public class Invoice
{
    public int            Id              { get; set; }
    public string         InvoiceNo       { get; set; } = string.Empty;
    public int?           CustomerId      { get; set; }
    public string?        CustomerName    { get; set; }     // snapshot
    public string?        CustomerPhone   { get; set; }     // snapshot
    public DateTime       InvoiceDate     { get; set; }
    public decimal        Subtotal        { get; set; }
    public decimal        DiscountAmount  { get; set; }
    public decimal        TaxAmount       { get; set; }
    public decimal        GrandTotal      { get; set; }
    public decimal        PaidAmount      { get; set; }
    public PaymentStatus  PaymentStatus   { get; set; }
    public PaymentMethod  PaymentMethod   { get; set; }
    public string?        Notes           { get; set; }
    public string?        MedicinesList   { get; set; }
    public string?        FbrInvoiceNumber{ get; set; }
    public string?        FbrQrCodeData   { get; set; }
    public DateTime       CreatedAt       { get; set; }
    public string         DisplayCustomerName
    {
        get => string.IsNullOrWhiteSpace(CustomerName) ? "Walk-in" : CustomerName;
        set => CustomerName = value;
    }
}
