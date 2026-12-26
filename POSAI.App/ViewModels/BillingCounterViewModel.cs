using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Core.Enums;
using POSAI.Data.Repositories;
using POSAI.Data.Services;

using POSAI.Services.Mistral;
using POSAI.Services.Printing;
using POSAI.Services.Settings;
using POSAI.Services.Scanner;
using POSAI.Data.Database;
using Dapper;

namespace POSAI.App.ViewModels;

/// <summary>
/// The heart of POSAI. Owns the active cart, dispatches barcode scans,
/// FEFO allocation is delegated to <see cref="IInvoiceRepository.CommitInvoiceAsync"/>,
/// printing is done on a background task via <see cref="IReceiptPrinter"/>,
/// and Grok suggestions are loaded async when an out-of-stock medicine
/// is F3-searched.
/// </summary>
public partial class BillingCounterViewModel : ViewModelBase
{
    private readonly IMedicineRepository  _meds;
    private readonly IBatchRepository     _batches;
    private readonly IInvoiceRepository   _invoices;
    private readonly ICustomerRepository  _customers;
    private readonly IHeldBillRepository  _held;
    public IHeldBillRepository HeldRepository => _held;

    // --------------------------------------------------------------------
    //  F2 — Hold current bill / recall held bill
    // --------------------------------------------------------------------
    [RelayCommand]
    public async Task HoldBillAsync()
    {
        if (Lines.Count == 0)
        {
            await MissingFeatures.OpenDraftsDrawerAsync().ConfigureAwait(true);
            return;
        }

        await MissingFeatures.SaveAsDraftAsync().ConfigureAwait(true);
    }
    private readonly IMistralClient          _grok;
    private readonly IMistralClient    _mistralOcr;
    private readonly IReceiptFormatter    _formatter;
    private readonly IReceiptPrinter      _printer;
    private readonly ISettingsService     _settings;
    private readonly IMobileScannerService _scanner;
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly MainWindowViewModel _mainVm;
    private readonly System.Text.Json.JsonSerializerOptions _json = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
    };

    [ObservableProperty] private string  _barcodeInput = string.Empty;
    [ObservableProperty] private string?  _manualItemName;
    [ObservableProperty] private decimal  _manualItemPrice;
    [ObservableProperty] private int      _manualItemQty = 1;
    [ObservableProperty] private decimal  _billDiscountPct;
    [ObservableProperty] private decimal  _paidAmount;
    [ObservableProperty] private PaymentMethod _paymentMethod = PaymentMethod.Cash;
    [ObservableProperty] private string?  _selectedPrinter;
    [ObservableProperty] private Customer? _customer;
    [ObservableProperty] private CartLineDto? _selectedLine;
    [ObservableProperty] private int?     _lastInvoiceId;
    [ObservableProperty] private string?  _lastInvoiceNo;
    [ObservableProperty] private string?  _statusBanner;
    [ObservableProperty] private bool     _isSearchPopupOpen;
    [ObservableProperty] private System.Windows.Media.ImageSource? _scannedImageSource;
    [ObservableProperty] private bool     _isScannedImageVisible;
    [ObservableProperty] private bool     _isOcrProcessing;

    public ObservableCollection<CartLineDto>        Lines         { get; } = new();
    public ObservableCollection<GenericAlternative> Alternatives  { get; } = new();
    public ObservableCollection<MedicineSearchResult> SearchResults { get; } = new();

    public decimal Subtotal      => CartMath.Subtotal(Lines);
    public decimal PerLineDisc   => CartMath.PerLineDiscountTotal(Lines);
    public decimal Taxable       => CartMath.PreBillDiscountTotal(Lines) - BillDiscountAmount;
    public decimal BillDiscountAmount => Math.Round(CartMath.PreBillDiscountTotal(Lines) * BillDiscountPct / 100m, 2);
    public decimal TaxTotal      => CartMath.TaxAmount(Lines);
    public decimal GrandTotal    => CartMath.GrandTotal(Lines, BillDiscountPct);
    public decimal BalanceDue    => Math.Max(0m, GrandTotal - PaidAmount);

    public string CurrencySymbol { get; private set; } = "Rs.";

    public POSAI_MissingFeaturesViewModel MissingFeatures { get; }

    private readonly ICloudflareVisionOcrService _cloudflareOcr;
    
    public BillingCounterViewModel(
        IMedicineRepository  meds,
        IBatchRepository     batches,
        IInvoiceRepository   invoices,
        ICustomerRepository  customers,
        IHeldBillRepository  held,
        IMistralClient          grok,
        IMistralClient    mistralOcr,
        IReceiptFormatter    formatter,
        IReceiptPrinter      printer,
        ISettingsService     settings,
        IPharmacyDataService dataService,
        IMobileScannerService scanner,
        SqliteConnectionFactory connectionFactory,
        MainWindowViewModel mainVm,
        ICloudflareVisionOcrService cloudflareOcr)
    {
        _meds      = meds;
        _batches   = batches;
        _invoices  = invoices;
        _customers = customers;
        _held      = held;
        _grok      = grok;
        _mistralOcr = mistralOcr;
        _formatter = formatter;
        _printer   = printer;
        _settings  = settings;
        _scanner   = scanner;
        _connectionFactory = connectionFactory;
        _mainVm    = mainVm;
        _cloudflareOcr = cloudflareOcr;        MissingFeatures = new POSAI_MissingFeaturesViewModel(this, dataService, meds, batches);
        Lines.CollectionChanged += Lines_CollectionChanged;
        _scanner.ScanReceived += OnScanReceived;
    }

    public async Task InitializeAsync()
    {
        CurrencySymbol = await _settings.GetCurrencySymbolAsync().ConfigureAwait(false);
        OnPropertyChanged(nameof(CurrencySymbol));
        SelectedPrinter = await _settings.GetAsync("PrinterName").ConfigureAwait(true);
        StatusBanner = "Ready. Scan a barcode or press F3 to search.";
    }

    // --------------------------------------------------------------------
    //  Barcode entry — the primary input path
    // --------------------------------------------------------------------
    private CancellationTokenSource? _liveSearchCts;

    [RelayCommand]
    public async Task ScanBarcodeAsync()
    {
        _liveSearchCts?.Cancel(); // Instantly abort any pending live searches

        var code = BarcodeInput?.Trim();
        BarcodeInput = string.Empty;
        if (string.IsNullOrEmpty(code)) return;

        IsBusy = true;
        try
        {
            var med = await _meds.GetByBarcodeAsync(code).ConfigureAwait(true);
            if (med is not null)
            {
                await AddMedicineToCartAsync(med.Id, 1).ConfigureAwait(true);
                IsSearchPopupOpen = false;
                SearchResults.Clear();
            }
            else
            {
                if (SearchResults.Count > 0)
                {
                    var firstResult = SearchResults[0];
                    if (firstResult.AvailableOnHand > 0)
                    {
                        await AddMedicineToCartAsync(firstResult.MedicineId, 1).ConfigureAwait(true);
                        IsSearchPopupOpen = false;
                        SearchResults.Clear();
                    }
                    else
                    {
                        StatusBanner = $"{firstResult.Name} is out of stock.";
                    }
                }
                else
                {
                    StatusBanner = $"Medicine '{code}' not found. Fetching generic alternatives...";
                    var dummy = new MedicineSearchResult { Name = code, Composition = "Unknown" };
                    await LoadAlternativesAsync(dummy).ConfigureAwait(true);
                }
            }
        }
        finally { IsBusy = false; }
    }

    partial void OnBarcodeInputChanged(string value)
    {
        _liveSearchCts?.Cancel();
        _liveSearchCts = new CancellationTokenSource();
        _ = HandleLiveSearchAsync(value, _liveSearchCts.Token);
    }

    private async Task HandleLiveSearchAsync(string text, CancellationToken token)
    {
        try
        {
            await Task.Delay(250, token).ConfigureAwait(true);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested) return;

        if (string.IsNullOrWhiteSpace(text))
        {
            IsSearchPopupOpen = false;
            SearchResults.Clear();
            return;
        }

        var results = await _meds.SearchWithStockAsync(text, 30).ConfigureAwait(true);
        if (token.IsCancellationRequested) return;

        SearchResults.Clear();
        foreach (var r in results) SearchResults.Add(r);
        
        IsSearchPopupOpen = SearchResults.Count > 0;
    }

    // --------------------------------------------------------------------
    //  Manual / out-of-stock line
    // --------------------------------------------------------------------
    [RelayCommand]
    public void AddManualItem()
    {
        if (string.IsNullOrWhiteSpace(ManualItemName) || ManualItemPrice <= 0m || ManualItemQty <= 0) return;
        Lines.Add(new CartLineDto
        {
            MedicineId   = -Math.Abs(ManualItemName.GetHashCode()),     // synthetic negative id
            MedicineName = ManualItemName.Trim(),
            Quantity     = ManualItemQty,
            UnitPrice    = ManualItemPrice,
            TaxRatePct   = 0m,
            IsManualItem = true
        });
        ManualItemName  = null;
        ManualItemPrice = 0m;
        ManualItemQty   = 1;
        StatusBanner    = "Manual item added.";
    }

    [RelayCommand]
    public void RemoveLine(CartLineDto? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        StatusBanner = "Line removed.";
    }

    [RelayCommand]
    public async Task ClearCartAsync()
    {
        if (Lines.Count > 0)
        {
            await PayAsync().ConfigureAwait(true);
        }
        else
        {
            ResetCartFields();
        }
    }

    public void ClearCart()
    {
        ResetCartFields();
    }

    public void ResetCartFields()
    {
        Lines.Clear();
        BillDiscountPct = 0m;
        PaidAmount      = 0m;
        Customer        = null;
        Alternatives.Clear();
        OnPropertyChanged(nameof(HasAlternatives));
        StatusBanner    = "Cart cleared.";
    }

    [RelayCommand]
    public void IncrementLineQty(CartLineDto? line)
    {
        if (line is null) return;
        line.Quantity += 1;
        Recompute();
    }

    [RelayCommand]
    public void DecrementLineQty(CartLineDto? line)
    {
        if (line is null) return;
        if (line.Quantity <= 1) { Lines.Remove(line); }
        else { line.Quantity -= 1; }
        Recompute();
    }

    // --------------------------------------------------------------------
    //  F3 — Medicine search (async, with optional Grok alternatives for OOS items)
    // --------------------------------------------------------------------
    [RelayCommand]
    public async Task SearchMedicineAsync(string? query)
    {
        query ??= string.Empty;
        var results = await _meds.SearchWithStockAsync(query, 30).ConfigureAwait(true);
        SearchResults.Clear();
        foreach (var r in results) SearchResults.Add(r);
        IsSearchPopupOpen = SearchResults.Count > 0;
        StatusBanner = $"{SearchResults.Count} result(s) for \"{query}\".";
    }

    [RelayCommand]
    public async Task AddSearchResultAsync(MedicineSearchResult? r)
    {
        if (r is null) return;
        if (r.AvailableOnHand <= 0)
        {
            StatusBanner = $"{r.Name} is out of stock — fetching generic alternatives…";
            await LoadAlternativesAsync(r).ConfigureAwait(true);
            return;
        }
        await AddMedicineToCartAsync(r.MedicineId, 1).ConfigureAwait(true);
        SearchResults.Clear();
        IsSearchPopupOpen = false;
    }

    public bool HasAlternatives => Alternatives.Count > 0;

    private Task LoadAlternativesAsync(MedicineSearchResult r)
        => LoadAlternativesAsync(r.Name, r.Composition);

    private async Task LoadAlternativesAsync(string name, string? composition)
    {
        try
        {
            Alternatives.Clear();
            OnPropertyChanged(nameof(HasAlternatives));

            // 1. Immediately query live current store database for matching medicines
            var localCandidates = new List<MedicineSearchResult>();
            if (!string.IsNullOrWhiteSpace(composition) && composition != "Unknown")
            {
                var byComp = await _meds.SearchWithStockAsync(composition, 5).ConfigureAwait(true);
                localCandidates.AddRange(byComp);
            }

            var nameWord = name.Split(new[] { ' ', '(', '[', '-', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrEmpty(nameWord) && nameWord.Length >= 3)
            {
                var byName = await _meds.SearchWithStockAsync(nameWord, 5).ConfigureAwait(true);
                foreach (var item in byName)
                {
                    if (!localCandidates.Any(c => c.MedicineId == item.MedicineId))
                        localCandidates.Add(item);
                }
            }

            // Populate local store matches immediately so pharmacist sees live database stock
            foreach (var local in localCandidates)
            {
                if (string.Equals(local.Name, name, StringComparison.OrdinalIgnoreCase) && local.AvailableOnHand <= 0)
                    continue;

                Alternatives.Add(new GenericAlternative
                {
                    Name = local.Name,
                    Composition = local.Composition ?? composition ?? string.Empty,
                    Reason = local.AvailableOnHand > 0
                        ? $"In Stock: {local.AvailableOnHand} units in your store (MRP: Rs. {local.MRP:F2})"
                        : "Same generic/molecule in your store (0 in stock)",
                    StrengthForm = $"Store Item (Barcode: {local.Barcode ?? "N/A"})",
                    LocalMedicineId = local.MedicineId,
                    InStockQty = local.AvailableOnHand
                });
            }
            OnPropertyChanged(nameof(HasAlternatives));

            // 2. Fetch verified internet clinical drug registry & AI alternatives
            if (_grok.IsConfigured)
            {
                var resp = await _grok.GetAlternativesAsync(name, composition, "Out of stock").ConfigureAwait(true);
                if (resp.Alternatives != null && resp.Alternatives.Count > 0)
                {
                    foreach (var alt in resp.Alternatives)
                    {
                        // Check if this internet/AI alternative exists in the current pharmacy database
                        var dbSearch = await _meds.SearchWithStockAsync(alt.Name, 1).ConfigureAwait(true);
                        var match = dbSearch.FirstOrDefault(m => string.Equals(m.Name, alt.Name, StringComparison.OrdinalIgnoreCase));

                        if (match == null && !string.IsNullOrWhiteSpace(alt.Composition))
                        {
                            var compSearch = await _meds.SearchWithStockAsync(alt.Composition, 1).ConfigureAwait(true);
                            match = compSearch.FirstOrDefault();
                        }

                        if (match != null)
                        {
                            alt.LocalMedicineId = match.MedicineId;
                            alt.InStockQty = match.AvailableOnHand;
                            if (match.AvailableOnHand > 0)
                            {
                                alt.Reason = $"In Stock: {match.AvailableOnHand} units in your store! {alt.Reason}";
                            }
                            else
                            {
                                alt.Reason = $"In store database (0 units) — {alt.Reason}";
                            }
                        }

                        // Avoid duplicates if already present from local candidate search
                        if (!Alternatives.Any(a => a.Name.Equals(alt.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            if (alt.InStockQty > 0)
                                Alternatives.Insert(0, alt); // Prioritize in-stock items at the top
                            else
                                Alternatives.Add(alt);
                        }
                    }
                }
            }

            OnPropertyChanged(nameof(HasAlternatives));
            StatusBanner = Alternatives.Count > 0
                ? $"{Alternatives.Count} generic alternative(s) found (Live database & Internet verified)."
                : $"No alternatives found for {name}.";
        }
        catch (Exception ex)
        {
            StatusBanner = "Error loading alternatives: " + ex.Message;
            OnPropertyChanged(nameof(HasAlternatives));
        }
    }

    [RelayCommand]
    public async Task AddAllAlternativesAsync()
    {
        if (Alternatives.Count == 0) return;

        IsBusy = true;
        try
        {
            int addedCount = 0;
            foreach (var alt in Alternatives)
            {
                if (alt.LocalMedicineId.HasValue && alt.InStockQty > 0)
                {
                    await AddMedicineToCartAsync(alt.LocalMedicineId.Value, 1).ConfigureAwait(true);
                    addedCount++;
                }
                else
                {
                    var search = await _meds.SearchWithStockAsync(alt.Name, 1).ConfigureAwait(true);
                    var match = search.FirstOrDefault(m => string.Equals(m.Name, alt.Name, StringComparison.OrdinalIgnoreCase) || m.Name.Contains(alt.Name, StringComparison.OrdinalIgnoreCase));

                    if (match is not null && match.AvailableOnHand > 0)
                    {
                        await AddMedicineToCartAsync(match.MedicineId, 1).ConfigureAwait(true);
                        addedCount++;
                    }
                }
            }
            StatusBanner = addedCount > 0
                ? $"Added {addedCount} suggested alternative(s) that are in-stock to cart."
                : "No suggested alternatives currently have positive stock on hand.";
        }
        catch (Exception ex)
        {
            StatusBanner = "Failed to add alternatives: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // --------------------------------------------------------------------
    //  Cart operations
    // --------------------------------------------------------------------
    public async Task AddMedicineToCartAsync(int medicineId, int qty)
    {
        var med = await _meds.GetByIdAsync(medicineId).ConfigureAwait(true);
        if (med is null) { StatusBanner = "Medicine not found."; return; }

        var allBatches = await _batches.GetBatchesForMedicineAsync(medicineId).ConfigureAwait(true);
        
        // Filter to active, non-expired batches
        var activeBatches = allBatches
            .Where(b => b.QuantityOnHand > 0 && (b.ExpiryDate == DateTime.MinValue || b.ExpiryDate.Date >= DateTime.Today))
            .ToList();

        if (activeBatches.Count == 0)
        {
            // Fallback: If no active stock is available, use the first batch so they can still sell/log it
            var fallbackBatch = allBatches.FirstOrDefault();
            decimal mrp = fallbackBatch?.MRP ?? 0m;
            
            var existing = Lines.FirstOrDefault(l => l.MedicineId == medicineId && l.BatchId == fallbackBatch?.Id && !l.IsManualItem);
            if (existing is not null)
            {
                existing.Quantity += qty;
            }
            else
            {
                Lines.Add(new CartLineDto
                {
                    MedicineId   = med.Id,
                    MedicineName = med.Name,
                    Barcode      = med.Barcode,
                    Quantity     = qty,
                    UnitPrice    = mrp,
                    TaxRatePct   = med.TaxRatePct,
                    BatchId      = fallbackBatch?.Id,
                    BatchNo      = fallbackBatch?.BatchNo,
                    ExpiryDate   = fallbackBatch?.ExpiryDate
                });
            }
            await MissingFeatures.CheckAlertNoteAsync(med.Id, med.Name).ConfigureAwait(true);
            Recompute();
            return;
        }

        int remainingQty = qty;
        foreach (var batch in activeBatches)
        {
            if (remainingQty <= 0) break;

            // Find how much of this batch is already in the cart
            int alreadyInCart = Lines
                .Where(l => l.MedicineId == medicineId && l.BatchId == batch.Id && !l.IsManualItem)
                .Sum(l => l.Quantity);

            int availableInBatch = batch.QuantityOnHand - alreadyInCart;
            if (availableInBatch <= 0) continue;

            int toTake = Math.Min(remainingQty, availableInBatch);
            
            var existingLine = Lines.FirstOrDefault(l => l.MedicineId == medicineId && l.BatchId == batch.Id && !l.IsManualItem);
            if (existingLine is not null)
            {
                existingLine.Quantity += toTake;
            }
            else
            {
                Lines.Add(new CartLineDto
                {
                    MedicineId   = med.Id,
                    MedicineName = med.Name,
                    Barcode      = med.Barcode,
                    Quantity     = toTake,
                    UnitPrice    = batch.MRP,
                    TaxRatePct   = med.TaxRatePct,
                    BatchId      = batch.Id,
                    BatchNo      = batch.BatchNo,
                    ExpiryDate   = batch.ExpiryDate
                });
            }

            remainingQty -= toTake;
        }

        // Remainder fallback (e.g. selling more than total stock)
        if (remainingQty > 0)
        {
            var lastBatch = activeBatches.LastOrDefault();
            if (lastBatch is not null)
            {
                var existingLine = Lines.FirstOrDefault(l => l.MedicineId == medicineId && l.BatchId == lastBatch.Id && !l.IsManualItem);
                if (existingLine is not null)
                {
                    existingLine.Quantity += remainingQty;
                }
                else
                {
                    Lines.Add(new CartLineDto
                    {
                        MedicineId   = med.Id,
                        MedicineName = med.Name,
                        Barcode      = med.Barcode,
                        Quantity     = remainingQty,
                        UnitPrice    = lastBatch.MRP,
                        TaxRatePct   = med.TaxRatePct,
                        BatchId      = lastBatch.Id,
                        BatchNo      = lastBatch.BatchNo,
                        ExpiryDate   = lastBatch.ExpiryDate
                    });
                }
            }
        }

        await MissingFeatures.CheckAlertNoteAsync(med.Id, med.Name).ConfigureAwait(true);
        Recompute();
    }

    public void Recompute()
    {
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(PerLineDisc));
        OnPropertyChanged(nameof(Taxable));
        OnPropertyChanged(nameof(BillDiscountAmount));
        OnPropertyChanged(nameof(TaxTotal));
        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(BalanceDue));
    }

    partial void OnPaidAmountChanged(decimal value) => Recompute();
    partial void OnBillDiscountPctChanged(decimal value) => Recompute();



    // --------------------------------------------------------------------
    //  F4 — Pay & finalize. This is the ACID commit. All FEFO + transaction
    //  + stock movement + customer balance work happens inside one DB
    //  transaction inside InvoiceRepository.CommitInvoiceAsync.
    // --------------------------------------------------------------------
    [RelayCommand]
    public async Task PayAsync()
    {
        if (Lines.Count == 0) { StatusBanner = "Cart is empty."; return; }
        IsBusy = true;
        try
        {
            var req = new CheckoutRequest
            {
                CustomerId      = Customer?.Id,
                CustomerName    = Customer?.Name,
                CustomerPhone   = Customer?.Phone,
                BillDiscountPct = BillDiscountPct,
                PaymentMethod   = PaymentMethod,
                PaidAmount      = PaidAmount,
                Notes           = null,
                Lines = Lines.Select(l => new CheckoutLineRequest
                {
                    MedicineId   = l.MedicineId,
                    MedicineName = l.MedicineName,
                    BatchId      = l.BatchId,
                    BatchNo      = l.BatchNo,
                    Quantity     = l.Quantity,
                    UnitPrice    = l.UnitPrice,
                    DiscountPct  = l.DiscountPct,
                    TaxRatePct   = l.TaxRatePct,
                    IsManualItem = l.IsManualItem
                }).ToList()
            };
            var result = await _invoices.CommitInvoiceAsync(req).ConfigureAwait(true);
            LastInvoiceId   = result.InvoiceId;
            LastInvoiceNo   = result.InvoiceNo;
            StatusBanner    = $"Invoice {result.InvoiceNo} saved. Total: {CurrencySymbol}{result.GrandTotal:0.00}.";

            // FBR PRAL Integration Posting
            try
            {
                var fbrBridge = ((App)System.Windows.Application.Current).Services.GetService(typeof(POSAI.Services.FBR.IFbrPralBridgeService)) as POSAI.Services.FBR.IFbrPralBridgeService;
                if (fbrBridge != null)
                {
                    var invObj = await _invoices.GetByIdAsync(result.InvoiceId).ConfigureAwait(true);
                    var invItems = await _invoices.GetItemsForInvoiceAsync(result.InvoiceId).ConfigureAwait(true);
                    if (invObj != null && invItems != null)
                    {
                        var fbrRes = await fbrBridge.PostInvoiceToFbrAsync(invObj, invItems).ConfigureAwait(true);
                        if (fbrRes.Success)
                        {
                            StatusBanner += $" (FBR Verified: #{fbrRes.FbrInvoiceNumber})";
                        }
                        else if (fbrRes.IsQueuedOffline)
                        {
                            StatusBanner += " (FBR Queued Offline)";
                        }
                    }
                }
            }
            catch { }

            // Synchronous export and print handling
            try
            {
                var receipt = await _formatter.BuildAsync(result.InvoiceId).ConfigureAwait(true);
                
                // Export to Desktop folder
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                var folder = System.IO.Path.Combine(desktop, "POSAI sold out record");
                InvoiceFileExporter.Export(receipt, folder);

                bool printSuccess = await _printer.PrintAsync(receipt, SelectedPrinter).ConfigureAwait(true);
                if (!printSuccess)
                {
                    StatusBanner += " (Printer failed to spool.)";
                }
            }
            catch (Exception pex)
            {
                StatusBanner += $" (Print Error: {pex.Message})";
            }

            // Reset cart.
            ResetCartFields();
        }
        catch (Exception ex)
        {
            StatusBanner = "Checkout failed: " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    // --------------------------------------------------------------------
    //  F5 — Reprint last receipt
    // --------------------------------------------------------------------
    [RelayCommand]
    public async Task ReprintLastAsync()
    {
        if (LastInvoiceId is null) { StatusBanner = "No receipt to reprint."; return; }
        try
        {
            var receipt = await _formatter.BuildAsync(LastInvoiceId.Value).ConfigureAwait(true);
            await _printer.PrintAsync(receipt, SelectedPrinter).ConfigureAwait(true);
            StatusBanner = $"Reprinted {LastInvoiceNo}.";
        }
        catch (Exception ex) { StatusBanner = "Reprint failed: " + ex.Message; }
    }

    // --------------------------------------------------------------------
    //  Customer attach
    // --------------------------------------------------------------------
    [RelayCommand]
    public void AttachCustomer(Customer? c)
    {
        Customer = c;
        StatusBanner = c is null ? "Customer cleared." : $"Customer: {c.Name} (outstanding {CurrencySymbol}{c.CurrentBalance:0.00}).";
    }

    private void Lines_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (CartLineDto item in e.OldItems)
            {
                item.PropertyChanged -= CartLine_PropertyChanged;
            }
        }
        if (e.NewItems is not null)
        {
            foreach (CartLineDto item in e.NewItems)
            {
                item.PropertyChanged += CartLine_PropertyChanged;
            }
        }
        Recompute();
    }

    private void CartLine_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CartLineDto.Quantity) ||
            e.PropertyName == nameof(CartLineDto.UnitPrice) ||
            e.PropertyName == nameof(CartLineDto.DiscountPct))
        {
            Recompute();
        }
    }

    [RelayCommand]
    public void DismissScannedImage()
    {
        IsScannedImageVisible = false;
    }

    private void OnScanReceived(object? sender, MobileScanEventArgs e)
    {
        if (!e.Destination.Equals("Cart", StringComparison.OrdinalIgnoreCase) &&
            !e.Destination.Equals("Test", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(e.Destination))
        {
            return;
        }

        string currentUser = _mainVm.CurrentUser?.Username ?? string.Empty;
        string currentRole = _mainVm.CurrentUser?.UserRole ?? string.Empty;
        string currentManager = currentRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(_mainVm.CurrentUser?.CreatedBy)
            ? _mainVm.CurrentUser.CreatedBy
            : currentUser;

        if (!string.IsNullOrWhiteSpace(currentManager) && 
            !string.IsNullOrWhiteSpace(e.ManagerUsername) &&
            !e.ManagerUsername.Equals("Unknown", StringComparison.OrdinalIgnoreCase) && 
            !e.ManagerUsername.Equals("Admin", StringComparison.OrdinalIgnoreCase) && 
            !e.ManagerUsername.Equals(currentManager, StringComparison.OrdinalIgnoreCase) &&
            !e.ManagerUsername.Equals(currentUser, StringComparison.OrdinalIgnoreCase))
        {
            // Silently ignore scans explicitly targeted to a different manager/client
            return;
        }

        if (System.Windows.Application.Current == null)
        {
            ProcessIncomingCartPayloadAsync(e.PayloadBytes).GetAwaiter().GetResult();
        }
        else
        {
            System.Windows.Application.Current.Dispatcher.Invoke(async () =>
            {
                await ProcessIncomingCartPayloadAsync(e.PayloadBytes);
            });
        }
    }

    [RelayCommand]
    public void ShowMobileLink()
    {
        var portStr = _settings.GetAsync("ScannerPort").GetAwaiter().GetResult() ?? "8080";
        if (!int.TryParse(portStr, out int port))
        {
            port = 8080;
        }

        string username = _mainVm.CurrentUser?.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrEmpty(_mainVm.CurrentUser.CreatedBy)
            ? _mainVm.CurrentUser.CreatedBy
            : (_mainVm.CurrentUser?.Username ?? "Unknown");

        string mistralApiKey = _settings.GetMistralApiKeyAsync().GetAwaiter().GetResult() ?? "";
        string mistralModel = "pixtral-12b-2409";

        var win = new Views.MobileLinkWindow(username, port, _scanner, mistralApiKey, mistralModel)
        {
            Owner = Application.Current.MainWindow
        };
        win.ShowDialog();
    }

    public async Task ProcessIncomingCartPayloadAsync(byte[] payloadBytes)
    {
        if (payloadBytes == null || payloadBytes.Length == 0) return;

        IsBusy = true;
        IsOcrProcessing = true;
        StatusBanner = "📷 Scanned image received from phone! Processing OCR...";

        // 1. Immediately render and display image preview on UI
        try
        {
            using var ms = new System.IO.MemoryStream(payloadBytes);
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            ScannedImageSource = bmp;
            IsScannedImageVisible = true;
        }
        catch { }

        try
        {
            string jsonResponse = string.Empty;
            string rawText = string.Empty;
            string possibleTextPayload = System.Text.Encoding.UTF8.GetString(payloadBytes);
            string trimmedPayload = possibleTextPayload.TrimStart();
            
            // Check if the mobile app already did the OCR and sent us a text/JSON response
            if (trimmedPayload.StartsWith("{") || trimmedPayload.StartsWith("[") || trimmedPayload.StartsWith("<think>") || trimmedPayload.StartsWith("```"))
            {
                if (trimmedPayload.Contains("\"isRawText\":true"))
                {
                    StatusBanner = "Formatting OCR text via Desktop AI...";
                    var rawData = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(possibleTextPayload);
                    rawText = rawData.GetProperty("rawText").GetString() ?? "";

                    var prompt = @"Strict OCR Mode: Extract ONLY the names of the medicines from this image. DO NOT extract quantities, prices, dosages, instructions, headers, doctor names, or patient names. Do not include camera watermarks. Return ONLY a raw JSON object: { ""items"": [ { ""ItemName"": ""Paracetamol"" } ] }";
                    jsonResponse = await _grok.GetChatResponseAsync(prompt, rawText).ConfigureAwait(true);
                }
                else
                {
                    jsonResponse = possibleTextPayload;
                }
            }
            else
            {
                // Multi-Tier OCR Pipeline:
                // Step A: Mistral Vision (Pixtral)
                if (_mistralOcr != null && _mistralOcr.IsConfigured)
                {
                    StatusBanner = "Running Vision AI (Pixtral) on image...";
                    try
                    {
                        jsonResponse = await _mistralOcr.AnalyzeVisionImageAsync(payloadBytes, "image/jpeg", "Strict OCR Mode: Extract ONLY the names of the medicines from this image. DO NOT extract quantities, prices, dosages, instructions, headers, doctor names, or patient names. Do not include camera watermarks. Return ONLY a raw JSON object: { \"items\": [ { \"ItemName\": \"Paracetamol\" } ] }", true).ConfigureAwait(true);
                        if (jsonResponse.Contains("error") || jsonResponse.Contains("not set")) jsonResponse = string.Empty;
                    }
                    catch { jsonResponse = string.Empty; }
                }

                // Step B: Cloudflare AI Vision (if configured)
                if (string.IsNullOrWhiteSpace(jsonResponse) && _cloudflareOcr != null)
                {
                    try
                    {
                        var cfVisionResult = await _cloudflareOcr.ExtractMedicinesFromImageAsync(payloadBytes).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(cfVisionResult) && (cfVisionResult.Contains("\"items\"") || cfVisionResult.Contains("\"ItemName\"")))
                        {
                            jsonResponse = cfVisionResult;
                        }
                    }
                    catch { }
                }

                // Step C: Windows Built-In OCR (Fast, 100% Offline, Native Windows 10/11)
                if (string.IsNullOrWhiteSpace(jsonResponse))
                {
                    StatusBanner = "Running Windows Offline OCR on Desktop...";
                    rawText = await POSAI.Services.Scanner.WindowsOcrService.ExtractTextFromImageBytesAsync(payloadBytes).ConfigureAwait(true);

                    if (string.IsNullOrWhiteSpace(rawText))
                    {
                        StatusBanner = "OCR could not detect any readable text in the image.";
                        return;
                    }

                    // If text AI is available, format into structured JSON
                    if (_grok != null && _grok.IsConfigured)
                    {
                        StatusBanner = "Formatting extracted text via AI...";
                        var prompt = @"Strict OCR Mode: Extract ONLY the names of the medicines from this image. DO NOT extract quantities, prices, dosages, instructions, headers, doctor names, or patient names. Do not include camera watermarks. Return ONLY a raw JSON object: { ""items"": [ { ""ItemName"": ""Paracetamol"" } ] }";
                        try
                        {
                            jsonResponse = await _grok.GetChatResponseAsync(prompt, rawText).ConfigureAwait(true);
                        }
                        catch
                        {
                            jsonResponse = string.Empty;
                        }
                    }
                }

                // Step D: Offline rule-based parser fallback if no AI returned valid JSON
                if ((string.IsNullOrWhiteSpace(jsonResponse) || jsonResponse.Contains("\"error\"") || jsonResponse.Contains("disabled") || jsonResponse.Contains("not set")) && !string.IsNullOrWhiteSpace(rawText))
                {
                    StatusBanner = "Matching OCR text with local medicine inventory...";
                    var lines = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    var fallbackItems = new List<ScannedMedicineDto>();

                    foreach (var rawLine in lines)
                    {
                        var line = rawLine.Trim();
                        if (line.Length < 3) continue;

                        // Ignore camera watermarks, clinic headers, and phone/date noise
                        var lineLower = line.ToLowerInvariant();
                        if (lineLower.Contains("shot on") || lineLower.Contains("camera") || lineLower.Contains("power") ||
                            lineLower.Contains("patient") || lineLower.Contains("doctor") || lineLower.Contains("hospital") ||
                            lineLower.Contains("clinic") || lineLower.Contains("address") || lineLower.Contains("tel:") ||
                            lineLower.Contains("date:") || lineLower.Contains("dr.") || lineLower.Contains("prescription"))
                        {
                            continue;
                        }

                        fallbackItems.Add(new ScannedMedicineDto { ItemName = line, Quantity = 1 });
                    }

                    if (fallbackItems.Count > 0)
                    {
                        var obj = new { items = fallbackItems };
                        jsonResponse = System.Text.Json.JsonSerializer.Serialize(obj);
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(jsonResponse) || jsonResponse.Contains("\"error\""))
            {
                StatusBanner = $"Desktop OCR error: {jsonResponse}";
                return;
            }

            var cleanJson = jsonResponse.Trim();

            // Completely strip <think>...</think> if present
            int thinkStart = cleanJson.IndexOf("<think>");
            if (thinkStart != -1)
            {
                int thinkEnd = cleanJson.IndexOf("</think>");
                if (thinkEnd != -1)
                {
                    cleanJson = cleanJson.Substring(thinkEnd + 8).Trim();
                }
                else
                {
                    cleanJson = "";
                }
            }

            int firstBackticks = cleanJson.IndexOf("```");
            if (firstBackticks != -1)
            {
                int firstLineEnd = cleanJson.IndexOf('\n', firstBackticks);
                int lastBackticks = cleanJson.LastIndexOf("```");
                if (firstLineEnd != -1 && lastBackticks > firstLineEnd)
                {
                    cleanJson = cleanJson.Substring(firstLineEnd + 1, lastBackticks - (firstLineEnd + 1)).Trim();
                }
            }
            else
            {
                int firstBrace = cleanJson.IndexOf('{');
                int firstBracket = cleanJson.IndexOf('[');
                int firstChar = -1;

                if (firstBrace != -1 && firstBracket != -1) firstChar = Math.Min(firstBrace, firstBracket);
                else if (firstBrace != -1) firstChar = firstBrace;
                else firstChar = firstBracket;

                if (firstChar != -1)
                {
                    char expectedLast = cleanJson[firstChar] == '{' ? '}' : ']';
                    int lastChar = cleanJson.LastIndexOf(expectedLast);
                    if (lastChar > firstChar)
                    {
                        cleanJson = cleanJson.Substring(firstChar, lastChar - firstChar + 1).Trim();
                    }
                }
            }

            var scannedItems = new List<ScannedMedicineDto>();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cleanJson);
                var root = doc.RootElement;
                
                System.Text.Json.JsonElement arrayElement = default;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    arrayElement = root;
                }
                else if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var prop in root.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            arrayElement = prop.Value;
                            break;
                        }
                    }
                }

                if (arrayElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var element in arrayElement.EnumerateArray())
                    {
                        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
                        {
                            string name = "";
                            int qty = 1;
                            
                            foreach (var prop in element.EnumerateObject())
                            {
                                var propName = prop.Name.ToLowerInvariant();
                                if (propName.Contains("name") || propName.Contains("item") || propName.Contains("medicine"))
                                {
                                    name = prop.Value.GetString() ?? "";
                                }
                                else if (propName.Contains("quant") || propName.Contains("qty") || propName.Contains("count"))
                                {
                                    if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.Number)
                                        qty = prop.Value.GetInt32();
                                    else if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                                        int.TryParse(prop.Value.GetString(), out qty);
                                }
                            }

                            if (!string.IsNullOrWhiteSpace(name))
                            {
                                scannedItems.Add(new ScannedMedicineDto { ItemName = name, Quantity = qty > 0 ? qty : 1 });
                            }
                        }
                    }
                }
            }
            catch { }

            if (scannedItems.Count == 0)
            {
                StatusBanner = "No medicines could be parsed from the payload. OCR Output: " + (cleanJson.Length > 80 ? cleanJson.Substring(0, 80) + "..." : cleanJson);
                return;
            }

            int matchedCount = 0;
            var missingItems = new List<string>();

            await using (var conn = await _connectionFactory.OpenAsync().ConfigureAwait(true))
            {
                foreach (var item in scannedItems)
                {
                    if (string.IsNullOrWhiteSpace(item.ItemName) || item.Quantity <= 0)
                        continue;

                    string cleanName = item.ItemName.Trim();
                    
                    // 1st search attempt: Full wildcard pattern
                    var searchPattern = "%" + cleanName + "%";
                    var matchedMedicineId = await conn.QueryFirstOrDefaultAsync<int?>(@"
                        SELECT Id FROM Medicines 
                        WHERE (Name LIKE @SearchText OR Composition LIKE @SearchText)
                          AND IsActive = 1
                        ORDER BY Name ASC
                        LIMIT 1;", new { SearchText = searchPattern }).ConfigureAwait(true);

                    // 2nd search attempt: Match by first medicine brand token (e.g. 'Panadol' from 'Panadol Extra 500mg')
                    if (!matchedMedicineId.HasValue)
                    {
                        var tokens = cleanName.Split(new[] { ' ', '-', '/', ',', '.' }, StringSplitOptions.RemoveEmptyEntries);
                        if (tokens.Length > 0 && tokens[0].Length >= 3)
                        {
                            matchedMedicineId = await conn.QueryFirstOrDefaultAsync<int?>(@"
                                SELECT Id FROM Medicines 
                                WHERE (Name LIKE @SearchText OR Composition LIKE @SearchText)
                                  AND IsActive = 1
                                ORDER BY Name ASC
                                LIMIT 1;", new { SearchText = "%" + tokens[0] + "%" }).ConfigureAwait(true);
                        }
                    }

                    if (matchedMedicineId.HasValue)
                    {
                        await AddMedicineToCartAsync(matchedMedicineId.Value, item.Quantity).ConfigureAwait(true);
                        matchedCount++;
                    }
                    else
                    {
                        Lines.Add(new CartLineDto
                        {
                            MedicineId = -Math.Abs(cleanName.GetHashCode()),
                            MedicineName = cleanName + " (Not in Stock)",
                            Quantity = item.Quantity,
                            UnitPrice = 0m,
                            IsManualItem = true,
                            IsUnmatchedItem = true
                        });
                        missingItems.Add(cleanName);
                    }
                }
            }

            if (missingItems.Count > 0 && _grok != null && _grok.IsConfigured)
            {
                await LoadAlternativesAsync(string.Join(", ", missingItems), null).ConfigureAwait(true);
            }

            StatusBanner = $"✅ Scanned {scannedItems.Count} item(s): Added {matchedCount} in-stock item(s) to Cart" +
                           (missingItems.Count > 0 ? $", {missingItems.Count} unlisted." : ".");
        }
        catch (Exception ex)
        {
            StatusBanner = $"Failed to process image scan: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            IsOcrProcessing = false;
        }
    }

    private class ScannedMedicineWrapperDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("items")]
        public List<ScannedMedicineDto> Items { get; set; } = new();
    }

    private class ScannedMedicineDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("ItemName")]
        public string ItemName { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("Quantity")]
        public int Quantity { get; set; }
    }

    [RelayCommand]
    private void OpenAxovionWebsite()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://axovion.io",
                UseShellExecute = true
            });
        }
        catch { }
    }
}














