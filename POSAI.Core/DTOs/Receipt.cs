using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>One print-ready line on a 58mm thermal receipt.</summary>
public class ReceiptLine
{
    public ReceiptLineAlign Alignment { get; set; } = ReceiptLineAlign.Left;
    public bool              Bold      { get; set; }
    public bool              DoubleWidth { get; set; }
    public string            Text      { get; set; } = string.Empty;
}

public enum ReceiptLineAlign { Left, Center, Right }

/// <summary>The fully-formatted receipt, ready for ESC/POS byte emission.</summary>
public class Receipt
{
    public string                 StoreName    { get; set; } = string.Empty;
    public string?                StoreAddress { get; set; }
    public string?                StorePhone   { get; set; }
    public string?                TaxId        { get; set; }
    public string                 InvoiceNo    { get; set; } = string.Empty;
    public DateTime               InvoiceDate  { get; set; }
    public string?                CustomerName { get; set; }
    public string?                CustomerPhone{ get; set; }
    public List<ReceiptItemBlock> Items        { get; set; } = new();
    public decimal                Subtotal     { get; set; }
    public decimal                DiscountTotal{ get; set; }
    public decimal                TaxTotal     { get; set; }
    public decimal                GrandTotal   { get; set; }
    public decimal                PaidAmount   { get; set; }
    public decimal                BalanceDue   { get; set; }
    public string                 PaymentMethod{ get; set; } = "Cash";
    public string?                FbrPosId     { get; set; }
    public string?                FbrInvoiceNo { get; set; }
    public string?                FbrQrCodeData{ get; set; }
    public byte[]?                FbrQrCodeImage{ get; set; }
    public bool                   IsFbrEnabled { get; set; }
    public string?                Footer       { get; set; }
    public List<ReceiptLine>      HeaderLines  { get; set; } = new();
    public List<ReceiptLine>      FooterLines  { get; set; } = new();
}

public class ReceiptItemBlock
{
    public string  Name        { get; set; } = string.Empty;
    public int     Quantity    { get; set; }
    public decimal UnitPrice   { get; set; }
    public decimal LineTotal   { get; set; }
    public string? BatchNo     { get; set; }
    public DateTime? Expiry    { get; set; }
    public decimal TaxPct      { get; set; }
}
