using System;

namespace POSAI.Core.Domain;

/// <summary>
/// One physical batch of one medicine. FEFO invariant: queries always
/// order by <see cref="ExpiryDate"/> ASC, then <see cref="Id"/> ASC.
/// <see cref="QuantityOnHand"/> is the live count, mutated inside an
/// explicit DB transaction on every sale / return / purchase.
/// </summary>
public class Batch
{
    public int      Id              { get; set; }
    public int      MedicineId      { get; set; }
    public int?     SupplierId      { get; set; }
    public string   BatchNo         { get; set; } = string.Empty;
    public DateTime ExpiryDate      { get; set; }
    public int      QuantityOnHand  { get; set; }
    public decimal  PurchasePrice   { get; set; }
    public decimal  MRP             { get; set; }
    public string?  PaymentMethod   { get; set; }
    public DateTime CreatedAt       { get; set; }
    public DateTime UpdatedAt       { get; set; }
}
