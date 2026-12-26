using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>
/// Result of an FEFO allocation. <see cref="Allocations"/> describes which
/// batches to draw from; the BillingCounterViewModel uses this to inform
/// the cashier (e.g. "5 strips from Batch A (Mar 2026), 3 from Batch B (Sep 2026)").
/// <see cref="RemainingShort"/> &gt; 0 means the medicine has insufficient stock.
/// </summary>
public class FefoAllocationResult
{
    public List<StockAllocation> Allocations { get; set; } = new();
    public int TotalAvailable => Allocations.Sum(a => a.QuantityTaken);
    public int Requested       { get; set; }
    public int RemainingShort  => Math.Max(0, Requested - TotalAvailable);
}

public class BatchWithMedicine
{
    public Domain.Batch    Batch     { get; set; } = new();
    public Domain.Medicine Medicine  { get; set; } = new();
    public decimal         TotalStock => Medicine.IsActive ? Batch.QuantityOnHand : 0;
}
