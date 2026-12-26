using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace POSAI.Core.DTOs;

public class FbrInvoicePayload
{
    [JsonPropertyName("POSID")]
    public int POSID { get; set; }

    [JsonPropertyName("USIN")]
    public string USIN { get; set; } = string.Empty;

    [JsonPropertyName("DateTime")]
    public string DateTime { get; set; } = string.Empty;

    [JsonPropertyName("TotalQuantity")]
    public double TotalQuantity { get; set; }

    [JsonPropertyName("TotalBillAmount")]
    public double TotalBillAmount { get; set; }

    [JsonPropertyName("TotalSaleValue")]
    public double TotalSaleValue { get; set; }

    [JsonPropertyName("TotalTaxCharged")]
    public double TotalTaxCharged { get; set; }

    [JsonPropertyName("Discount")]
    public double Discount { get; set; }

    [JsonPropertyName("FurtherTax")]
    public double FurtherTax { get; set; } = 0.0;

    [JsonPropertyName("PaymentMode")]
    public int PaymentMode { get; set; } = 1;

    [JsonPropertyName("InvoiceType")]
    public int InvoiceType { get; set; } = 1;

    [JsonPropertyName("Items")]
    public List<FbrInvoiceItemPayload> Items { get; set; } = new();
}

public class FbrInvoiceItemPayload
{
    [JsonPropertyName("ItemCode")]
    public string ItemCode { get; set; } = string.Empty;

    [JsonPropertyName("ItemName")]
    public string ItemName { get; set; } = string.Empty;

    [JsonPropertyName("Quantity")]
    public double Quantity { get; set; }

    [JsonPropertyName("PCTCode")]
    public string PCTCode { get; set; } = "3004.9000";

    [JsonPropertyName("TaxRate")]
    public double TaxRate { get; set; } = 0.0;

    [JsonPropertyName("SaleValue")]
    public double SaleValue { get; set; }

    [JsonPropertyName("TotalAmount")]
    public double TotalAmount { get; set; }

    [JsonPropertyName("TaxCharged")]
    public double TaxCharged { get; set; } = 0.0;

    [JsonPropertyName("Discount")]
    public double Discount { get; set; } = 0.0;

    [JsonPropertyName("InvoiceType")]
    public int InvoiceType { get; set; } = 1;
}

public class FbrPostResult
{
    public bool Success { get; set; }
    public string FbrInvoiceNumber { get; set; } = string.Empty;
    public string QrCodeData { get; set; } = string.Empty;
    public string ResponseCode { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool IsQueuedOffline { get; set; }
}

public class FbrOfflineQueueItem
{
    public int QueueID { get; set; }
    public string LocalInvoiceNumber { get; set; } = string.Empty;
    public string JsonPayload { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public bool IsSynced { get; set; }
}
