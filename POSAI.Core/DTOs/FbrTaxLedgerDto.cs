namespace POSAI.Core.DTOs;

public class FbrTaxLedgerDto
{
    public string FiscalYear { get; set; } = string.Empty;
    public decimal GrossSales { get; set; }
    public decimal ExemptMedicalSales { get; set; }
    public decimal DeclaredCostOfGoods { get; set; }
    public decimal CommercialRent { get; set; }
    public decimal StaffWages { get; set; }
    public decimal UtilityBills { get; set; }
    public decimal MiscellaneousDeductions { get; set; }
    public decimal SalesTaxRate { get; set; } = 18.0m;
    public decimal TaxWithheldPaid { get; set; }
    public decimal ActualSalesTaxCollected { get; set; }
}
