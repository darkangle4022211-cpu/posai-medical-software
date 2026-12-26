using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>A complete held bill as recalled from the HeldBills table.</summary>
public class HeldBillSummary
{
    public int      Id          { get; set; }
    public string   Label       { get; set; } = string.Empty;
    public int      ItemCount   { get; set; }
    public decimal  GrandTotal  { get; set; }
    public DateTime HeldAt      { get; set; }
    public string?  CustomerName{ get; set; }
}
