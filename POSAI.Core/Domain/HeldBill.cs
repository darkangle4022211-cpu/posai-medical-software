using System;

namespace POSAI.Core.Domain;

/// <summary>
/// A bill parked with F2. <see cref="CartJson"/> is a JSON-serialised list
/// of <c>CartLineDto</c>, written transactionally so a power blip never
/// loses the parked cart.
/// </summary>
public class HeldBill
{
    public int      Id          { get; set; }
    public string   Label       { get; set; } = string.Empty;
    public string   CartJson    { get; set; } = string.Empty;
    public int?     CustomerId  { get; set; }
    public DateTime HeldAt      { get; set; }
}
