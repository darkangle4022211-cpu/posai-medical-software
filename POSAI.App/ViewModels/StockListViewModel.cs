using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Data.Services;
using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public partial class StockListViewModel : ViewModelBase
{
    private readonly IMedicineRepository _meds;
    private readonly IBatchRepository    _batches;
    private readonly IFefoAllocator      _fefo;
    private readonly ISettingsService    _settings;

    [ObservableProperty] private string  _query = string.Empty;
    [ObservableProperty] private string  _selectedCategoryFilter = "All";
    [ObservableProperty] private string  _currencySymbol = "Rs.";
    [ObservableProperty] private MedicineSearchResult? _selectedMedicine;

    // Add Product Form
    [ObservableProperty] private bool           _isAddingProduct;
    [ObservableProperty] private string         _newProductName = string.Empty;
    [ObservableProperty] private string         _newProductBarcode = string.Empty;
    [ObservableProperty] private string         _newProductComposition = string.Empty;
    [ObservableProperty] private string         _newProductManufacturer = string.Empty;
    [ObservableProperty] private string         _newProductCategory = "Medical";
    [ObservableProperty] private decimal        _newProductTaxRatePct;
    [ObservableProperty] private int            _newProductReorderLevel = 10;
    [ObservableProperty] private int            _newProductPiecesPerPack = 1;

    // Pagination
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 50000;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private int _totalItems = 0;

    public string[] CategoryFilters { get; } = { "All", "Medical", "Cosmetics", "Nursing" };
    public string[] Categories { get; } = { "Medical", "Cosmetics", "Nursing" };

    public ObservableCollection<MedicineSearchResult> Results { get; } = new();
    public ObservableCollection<Batch> Batches { get; } = new();

    public StockListViewModel(IMedicineRepository meds, IBatchRepository batches, IFefoAllocator fefo, ISettingsService settings)
    {
        _meds     = meds;
        _batches  = batches;
        _fefo     = fefo;
        _settings = settings;
    }

    public async Task InitializeAsync()
    {
        CurrencySymbol = await _settings.GetCurrencySymbolAsync().ConfigureAwait(true);
        await SearchAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        var selectedId = SelectedMedicine?.MedicineId;
        
        var result = await _meds.SearchWithStockPagedAsync(Query, SelectedCategoryFilter, CurrentPage, PageSize).ConfigureAwait(true);
        
        TotalItems = result.TotalCount;
        TotalPages = (int)Math.Ceiling((double)TotalItems / PageSize);
        if (TotalPages < 1) TotalPages = 1;
        
        Results.Clear();
        int sNo = 1;
        foreach (var r in result.Items) 
        {
            r.SerialNumber = sNo++;
            Results.Add(r);
        }
        
        if (selectedId.HasValue)
        {
            SelectedMedicine = Results.FirstOrDefault(x => x.MedicineId == selectedId.Value);
        }
        await LoadBatchesAsync(SelectedMedicine).ConfigureAwait(true);
        StatusMessage = $"{Results.Count} item(s).";
    }

    partial void OnSelectedCategoryFilterChanged(string value)
    {
        CurrentPage = 1;
        _ = SearchAsync();
    }

    partial void OnQueryChanged(string value)
    {
        CurrentPage = 1;
        _ = SearchAsync();
    }

    [RelayCommand]
    public void Restock(MedicineSearchResult? row)
    {
        if (row is null) return;
        try
        {
            var services = ((App)System.Windows.Application.Current).Services;
            var mainVm = (MainWindowViewModel)services.GetService(typeof(MainWindowViewModel))!;
            var purchaseVm = (PurchaseReceiptViewModel)services.GetService(typeof(PurchaseReceiptViewModel))!;

            var med = purchaseVm.Medicines.FirstOrDefault(m => m.Id == row.MedicineId);
            if (med is not null)
            {
                purchaseVm.Medicine = med;
            }

            mainVm.Navigate("purchase");
        }
        catch (Exception ex)
        {
            StatusMessage = "Restock navigation failed: " + ex.Message;
        }
    }

    partial void OnSelectedMedicineChanged(MedicineSearchResult? value)
    {
        _ = LoadBatchesAsync(value);
    }

    private async Task LoadBatchesAsync(MedicineSearchResult? med)
    {
        Batches.Clear();
        if (med is null) return;
        try
        {
            var list = await _batches.GetBatchesForMedicineAsync(med.MedicineId).ConfigureAwait(true);
            foreach (var b in list)
            {
                Batches.Add(b);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to load batches: " + ex.Message;
        }
    }

    [RelayCommand]
    public void AddBatch()
    {
        if (SelectedMedicine is null)
        {
            StatusMessage = "Please select a medicine first.";
            return;
        }
        Restock(SelectedMedicine);
    }

    [RelayCommand]
    public async Task SaveBatchAsync(Batch? b)
    {
        if (b is null) return;
        try
        {
            await _batches.UpdateAsync(b).ConfigureAwait(true);
            StatusMessage = $"Batch {b.BatchNo} updated successfully.";
            await SearchAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to save batch: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task UpdateStockAsync(MedicineSearchResult? med)
    {
        if (med is null) return;
        try
        {
            // 1. Update Medicine Entity details (Name, Barcode, etc.)
            var existingMedicine = await _meds.GetByIdAsync(med.MedicineId).ConfigureAwait(true);
            if (existingMedicine != null)
            {
                existingMedicine.Name = med.Name;
                existingMedicine.Category = med.Category;
                existingMedicine.Barcode = med.Barcode;
                existingMedicine.Manufacturer = med.Manufacturer;
                existingMedicine.Composition = med.Composition;
                existingMedicine.TaxRatePct = med.TaxRatePct;
                existingMedicine.PiecesPerPack = med.PiecesPerPack > 0 ? med.PiecesPerPack : 1;
                await _meds.UpdateAsync(existingMedicine).ConfigureAwait(true);
            }

            // 2. Update Batches (MRP and QuantityOnHand)
            var batches = await _batches.GetBatchesForMedicineAsync(med.MedicineId).ConfigureAwait(true);
            
            // Sync MRP across all batches
            foreach (var batch in batches)
            {
                if (batch.MRP != med.MRP)
                {
                    batch.MRP = med.MRP;
                    await _batches.UpdateAsync(batch).ConfigureAwait(true);
                }
            }

            var validBatches = batches.Where(b => b.ExpiryDate >= DateTime.Today).OrderBy(b => b.ExpiryDate).ToList();
            int newTotal = med.AvailableOnHand;
            
            if (med.AddPacks > 0)
            {
                newTotal += med.AddPacks * (med.PiecesPerPack > 0 ? med.PiecesPerPack : 1);
            }


            if (validBatches.Count == 0)
            {
                // No valid batch exists — create one via quick restock
                var newBatch = new Batch
                {
                    MedicineId    = med.MedicineId,
                    BatchNo       = "RESTOCK-" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                    ExpiryDate    = DateTime.Today.AddYears(2),
                    QuantityOnHand = newTotal,
                    MRP           = med.MRP,
                    PaymentMethod = "Restock"
                };
                await _batches.InsertAsync(newBatch).ConfigureAwait(true);
            }
            else
            {
                // Calculate current available total from valid batches
                int currentAvailable = validBatches.Sum(b => b.QuantityOnHand);
                int delta = newTotal - currentAvailable;

                if (delta != 0)
                {
                    // Apply the delta to the first valid batch
                    var firstBatch = validBatches[0];
                    firstBatch.QuantityOnHand += delta;
                    if (firstBatch.QuantityOnHand < 0) firstBatch.QuantityOnHand = 0;
                    await _batches.UpdateAsync(firstBatch).ConfigureAwait(true);
                }
            }

            StatusMessage = $"Saved details for '{med.Name}'.";
            await SearchAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to update stock: " + ex.Message;
        }
    }

    [RelayCommand]
    public void ShowAddProduct()
    {
        NewProductName = string.Empty;
        NewProductBarcode = string.Empty;
        NewProductComposition = string.Empty;
        NewProductManufacturer = string.Empty;
        NewProductCategory = "Medical";
        NewProductTaxRatePct = 0;
        NewProductReorderLevel = 10;
        NewProductPiecesPerPack = 1;
        IsAddingProduct = true;
    }

    [RelayCommand]
    public void HideAddProduct() => IsAddingProduct = false;

    [RelayCommand]
    public async Task SaveNewProductAsync()
    {
        if (string.IsNullOrWhiteSpace(NewProductName))
        {
            StatusMessage = "Product Name is required.";
            return;
        }

        try
        {
            var m = new Medicine
            {
                Name = NewProductName?.Trim() ?? string.Empty,
                Barcode = NewProductBarcode?.Trim() ?? string.Empty,
                Composition = NewProductComposition?.Trim() ?? string.Empty,
                Manufacturer = NewProductManufacturer?.Trim() ?? string.Empty,
                Category = NewProductCategory,
                PiecesPerPack = NewProductPiecesPerPack > 0 ? NewProductPiecesPerPack : 1,
                TaxRatePct = NewProductTaxRatePct,
                ReorderLevel = NewProductReorderLevel,
                IsActive = true
            };
            var id = await _meds.InsertAsync(m).ConfigureAwait(true);
            IsAddingProduct = false;
            StatusMessage = $"Product '{m.Name}' created successfully.";
            await SearchAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to create product: " + ex.Message;
        }
    }
}
