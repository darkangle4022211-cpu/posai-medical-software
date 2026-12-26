using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Printing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Data.Services;

namespace POSAI.App.ViewModels;

public partial class POSAI_MissingFeaturesViewModel : ObservableObject
{
    private readonly BillingCounterViewModel _parent;
    private readonly IPharmacyDataService _dataService;
    private readonly IMedicineRepository _meds;
    private readonly IBatchRepository _batches;

    public POSAI_MissingFeaturesViewModel(
        BillingCounterViewModel parent,
        IPharmacyDataService dataService,
        IMedicineRepository meds,
        IBatchRepository batches)
    {
        _parent = parent;
        _dataService = dataService;
        _meds = meds;
        _batches = batches;

        GenericSubstitutions = new ObservableCollection<GenericSubstitutionDto>();
        DraftInvoices = new ObservableCollection<DraftInvoiceDto>();
        SuppliersList = new ObservableCollection<SupplierDto>();
        SelectedSupplierTransactions = new ObservableCollection<SupplierTransactionDto>();
        ShortageDemands = new ObservableCollection<ShortageDemandDto>();
        RecentExpenses = new ObservableCollection<ExpenseDto>();
        RecentRefusedSales = new ObservableCollection<RefusedSaleDto>();
    }

    // =========================================================================
    //  FEATURE 1: Refused / Missed Sales Logger (Alt + F2)
    // =========================================================================
    [ObservableProperty] private string _refusedSaleSearchText = string.Empty;
    [ObservableProperty] private int _refusedSaleQty = 1;
    [ObservableProperty] private bool _isRefusedSaleModalOpen;
    public ObservableCollection<RefusedSaleDto> RecentRefusedSales { get; }

    [RelayCommand]
    public void OpenRefusedSaleModal(string? defaultText)
    {
        RefusedSaleSearchText = defaultText ?? string.Empty;
        RefusedSaleQty = 1;
        IsRefusedSaleModalOpen = true;
    }

    [RelayCommand]
    public async Task SaveRefusedSaleAsync()
    {
        if (string.IsNullOrWhiteSpace(RefusedSaleSearchText) || RefusedSaleQty <= 0)
        {
            _parent.StatusBanner = "Invalid search text or quantity.";
            return;
        }

        try
        {
            await _dataService.LogRefusedSaleAsync(RefusedSaleSearchText, RefusedSaleQty).ConfigureAwait(true);
            _parent.StatusBanner = $"Logged refused sale: {RefusedSaleSearchText} (Qty: {RefusedSaleQty})";
            IsRefusedSaleModalOpen = false;
            await RefreshRefusedSalesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to log refused sale: " + ex.Message;
        }
    }

    [RelayCommand]
    public void CancelRefusedSale() => IsRefusedSaleModalOpen = false;

    public async Task RefreshRefusedSalesAsync()
    {
        var list = await _dataService.GetRecentRefusedSalesAsync().ConfigureAwait(true);
        RecentRefusedSales.Clear();
        foreach (var r in list) RecentRefusedSales.Add(r);
    }

    // =========================================================================
    //  FEATURE 2: Generic Substitution Finder (Alt + F6)
    // =========================================================================
    [ObservableProperty] private bool _isGenericDrawerOpen;
    public ObservableCollection<GenericSubstitutionDto> GenericSubstitutions { get; }

    [RelayCommand]
    public async Task FindGenericSubstitutionsAsync()
    {
        if (_parent.SelectedLine is null || _parent.SelectedLine.IsManualItem)
        {
            _parent.StatusBanner = "Please select a standard medicine line in the cart first.";
            return;
        }

        IsGenericDrawerOpen = true;
        try
        {
            var list = await _dataService.GetGenericSubstitutionsAsync(_parent.SelectedLine.MedicineId).ConfigureAwait(true);
            GenericSubstitutions.Clear();
            foreach (var s in list) GenericSubstitutions.Add(s);
            _parent.StatusBanner = $"Found {GenericSubstitutions.Count} generic alternative(s).";
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Error checking substitutes: " + ex.Message;
        }
    }

    [RelayCommand]
    public void CloseGenericDrawer() => IsGenericDrawerOpen = false;

