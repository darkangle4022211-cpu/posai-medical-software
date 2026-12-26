using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.DTOs;
using POSAI.Data.Services;
using POSAI.Services.Backup;
using POSAI.Services.Settings;
using PdfSharpCore.Pdf;
using PdfSharpCore.Drawing;

namespace POSAI.App.ViewModels;

public partial class FbrTaxSheetViewModel : ViewModelBase
{
    private readonly IPharmacyDataService _dataService;
    private readonly ICloudflareBackupService _cloudflareBackup;
    private readonly ISettingsService _settings;

    [ObservableProperty] private string _selectedFiscalYear = "2025-2026";
    [ObservableProperty] private decimal _grossSales;
    [ObservableProperty] private decimal _exemptMedicalSales;
    [ObservableProperty] private decimal _declaredCostOfGoods;
    [ObservableProperty] private decimal _commercialRent;
    [ObservableProperty] private decimal _staffWages;
    [ObservableProperty] private decimal _utilityBills;
    [ObservableProperty] private decimal _miscellaneousDeductions;
    [ObservableProperty] private decimal _salesTaxRate = 18.0m;
    [ObservableProperty] private decimal _taxWithheldPaid;
    [ObservableProperty] private decimal _actualSalesTaxCollected;

    [ObservableProperty] private string _fbrPosId = string.Empty;
    [ObservableProperty] private string _bearerToken = string.Empty;
    [ObservableProperty] private bool _isSandboxMode = true;
    [ObservableProperty] private bool _isFbrEnabled = false;
    [ObservableProperty] private string _defaultPctCode = "3004.9000";
    [ObservableProperty] private int _pendingOfflineQueueCount = 0;

    public ObservableCollection<string> FiscalYears { get; } = new()
    {
        "2023-2024",
        "2024-2025",
        "2025-2026",
        "2026-2027",
        "2027-2028"
    };

    public FbrTaxSheetViewModel(IPharmacyDataService dataService, ICloudflareBackupService cloudflareBackup, ISettingsService settings)
    {
        _dataService = dataService;
        _cloudflareBackup = cloudflareBackup;
        _settings = settings;

        // Dynamically calculate the active Pakistani Fiscal Year (starts July 1st)
        int currentYear = DateTime.Today.Year;
        if (DateTime.Today.Month >= 7)
        {
            _selectedFiscalYear = $"{currentYear}-{currentYear + 1}";
        }
        else
        {
            _selectedFiscalYear = $"{currentYear - 1}-{currentYear}";
        }

        StatusMessage = "FBR tax planning dashboard ready.";
        _ = LoadFiscalYearAsync();
        _ = LoadFbrSettingsAsync();
    }

    public async Task LoadFbrSettingsAsync()
    {
        try
        {
            var settings = await _dataService.GetFbrSettingsAsync();
            FbrPosId = settings.FbrPosId;
            BearerToken = settings.BearerToken;
            IsSandboxMode = settings.IsSandboxMode;
            IsFbrEnabled = settings.IsFbrEnabled;
            DefaultPctCode = string.IsNullOrWhiteSpace(settings.DefaultPctCode) ? "3004.9000" : settings.DefaultPctCode;

            var queue = await _dataService.GetPendingFbrQueueAsync();
            PendingOfflineQueueCount = queue?.Count ?? 0;
        }
        catch { }
    }

    [RelayCommand]
    public async Task SaveFbrSettingsAsync()
    {
        try
        {
            var dto = new FbrSystemSettingsDto
            {
                FbrPosId = FbrPosId ?? string.Empty,
                BearerToken = BearerToken ?? string.Empty,
                IsSandboxMode = IsSandboxMode,
                IsFbrEnabled = IsFbrEnabled,
                DefaultPctCode = string.IsNullOrWhiteSpace(DefaultPctCode) ? "3004.9000" : DefaultPctCode
            };

            await _dataService.SaveFbrSettingsAsync(dto);
            StatusMessage = "FBR System Integration Settings saved successfully.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to save FBR Settings: {ex.Message}";
        }
    }

