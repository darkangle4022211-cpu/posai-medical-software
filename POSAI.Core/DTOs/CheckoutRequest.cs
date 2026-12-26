using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>
/// One batch slice consumed by the FEFO allocator. The same request qty
/// may consume multiple batches; the allocator emits one of these per batch.
/// </summary>
public class StockAllocation
{
    public int      BatchId         { get; set; }
    public string   BatchNo         { get; set; } = string.Empty;
    public DateTime ExpiryDate      { get; set; }
    public decimal  UnitPrice       { get; set; }   // MRP at time of allocation
    public decimal  TaxRatePct      { get; set; }   // tax rate snapshotted from medicine
    public int      QuantityTaken   { get; set; }
}

/// <summary>What the BillingCounterViewModel sends to the data layer on F4 Pay.</summary>
public class CheckoutRequest
{
    public int?                          CustomerId    { get; set; }
    public string?                       CustomerName  { get; set; }
    public string?                       CustomerPhone { get; set; }
    public decimal                       BillDiscountPct  { get; set; }
    public Enums.PaymentMethod           PaymentMethod { get; set; }
    public decimal                       PaidAmount    { get; set; }
    public string?                       Notes         { get; set; }
    public List<CheckoutLineRequest>     Lines         { get; set; } = new();
}

public class CheckoutLineRequest
{
    public int        MedicineId   { get; set; }
    public string?    MedicineName { get; set; }
    public int?       BatchId      { get; set; }
    public string?    BatchNo      { get; set; }
    public int        Quantity     { get; set; }
    public decimal    UnitPrice    { get; set; }
    public decimal    DiscountPct  { get; set; }
    public decimal    TaxRatePct   { get; set; }
    public bool       IsManualItem { get; set; }
}

/// <summary>What the data layer hands back after a successful commit.</summary>
public class CheckoutResult
{
    public int      InvoiceId     { get; set; }
    public string   InvoiceNo     { get; set; } = string.Empty;
    public decimal  GrandTotal    { get; set; }
    public int      ItemsCount    { get; set; }
    public DateTime InvoiceDate   { get; set; }
}
