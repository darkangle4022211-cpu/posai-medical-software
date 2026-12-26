namespace POSAI.Core.Enums;

/// <summary>Append-only ledger entries. Quantities are signed (+ in, - out).</summary>
public enum StockMovementType
{
    Purchase = 0,
    Sale = 1,
    Return = 2,
    Adjustment = 3,
    Damage = 4,
    ExpiryWriteOff = 5
}
