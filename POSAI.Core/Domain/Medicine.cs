using System;

namespace POSAI.Core.Domain;

/// <summary>
/// Master record for a sellable medicine. Stock is held in <see cref="Batch"/> rows
/// keyed by <see cref="Id"/>. Tax is per-medicine and snapshotted onto each
/// <see cref="InvoiceItem"/> at sale time.
/// </summary>
public class Medicine
{
    public int     Id              { get; set; }
    public string  Name            { get; set; } = string.Empty;
    public string? Barcode         { get; set; }
    public string? Manufacturer    { get; set; }
    public string? Composition     { get; set; }
    public string? PackSize        { get; set; }
    public string? PackUnit        { get; set; }
    public string  Category        { get; set; } = "Medical";
    public int     PiecesPerPack   { get; set; } = 1;
    public decimal TaxRatePct      { get; set; }
    public int     ReorderLevel    { get; set; }
    public bool    IsActive        { get; set; } = true;
    public DateTime CreatedAt      { get; set; }
    public DateTime UpdatedAt      { get; set; }

    public override string ToString() => Name;
}