    [RelayCommand]
    public async Task AddSubstitutionToCartAsync(GenericSubstitutionDto sub)
    {
        if (sub is null) return;
        try
        {
            var search = await _meds.SearchWithStockAsync(sub.MedicineName, 1).ConfigureAwait(true);
            var match = search.FirstOrDefault(m => string.Equals(m.Name, sub.MedicineName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                await _parent.AddMedicineToCartAsync(match.MedicineId, 1).ConfigureAwait(true);
                _parent.StatusBanner = $"Added generic alternative: {sub.MedicineName}.";
            }
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to add alternative to cart: " + ex.Message;
        }
    }

    // =========================================================================
    //  FEATURE 3: Item Notes & Alerts (Alt + F7)
    // =========================================================================
    [ObservableProperty] private bool _isAlertBannerVisible;
    [ObservableProperty] private string _activeAlertMessage = string.Empty;
    [ObservableProperty] private string? _alertNoteText;
    [ObservableProperty] private bool _isAlertEditModalOpen;
    [ObservableProperty] private string _alertEditMedName = string.Empty;
    private int _alertEditMedId;

    public async Task CheckAlertNoteAsync(int medicineId, string medicineName)
    {
        try
        {
            var note = await _dataService.GetAlertNoteAsync(medicineId).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(note))
            {
                ActiveAlertMessage = $"[ALERT - {medicineName}]: {note}";
                IsAlertBannerVisible = true;
            }
            else
            {
                IsAlertBannerVisible = false;
            }
        }
        catch
        {
            IsAlertBannerVisible = false;
        }
    }

    [RelayCommand]
    public void OpenAlertEditModal()
    {
        if (_parent.SelectedLine is null || _parent.SelectedLine.IsManualItem)
        {
            _parent.StatusBanner = "Please select a standard medicine line in the cart first.";
            return;
        }
        _alertEditMedId = _parent.SelectedLine.MedicineId;
        AlertEditMedName = _parent.SelectedLine.MedicineName;
        _ = LoadCurrentAlertNoteAsync();
    }

    private async Task LoadCurrentAlertNoteAsync()
    {
        AlertNoteText = await _dataService.GetAlertNoteAsync(_alertEditMedId).ConfigureAwait(true);
        IsAlertEditModalOpen = true;
    }

    [RelayCommand]
    public async Task SaveAlertNoteAsync()
    {
        try
        {
            await _dataService.SaveAlertNoteAsync(_alertEditMedId, AlertNoteText).ConfigureAwait(true);
            _parent.StatusBanner = "Alert note updated successfully.";
            IsAlertEditModalOpen = false;
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to update alert note: " + ex.Message;
        }
    }

    [RelayCommand]
    public void CancelAlertEdit() => IsAlertEditModalOpen = false;

    [RelayCommand]
    public void DismissAlert()
    {
        IsAlertBannerVisible = false;
    }

    // =========================================================================
    //  FEATURE 4: Institutional Quotations (Drafts) (Alt + F8)
    // =========================================================================
    [ObservableProperty] private bool _isDraftsDrawerOpen;
    [ObservableProperty] private DraftInvoiceDto? _selectedDraft;
    public ObservableCollection<DraftInvoiceDto> DraftInvoices { get; }

