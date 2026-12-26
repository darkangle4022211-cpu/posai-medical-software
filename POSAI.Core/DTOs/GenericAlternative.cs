using System;
using System.Collections.Generic;

namespace POSAI.Core.DTOs;

/// <summary>One row in the "Suggested alternatives" panel from the Cerebras LLM.</summary>
public class GenericAlternative
{
    public string  Name           { get; set; } = string.Empty;
    public string  Composition    { get; set; } = string.Empty;
    public string  Reason         { get; set; } = string.Empty;     // why it's a substitute
    public string  StrengthForm   { get; set; } = string.Empty;     // "500mg tablet", "100ml syrup"
    public decimal IndicativePrice { get; set; }                   // optional, the LLM may not know
    public int?    LocalMedicineId { get; set; }
    public int     InStockQty      { get; set; }
}

public class AlternativesResponse
{
    public List<GenericAlternative> Alternatives { get; set; } = new();
    public string                   Disclaimer   { get; set; } =
        "Advisory only. Pharmacist must confirm substitution. POSAI is not liable for clinical outcomes.";
    public string?                  Error        { get; set; }
    public bool                     FromCache    { get; set; }
}
