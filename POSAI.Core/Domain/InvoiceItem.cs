using System;

namespace POSAI.Core.Domain;

/// <summary>
/// A line on an invoice. Every mutable field (price, discount, tax) is
/// snapshotted here so the printed receipt and the totals survive any later
/// change to the medicine master or its batches.
/// </summary>
public class InvoiceItem
{
    public int      Id              { get; set; }
    public int      InvoiceId       { get; set; }
    public int      MedicineId      { get; set; }
    public string   MedicineName    { get; set; } = string.Empty;     // snapshot
    public int?     BatchId         { get; set; }
    public string?  BatchNo         { get; set; }                    // snapshot
    public DateTime? ExpiryDate     { get; set; }                    // snapshot
    public int      Quantity        { get; set; }
    public decimal  UnitPrice       { get; set; }
    public decimal  DiscountPct     { get; set; }
    public decimal  DiscountAmount  { get; set; }
    public decimal  LineSubtotal    { get; set; }
    public decimal  TaxRatePct      { get; set; }
    public decimal  TaxAmount       { get; set; }
    public decimal  LineTotal       { get; set; }
    public bool     IsManualItem    { get; set; }
}
