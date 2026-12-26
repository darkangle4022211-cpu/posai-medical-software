namespace POSAI.Core.Enums;

/// <summary>Reference back to the source record that produced a StockMovement row.</summary>
public enum StockReferenceType
{
    None = 0,
    Invoice = 1,
    Return = 2,
    Purchase = 3,
    Manual = 4
}