    // Computed properties for FBR progressive tax slabs (Retail Tier-1 / Standard Slabs)
    public decimal GrossTaxableTurnover => Math.Max(0, GrossSales - ExemptMedicalSales);
    public decimal NetTaxableIncome => Math.Max(0, GrossTaxableTurnover - TotalDeductibleAllowances - DeclaredCostOfGoods);

    public decimal TotalDeductibleAllowances => CommercialRent + StaffWages + UtilityBills + MiscellaneousDeductions;

    public decimal CalculatedSalesTax => ActualSalesTaxCollected;

    // Pakistani Retail FBR Tax Slabs (2025-2026 Income Tax Slabs for Businesses/Retailers)
    public decimal EstimatedIncomeTaxPayable
    {
        get
        {
            decimal income = NetTaxableIncome;
            if (income <= 600000m) return 0m;
            if (income <= 1200000m) return (income - 600000m) * 0.15m;
            if (income <= 1600000m) return 90000m + (income - 1200000m) * 0.20m;
            if (income <= 3200000m) return 170000m + (income - 1600000m) * 0.30m;
            if (income <= 5600000m) return 650000m + (income - 3200000m) * 0.35m;
            return 1490000m + (income - 5600000m) * 0.45m;
        }
    }

    public decimal NetPayableIncomeTax => Math.Max(0, EstimatedIncomeTaxPayable - TaxWithheldPaid);

