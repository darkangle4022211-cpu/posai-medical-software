using System;

namespace POSAI.Core.Domain;

/// <summary>Header for a return. Each line is in <see cref="ReturnItem"/>.</summary>
public class Return
{
    public int      Id                  { get; set; }
    public string   ReturnNo            { get; set; } = string.Empty;
    public int      OriginalInvoiceId   { get; set; }
    public int?     CustomerId          { get; set; }
    public DateTime ReturnDate          { get; set; }
    public decimal  RefundAmount        { get; set; }
    public decimal  TaxRefunded         { get; set; }
    public string?  Notes               { get; set; }
}
