using System;
using POSAI.Core.Enums;

namespace POSAI.Core.Domain;

/// <summary>
/// Append-only audit row for every change to <c>Batch.QuantityOnHand</c>.
/// Sum of <see cref="QuantityDelta"/> for a given batch always equals
/// the batch's current quantity (purchase and return in, sale out).
/// </summary>
public class StockMovement
{
    public int                Id              { get; set; }
    public int                MedicineId      { get; set; }
    public int?               BatchId         { get; set; }
    public StockMovementType  MovementType    { get; set; }
    public int                QuantityDelta   { get; set; }
    public StockReferenceType ReferenceType   { get; set; }
    public int?               ReferenceId     { get; set; }
    public string?            Notes           { get; set; }
    public DateTime           MovedAt         { get; set; }
}