    [RelayCommand]
    public async Task SaveAsDraftAsync()
    {
        if (_parent.Lines.Count == 0)
        {
            await OpenDraftsDrawerAsync().ConfigureAwait(true);
            return;
        }

        try
        {
            var req = new CheckoutRequest
            {
                CustomerId = _parent.Customer?.Id,
                CustomerName = _parent.Customer?.Name,
                CustomerPhone = _parent.Customer?.Phone,
                BillDiscountPct = _parent.BillDiscountPct,
                PaymentMethod = _parent.PaymentMethod,
                PaidAmount = _parent.PaidAmount,
                Notes = "Quotation/Draft Invoice",
                Lines = _parent.Lines.Select(l => new CheckoutLineRequest
                {
                    MedicineId = l.MedicineId,
                    BatchId = l.BatchId,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    DiscountPct = l.DiscountPct,
                    TaxRatePct = l.TaxRatePct,
                    IsManualItem = l.IsManualItem
                }).ToList()
            };

            int draftId = await _dataService.SaveInvoiceAsDraftAsync(req).ConfigureAwait(true);
            _parent.StatusBanner = $"Saved draft invoice #{draftId} successfully.";
            _parent.ClearCart();
            await RefreshDraftsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to save draft invoice: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task OpenDraftsDrawerAsync()
    {
        IsDraftsDrawerOpen = true;
        await RefreshDraftsAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public void CloseDraftsDrawer() => IsDraftsDrawerOpen = false;

    public async Task RefreshDraftsAsync()
    {
        DraftInvoices.Clear();
        var list = await _dataService.GetDraftInvoicesAsync().ConfigureAwait(true);
        foreach (var d in list) DraftInvoices.Add(d);

        try
        {
            var heldSummaries = await _parent.HeldRepository.GetSummariesAsync(50).ConfigureAwait(true);
            foreach (var h in heldSummaries)
            {
                if (!DraftInvoices.Any(d => d.Id == h.Id && d.InvoiceNo == h.Label))
                {
                    DraftInvoices.Add(new DraftInvoiceDto
                    {
                        Id = h.Id,
                        InvoiceNo = h.Label,
                        CustomerName = string.IsNullOrWhiteSpace(h.CustomerName) ? "Cash Customer" : h.CustomerName,
                        GrandTotal = h.GrandTotal,
                        InvoiceDate = h.HeldAt.ToString("yyyy-MM-dd HH:mm")
                    });
                }
            }
        }
        catch { }
    }

    public async Task LoadDraftAsync(DraftInvoiceDto draft)
    {
        if (draft is null)
        {
            _parent.StatusBanner = "Please select a draft from the list first.";
            return;
        }
        try
        {
            CheckoutRequest? req = null;
            try
            {
                req = await _dataService.LoadDraftInvoiceAsync(draft.Id).ConfigureAwait(true);
            }
            catch { }

            if (req != null && req.Lines != null && req.Lines.Count > 0)
            {
                if (req.BillDiscountPct > _parent.BillDiscountPct)
                {
                    _parent.BillDiscountPct = req.BillDiscountPct;
                }
                if (req.CustomerId.HasValue && _parent.Customer == null)
                {
                    var cust = new Customer { Id = req.CustomerId.Value, Name = req.CustomerName ?? "", Phone = req.CustomerPhone };
                    _parent.AttachCustomer(cust);
                }

                foreach (var l in req.Lines)
                {
                    string medName = !string.IsNullOrWhiteSpace(l.MedicineName) ? l.MedicineName : ("Item #" + l.MedicineId);
                    if (string.IsNullOrWhiteSpace(l.MedicineName) && l.MedicineId > 0)
                    {
                        try
                        {
                            var med = await _meds.GetByIdAsync(l.MedicineId).ConfigureAwait(true);
                            if (med != null) medName = med.Name;
                        }
                        catch { }
                    }

                    var existing = _parent.Lines.FirstOrDefault(x => x.MedicineId == l.MedicineId && x.BatchId == l.BatchId && x.UnitPrice == l.UnitPrice && x.IsManualItem == l.IsManualItem);
                    if (existing != null)
                    {
                        existing.Quantity += l.Quantity;
                    }
                    else
                    {
                        _parent.Lines.Add(new CartLineDto
                        {
                            MedicineId = l.MedicineId,
                            MedicineName = medName,
                            BatchId = l.BatchId,
                            BatchNo = l.BatchNo ?? "DRAFT",
                            Quantity = l.Quantity,
                            UnitPrice = l.UnitPrice,
                            DiscountPct = l.DiscountPct,
                            TaxRatePct = l.TaxRatePct,
                            IsManualItem = l.IsManualItem
                        });
                    }
                }

                _parent.Recompute();
                
                // Remove from DB since it's loaded
                await _dataService.DeleteDraftInvoiceAsync(draft.Id).ConfigureAwait(true);
                await RefreshDraftsAsync().ConfigureAwait(true);

                _parent.StatusBanner = $"Draft '{draft.InvoiceNo}' added to active cart ({req.Lines.Count} line(s)).";
                return;
            }

            // Fallback: Check HeldBills table
            var heldRecord = await _parent.HeldRepository.GetByIdAsync(draft.Id).ConfigureAwait(true);
            if (heldRecord != null && !string.IsNullOrEmpty(heldRecord.CartJson))
            {
                var cart = System.Text.Json.JsonSerializer.Deserialize<CartDto>(heldRecord.CartJson);
                if (cart != null && cart.Lines != null)
                {
                    if (cart.BillDiscountPct > _parent.BillDiscountPct)
                    {
                        _parent.BillDiscountPct = cart.BillDiscountPct;
                    }
                    if (cart.CustomerId.HasValue && _parent.Customer == null)
                    {
                        var cust = new Customer { Id = cart.CustomerId.Value, Name = cart.CustomerName ?? "", Phone = cart.CustomerPhone };
                        _parent.AttachCustomer(cust);
                    }

                    foreach (var l in cart.Lines)
                    {
                        var existing = _parent.Lines.FirstOrDefault(x => x.MedicineId == l.MedicineId && x.BatchId == l.BatchId && x.UnitPrice == l.UnitPrice && x.IsManualItem == l.IsManualItem);
                        if (existing != null)
                        {
                            existing.Quantity += l.Quantity;
                        }
                        else
                        {
                            _parent.Lines.Add(l);
                        }
                    }

                    _parent.Recompute();
                    await _parent.HeldRepository.DeleteAsync(draft.Id).ConfigureAwait(true);
                    await RefreshDraftsAsync().ConfigureAwait(true);
                    _parent.StatusBanner = $"Loaded held draft '{draft.InvoiceNo}' into active cart.";
                    return;
                }
            }

            _parent.StatusBanner = "Could not load selected draft.";
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to load draft invoice: " + ex.Message;
        }
    }

    // =========================================================================
    //  FEATURE 5: Supplier Accounts Payable
    // =========================================================================
    [ObservableProperty] private bool _isSuppliersDrawerOpen;
    [ObservableProperty] private SupplierDto? _selectedSupplier;
    [ObservableProperty] private decimal _supplierPaymentAmount;
    [ObservableProperty] private string? _supplierPaymentNotes;
    [ObservableProperty] private string _supplierTransactionType = "PAYMENT";
    public string[] SupplierTransactionTypes { get; } = { "PAYMENT", "PURCHASE" };
    public ObservableCollection<SupplierDto> SuppliersList { get; }
    public ObservableCollection<SupplierTransactionDto> SelectedSupplierTransactions { get; }

    public decimal DisplayPayableBalance
    {
        get
        {
            if (SelectedSupplier is null) return 0m;
            if (SupplierTransactionType == "PAYMENT")
                return SelectedSupplier.CurrentBalance - SupplierPaymentAmount;
            else
                return SelectedSupplier.CurrentBalance + SupplierPaymentAmount;
        }
    }

    partial void OnSelectedSupplierChanged(SupplierDto? value)
    {
        _ = RefreshSupplierTransactionsAsync();
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    partial void OnSupplierPaymentAmountChanged(decimal value)
    {
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    partial void OnSupplierTransactionTypeChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    public async Task RefreshSupplierTransactionsAsync()
    {
        if (SelectedSupplier is null)
        {
            SelectedSupplierTransactions.Clear();
            return;
        }

        try
        {
            var list = await _dataService.GetSupplierTransactionsAsync(SelectedSupplier.SupplierId).ConfigureAwait(true);
            SelectedSupplierTransactions.Clear();
            foreach (var t in list) SelectedSupplierTransactions.Add(t);
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to load supplier ledger transactions: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task OpenSuppliersDrawerAsync()
    {
        IsSuppliersDrawerOpen = true;
        await RefreshSuppliersAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public void CloseSuppliersDrawer() => IsSuppliersDrawerOpen = false;

    public async Task RefreshSuppliersAsync()
    {
        var list = await _dataService.GetAllSuppliersAsync().ConfigureAwait(true);
        SuppliersList.Clear();
        foreach (var s in list) SuppliersList.Add(s);
    }

    [RelayCommand]
    public async Task ProcessSupplierPaymentAsync()
    {
        if (SelectedSupplier is null || SupplierPaymentAmount <= 0)
        {
            _parent.StatusBanner = "Select a supplier and enter a valid payment amount.";
            return;
        }

        try
        {
            var selectedId = SelectedSupplier.SupplierId;
            await _dataService.ProcessSupplierPaymentAsync(selectedId, SupplierPaymentAmount, SupplierPaymentNotes, SupplierTransactionType).ConfigureAwait(true);
            _parent.StatusBanner = $"{SupplierTransactionType} of Rs. {SupplierPaymentAmount:F2} processed for {SelectedSupplier.SupplierName}.";
            SupplierPaymentAmount = 0m;
            SupplierPaymentNotes = string.Empty;
            await RefreshSuppliersAsync().ConfigureAwait(true);
            SelectedSupplier = SuppliersList.FirstOrDefault(s => s.SupplierId == selectedId);
            await RefreshSupplierTransactionsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to process supplier payment: " + ex.Message;
        }
    }

    // =========================================================================
    //  FEATURE 6: Purchase Returns
    // =========================================================================
    [ObservableProperty] private bool _isPurchaseReturnModalOpen;
    [ObservableProperty] private BatchForReturnDto? _returnSelectedBatch;
    [ObservableProperty] private SupplierDto? _returnSelectedSupplier;
    [ObservableProperty] private int _returnUnits = 1;
    [ObservableProperty] private decimal _returnCreditAmount;
    public ObservableCollection<BatchForReturnDto> BatchesForReturn { get; } = new();

    [RelayCommand]
    public async Task OpenPurchaseReturnModalAsync()
    {
        IsPurchaseReturnModalOpen = true;
        ReturnUnits = 1;
        ReturnCreditAmount = 0m;
        ReturnSelectedBatch = null;
        ReturnSelectedSupplier = null;
        BatchesForReturn.Clear();
        await RefreshSuppliersAsync().ConfigureAwait(true);
        
        try
        {
            var list = await _dataService.GetBatchesForReturnAsync().ConfigureAwait(true);
            foreach (var b in list)
            {
                BatchesForReturn.Add(b);
            }

            // Pre-select if we have a selected line in the parent cart!
            if (_parent.SelectedLine is not null && !_parent.SelectedLine.IsManualItem)
            {
                var match = BatchesForReturn.FirstOrDefault(b => b.MedicineId == _parent.SelectedLine.MedicineId);
                if (match is not null)
                {
                    ReturnSelectedBatch = match;
                }
            }
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Failed to load batches for return: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task ProcessPurchaseReturnAsync()
    {
        if (ReturnSelectedBatch is null || ReturnSelectedSupplier is null || ReturnUnits <= 0 || ReturnCreditAmount <= 0)
        {
            _parent.StatusBanner = "Please populate all purchase return fields correctly.";
            return;
        }

        try
        {
            await _dataService.ProcessPurchaseReturnAsync(ReturnSelectedBatch.Id, ReturnSelectedSupplier.SupplierId, ReturnUnits, ReturnCreditAmount).ConfigureAwait(true);
            _parent.StatusBanner = $"Returned {ReturnUnits} units from Batch {ReturnSelectedBatch.BatchNo}. Credit note processed.";
            IsPurchaseReturnModalOpen = false;
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Purchase return failed: " + ex.Message;
        }
    }

    [RelayCommand]
    public void CancelPurchaseReturn() => IsPurchaseReturnModalOpen = false;

    // =========================================================================
    //  FEATURE 7: Store Expenses Ledger
    // =========================================================================
    [ObservableProperty] private bool _isExpenseModalOpen;
    [ObservableProperty] private string _expenseCategory = "Tea";
    [ObservableProperty] private decimal _expenseAmount;
    [ObservableProperty] private string? _expenseDescription;
    public ObservableCollection<ExpenseDto> RecentExpenses { get; }

    [RelayCommand]
    public async Task OpenExpenseModalAsync()
    {
        ExpenseCategory = "Tea";
        ExpenseAmount = 0m;
        ExpenseDescription = string.Empty;
        IsExpenseModalOpen = true;
        await RefreshExpensesAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task SaveExpenseAsync()
    {
        if (string.IsNullOrWhiteSpace(ExpenseCategory) || ExpenseAmount <= 0)
        {
            _parent.StatusBanner = "Category and positive amount are required.";
            return;
        }

        try
        {
            await _dataService.LogExpenseAsync(ExpenseCategory.Trim(), ExpenseAmount, ExpenseDescription).ConfigureAwait(true);
            _parent.StatusBanner = $"Expense category '{ExpenseCategory}' logged for Rs. {ExpenseAmount:F2}.";
            
            // Clear inputs for next expense
            ExpenseCategory = "Tea";
            ExpenseAmount = 0m;
            ExpenseDescription = string.Empty;
            
            // Refresh list in real-time
            await RefreshExpensesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _parent.StatusBanner = "Expense logging failed: " + ex.Message;
        }
    }

    [RelayCommand]
    public void CancelExpense() => IsExpenseModalOpen = false;

    public async Task RefreshExpensesAsync()
    {
        var list = await _dataService.GetRecentExpensesAsync().ConfigureAwait(true);
        RecentExpenses.Clear();
        foreach (var e in list) RecentExpenses.Add(e);
    }

    // =========================================================================
    //  FEATURE 8: Barcode Label Printer (Alt + F3)
    // =========================================================================
    [ObservableProperty] private int _printCopies = 1;

    [RelayCommand]
    public Task PrintBarcodeLabelAsync()
    {
        if (_parent.SelectedLine is null || _parent.SelectedLine.IsManualItem)
        {
            _parent.StatusBanner = "Please select a standard medicine line in the cart first.";
            return Task.CompletedTask;
        }

        var line = _parent.SelectedLine;
        if (string.IsNullOrWhiteSpace(line.Barcode))
        {
            _parent.StatusBanner = "The selected medicine does not have a barcode registered.";
            return Task.CompletedTask;
        }

        int copies = PrintCopies;
        return Task.Run(() =>
        {
            try
            {
                using var pd = new PrintDocument();
                pd.DefaultPageSettings.PaperSize = new PaperSize("CustomLabel", 197, 98);
                pd.DefaultPageSettings.Margins = new Margins(10, 10, 10, 10);
                
                pd.PrintPage += (sender, ev) =>
                {
                    var g = ev.Graphics;
                    if (g is null) return;

                    // Title
                    using var fontName = new Font("Arial", 8, FontStyle.Bold);
                    g.DrawString(line.MedicineName.Length > 25 ? line.MedicineName.Substring(0, 22) + "..." : line.MedicineName, fontName, Brushes.Black, 5, 5);

                    // Simple Barcode Generator Rendering (Code 128 simulator using lines)
                    float startX = 15;
                    float startY = 22;
                    float barcodeHeight = 35;
                    
                    var pattern = GenerateCode128Pattern(line.Barcode);
                    for (int i = 0; i < pattern.Length; i++)
                    {
                        float width = pattern[i] == '1' ? 1.5f : 0.8f;
                        if (i % 2 == 0) // alternating lines & spaces
                        {
                            g.FillRectangle(Brushes.Black, startX, startY, width, barcodeHeight);
                        }
                        startX += width + 1f;
                    }

                    // Text representation
                    using var fontCode = new Font("Courier New", 7, FontStyle.Regular);
                    g.DrawString(line.Barcode, fontCode, Brushes.Black, 25, 60);

                    // Price tag
                    using var fontPrice = new Font("Arial", 8, FontStyle.Bold);
                    g.DrawString($"Rs. {line.UnitPrice:F2}", fontPrice, Brushes.Black, 110, 68);

                    copies--;
                    ev.HasMorePages = copies > 0;
                };

                pd.Print();
                _parent.StatusBanner = $"Spooled {PrintCopies} barcode label(s) for {line.MedicineName}.";
            }
            catch (Exception ex)
            {
                _parent.StatusBanner = "Failed to print label: " + ex.Message;
            }
        });
    }

    private string GenerateCode128Pattern(string barcode)
    {
        var h = Math.Abs(barcode.GetHashCode()).ToString();
        var pat = "";
        foreach (var c in h)
        {
            int val = c - '0';
            pat += val % 2 == 0 ? "10" : "110";
        }
        while (pat.Length < 40) pat += "10110";
        return pat.Substring(0, Math.Min(pat.Length, 60));
    }

    // =========================================================================
    //  FEATURE 9: Shortage Demand List
    // =========================================================================
    [ObservableProperty] private bool _isShortageDrawerOpen;
    public ObservableCollection<ShortageDemandDto> ShortageDemands { get; }

    [RelayCommand]
    public async Task OpenShortageDrawerAsync()
    {
        IsShortageDrawerOpen = true;
        await RefreshShortageDemandsAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public void CloseShortageDrawer() => IsShortageDrawerOpen = false;

    public async Task RefreshShortageDemandsAsync()
    {
        var list = await _dataService.GetShortageDemandReportAsync().ConfigureAwait(true);
        ShortageDemands.Clear();
        foreach (var d in list) ShortageDemands.Add(d);
    }
}
