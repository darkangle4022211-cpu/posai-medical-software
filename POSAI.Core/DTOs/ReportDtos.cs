using System;
using System.Collections.Generic;
using POSAI.Core.Enums;

namespace POSAI.Core.DTOs;

// -------- Reports --------

public class DailySalesSummary
{
    public DateTime Date         { get; set; }
    public int      InvoiceCount { get; set; }
    public decimal  Subtotal     { get; set; }
    public decimal  TaxTotal     { get; set; }
    public decimal  DiscountTotal{ get; set; }
    public decimal  GrandTotal   { get; set; }
    public decimal  CashTotal    { get; set; }
    public decimal  CreditTotal  { get; set; }
}

public class ItemSalesRow
{
    public int      MedicineId    { get; set; }
    public string   MedicineName  { get; set; } = string.Empty;
    public int      QuantitySold  { get; set; }
    public decimal  GrossTotal    { get; set; }
    public decimal  TaxCollected  { get; set; }
}

public class CustomerOutstandingRow
{
    public int     CustomerId    { get; set; }
    public string  CustomerName  { get; set; } = string.Empty;
    public string? Phone         { get; set; }
    public decimal CurrentBalance{ get; set; }
    public int     UnpaidInvoiceCount { get; set; }
    public DateTime? LastInvoiceDate { get; set; }
}

public class NearExpiryRow
{
    public int     BatchId        { get; set; }
    public int     MedicineId     { get; set; }
    public string  MedicineName   { get; set; } = string.Empty;
    public string  BatchNo        { get; set; } = string.Empty;
    public DateTime ExpiryDate    { get; set; }
    public int     QuantityOnHand { get; set; }
    public int     DaysUntilExpiry => (int)(ExpiryDate.Date - DateTime.Today).TotalDays;
}

public class LowStockRow
{
    public int     MedicineId     { get; set; }
    public string  MedicineName   { get; set; } = string.Empty;
    public string? Barcode        { get; set; }
    public int     TotalOnHand    { get; set; }
    public int     ExpiredOnHand  { get; set; }
    public int     ReorderLevel   { get; set; }
    
    public int     ActiveOnHand   => TotalOnHand - ExpiredOnHand;
    public bool    IsBelowReorder => ActiveOnHand <= ReorderLevel;

    public string StockDisplay => ExpiredOnHand > 0 
        ? $"{ActiveOnHand} ({ExpiredOnHand} expired)" 
        : ActiveOnHand.ToString();
}
