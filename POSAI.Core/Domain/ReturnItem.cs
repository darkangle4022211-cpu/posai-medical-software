using System;

namespace POSAI.Core.Domain;

/// <summary>
/// One returned line. <see cref="BatchId"/> is the batch the stock is
/// credited back into — same batch that was originally sold, so the FEFO
/// ledger stays correct and the batch's quantity reconciles.
/// </summary>
public class ReturnItem
{
    public int     Id                      { get; set; }
    public int     ReturnId                { get; set; }
    public int     OriginalInvoiceItemId   { get; set; }
    public int     MedicineId              { get; set; }
    public int?    BatchId                 { get; set; }
    public int     Quantity                { get; set; }
    public decimal UnitPrice               { get; set; }
    public decimal LineRefund              { get; set; }
    public decimal LineTaxRefund           { get; set; }
    public string? MedicineName            { get; set; }
}