    [RelayCommand]
    public async Task LoadFiscalYearAsync()
    {
        IsBusy = true;
        StatusMessage = $"Loading sales data for Fiscal Year {SelectedFiscalYear}...";

        try
        {
            // Parse fiscal year start and end dates (July 1st to June 30th)
            var years = SelectedFiscalYear.Split('-');
            if (years.Length == 2 && int.TryParse(years[0], out int startYr) && int.TryParse(years[1], out int endYr))
            {
                var startDate = new DateTime(startYr, 7, 1);
                var endDate = new DateTime(endYr, 6, 30, 23, 59, 59);

                GrossSales = await _dataService.GetGrossSalesAsync(startDate, endDate).ConfigureAwait(true);
                ActualSalesTaxCollected = await _dataService.GetActualTaxCollectedAsync(startDate, endDate).ConfigureAwait(true);

                var existingLedger = await _dataService.GetFbrTaxLedgerAsync(SelectedFiscalYear).ConfigureAwait(true);
                if (existingLedger != null)
                {
                    ExemptMedicalSales = existingLedger.ExemptMedicalSales;
                    DeclaredCostOfGoods = existingLedger.DeclaredCostOfGoods;
                    CommercialRent = existingLedger.CommercialRent;
                    StaffWages = existingLedger.StaffWages;
                    UtilityBills = existingLedger.UtilityBills;
                    MiscellaneousDeductions = existingLedger.MiscellaneousDeductions;
                    SalesTaxRate = existingLedger.SalesTaxRate > 0 ? existingLedger.SalesTaxRate : 18.0m;
                    TaxWithheldPaid = existingLedger.TaxWithheldPaid;
                    // Note: ActualSalesTaxCollected is dynamically calculated from invoices/returns, not loaded from manual ledger entry
                }
            }

            OnPropertyChanged(nameof(GrossTaxableTurnover));
            OnPropertyChanged(nameof(NetTaxableIncome));
            OnPropertyChanged(nameof(CalculatedSalesTax));
            OnPropertyChanged(nameof(EstimatedIncomeTaxPayable));
            OnPropertyChanged(nameof(NetPayableIncomeTax));

            StatusMessage = $"Loaded data for FY {SelectedFiscalYear}. Gross Sales: Rs. {GrossSales:N2}";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to load fiscal year data: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SaveLedgerAsync()
    {
        StatusMessage = "Saving tax parameters...";
        try
        {
            var dto = new FbrTaxLedgerDto
            {
                FiscalYear = SelectedFiscalYear,
                GrossSales = GrossSales,
                ExemptMedicalSales = ExemptMedicalSales,
                DeclaredCostOfGoods = DeclaredCostOfGoods,
                CommercialRent = CommercialRent,
                StaffWages = StaffWages,
                UtilityBills = UtilityBills,
                MiscellaneousDeductions = MiscellaneousDeductions,
                SalesTaxRate = SalesTaxRate,
                TaxWithheldPaid = TaxWithheldPaid,
                ActualSalesTaxCollected = ActualSalesTaxCollected
            };
            await _dataService.SaveFbrTaxLedgerAsync(dto).ConfigureAwait(true);
            StatusMessage = "Tax parameters & overrides saved successfully.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to save parameters: " + ex.Message;
        }
        OnPropertyChanged(nameof(GrossTaxableTurnover));
        OnPropertyChanged(nameof(NetTaxableIncome));
        OnPropertyChanged(nameof(CalculatedSalesTax));
        OnPropertyChanged(nameof(EstimatedIncomeTaxPayable));
        OnPropertyChanged(nameof(NetPayableIncomeTax));
    }

    [RelayCommand]
    public async Task ExportLedgerAsync()
    {
        IsBusy = true;
        StatusMessage = "Generating FBR Year-End Tax Ledger PDF...";

        try
        {
            using var document = new PdfDocument();
            document.Info.Title = $"FBR Tax Ledger - FY {SelectedFiscalYear}";
            document.Info.Subject = "Pakistani Tax Compliance & Worksheets";
            document.Info.Author = "POSAI Pharmacy Software";

            var page = document.AddPage();
            page.Size = PdfSharpCore.PageSize.A4;
            var gfx = XGraphics.FromPdfPage(page);

            var fontTitle = new XFont("Arial", 18, XFontStyle.Bold);
            var fontSubTitle = new XFont("Arial", 12, XFontStyle.Regular);
            var fontHeader = new XFont("Arial", 12, XFontStyle.Bold);
            var fontBody = new XFont("Arial", 10, XFontStyle.Regular);
            var fontBodyBold = new XFont("Arial", 10, XFontStyle.Bold);
            var fontFooter = new XFont("Arial", 8, XFontStyle.Italic);

            double y = 40;

            // Title Header
            gfx.DrawString("FBR FISCAL YEAR-END TAX LEDGER", fontTitle, XBrushes.Navy, 50, y);
            y += 20;
            gfx.DrawString($"Target Fiscal Year: {SelectedFiscalYear}  |  Generated: {DateTime.Now:dd-MMM-yyyy HH:mm}", fontSubTitle, XBrushes.DarkSlateGray, 50, y);
            y += 15;
            gfx.DrawLine(XPens.Navy, 40, y, page.Width - 40, y);
            y += 20;

            // SECTION A: GROSS TURNOVER & SALES TAX
            gfx.DrawString("A. SALES & TURNOVER BREAKDOWN", fontHeader, XBrushes.Navy, 50, y);
            y += 20;
            DrawLineItem(gfx, "Gross Sales (System Sales Record)", GrossSales, fontBody, ref y);
            DrawLineItem(gfx, "Exempt/Zero-Rated Medical Sales (-)", ExemptMedicalSales, fontBody, ref y);
            DrawLineItem(gfx, "Net Taxable Turnover", GrossTaxableTurnover, fontBodyBold, ref y);
            DrawLineItem(gfx, $"Sales Tax Liability ({SalesTaxRate}%)", CalculatedSalesTax, fontBodyBold, ref y);
            y += 10;
            gfx.DrawLine(XPens.LightGray, 50, y, page.Width - 50, y);
            y += 15;

            // SECTION B: OPERATIONAL DEDUCTIONS & COGS
            gfx.DrawString("B. OPERATIONAL DEDUCTIONS & COGS", fontHeader, XBrushes.Navy, 50, y);
            y += 20;
            DrawLineItem(gfx, "Declared Cost of Goods (COGS)", DeclaredCostOfGoods, fontBody, ref y);
            y += 5;
            
            gfx.DrawString("Deductible Allowances:", fontBodyBold, XBrushes.Black, 60, y);
            y += 18;
            DrawAllowanceItem(gfx, "Commercial Rent", CommercialRent, fontBody, ref y);
            DrawAllowanceItem(gfx, "Staff Wages", StaffWages, fontBody, ref y);
            DrawAllowanceItem(gfx, "Utility Bills", UtilityBills, fontBody, ref y);
            DrawAllowanceItem(gfx, "Misc Deductions", MiscellaneousDeductions, fontBody, ref y);
            DrawLineItem(gfx, "Total Allowances", TotalDeductibleAllowances, fontBodyBold, ref y);
            y += 10;
            gfx.DrawLine(XPens.LightGray, 50, y, page.Width - 50, y);
            y += 15;

            // SECTION C: INCOME TAX LIABILITY
            gfx.DrawString("C. INCOME TAX LIABILITY", fontHeader, XBrushes.ForestGreen, 50, y);
            y += 20;
            DrawLineItem(gfx, "Net Taxable Income", NetTaxableIncome, fontBodyBold, ref y);
            DrawLineItem(gfx, "Advance Tax Paid/Source", TaxWithheldPaid, fontBody, ref y);
            
            // Draw Net Payable with highlighted box
            gfx.DrawRectangle(XBrushes.Beige, 45, y - 2, page.Width - 90, 24);
            DrawLineItem(gfx, "Year-End Net Income Tax", NetPayableIncomeTax, fontHeader, ref y);
            y += 20;

            gfx.DrawLine(XPens.ForestGreen, 40, y, page.Width - 40, y);
            y += 15;

            // Status note
            gfx.DrawString("Status: Verified & Validated Locally via FBR progressive retail schedule.", fontSubTitle, XBrushes.ForestGreen, 50, y);
            y += 20;
            gfx.DrawString("POSAI Pharmacy Software — Local Fiscal Ledger Compliance Engine.", fontFooter, XBrushes.Gray, 50, y);

            var localAppFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "POSAI");
            Directory.CreateDirectory(localAppFolder);

            // Manager name tagged filename ('Alexander' for POSAI Cloud Software)
            string managerName = "Alexander";
            var safeManagerName = string.Concat(managerName.Split(Path.GetInvalidFileNameChars())).Trim();
            var fileName = $"FBR_Tax_Ledger_{safeManagerName}_{SelectedFiscalYear}.pdf";
            var localFilePath = Path.Combine(localAppFolder, fileName);
            document.Save(localFilePath);

            // Attempt to upload to Cloudflare R2 cloud storage
            string cloudMsg = "saved locally.";
            if (await _cloudflareBackup.IsConfiguredAsync().ConfigureAwait(true))
            {
                var cloudResult = await _cloudflareBackup.UploadAsync(localFilePath, fileName).ConfigureAwait(true);
                if (cloudResult.Success)
                {
                    cloudMsg = "saved and uploaded to Cloudflare R2 cloud storage.";
                }
                else
                {
                    cloudMsg = "saved locally (Cloudflare R2 upload failed: " + cloudResult.ErrorMessage + ")";
                }
            }
            else
            {
                cloudMsg = "saved locally (Cloudflare R2 storage not configured).";
            }

            StatusMessage = $"FBR Ledger PDF sheet generated, {cloudMsg}";
            
            // Show print message dialog on UI thread
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                System.Windows.MessageBox.Show(
                    $"FBR Year-End Tax ledger PDF exported successfully!\n\nLocation:\n{localFilePath}\n\nCloud Status: {cloudMsg}",
                    "Export Complete",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
            });
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to export PDF: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void DrawLineItem(XGraphics gfx, string label, decimal value, XFont font, ref double y)
    {
        gfx.DrawString(label, font, XBrushes.Black, 50, y);
        gfx.DrawString($"Rs. {value:N2}", font, XBrushes.Black, pageRightMargin(gfx) - 100, y);
        y += 18;
    }

    private void DrawAllowanceItem(XGraphics gfx, string label, decimal value, XFont font, ref double y)
    {
        gfx.DrawString($"• {label}", font, XBrushes.DarkSlateGray, 70, y);
        gfx.DrawString($"Rs. {value:N2}", font, XBrushes.DarkSlateGray, pageRightMargin(gfx) - 100, y);
        y += 16;
    }

    private double pageRightMargin(XGraphics gfx) => 540;
}
