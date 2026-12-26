using System;

namespace POSAI.Core.Domain;

/// <summary>Stock source for purchase receipts. Soft-deleted via <see cref="IsActive"/>.</summary>
public class Supplier
{
    public int      Id            { get; set; }
    public string   Name          { get; set; } = string.Empty;
    public string?  ContactPerson { get; set; }
    public string?  Phone         { get; set; }
    public string?  Address       { get; set; }
    public decimal  OpeningBalance { get; set; }
    public decimal  CurrentBalance { get; set; }
    public bool     IsActive      { get; set; } = true;
    public DateTime CreatedAt     { get; set; }

    public override string ToString() => Name;
}
