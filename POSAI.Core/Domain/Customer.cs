using System;

namespace POSAI.Core.Domain;

/// <summary>
/// A walk-in or credit customer. <see cref="CurrentBalance"/> &gt; 0 means
/// the customer owes us that amount; it's the running balance across all
/// credit invoices and recorded payments.
/// </summary>
public class Customer
{
    public int      Id              { get; set; }
    public string   Name            { get; set; } = string.Empty;
    public string?  Phone           { get; set; }
    public string?  Address         { get; set; }
    public decimal  OpeningBalance  { get; set; }
    public decimal  CurrentBalance  { get; set; }
    public bool     IsActive        { get; set; } = true;
    public DateTime CreatedAt       { get; set; }
    public DateTime UpdatedAt       { get; set; }

    public override string ToString() => Name;
}
