using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>Search results for the F3 medicine-search dialog.</summary>
public class MedicineSearchResult
{
    public int     MedicineId      { get; set; }
    public int     SerialNumber    { get; set; }
    public string  Name            { get; set; } = string.Empty;
    public string? Barcode         { get; set; }
    public string? Manufacturer    { get; set; }
    public string? Composition     { get; set; }
    public string  Category        { get; set; } = "Medical";
    public decimal MRP             { get; set; }
    public decimal TaxRatePct      { get; set; }
    public int     PiecesPerPack   { get; set; } = 1;
    public int     AddPacks        { get; set; }
    public int     TotalOnHand     { get; set; }
    public int     AvailableOnHand { get; set; }
    public int     ExpiredOnHand   { get; set; }
    public string? EarliestExpiry  { get; set; }
}
