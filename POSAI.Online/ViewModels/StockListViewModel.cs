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
        var rows = await _meds.SearchWithStockAsync(Query, 500).ConfigureAwait(true);
        if (SelectedCategoryFilter != "All")
        {
            rows = rows.Where(x => string.Equals(x.Category, SelectedCategoryFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        Results.Clear();
        foreach (var r in rows) Results.Add(r);
        if (selectedId.HasValue)
        {
            SelectedMedicine = Results.FirstOrDefault(x => x.MedicineId == selectedId.Value);
        }
        await LoadBatchesAsync(SelectedMedicine).ConfigureAwait(true);
        StatusMessage = $"{Results.Count} item(s).";
    }

    partial void OnSelectedCategoryFilterChanged(string value)
    {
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
    public void ShowAddProduct()
    {
        NewProductName = string.Empty;
        NewProductBarcode = string.Empty;
        NewProductComposition = string.Empty;
        NewProductManufacturer = string.Empty;
        NewProductCategory = "Medical";
        NewProductTaxRatePct = 0;
        NewProductReorderLevel = 10;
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
                Name = NewProductName.Trim(),
                Barcode = NewProductBarcode.Trim(),
                Composition = NewProductComposition.Trim(),
                Manufacturer = NewProductManufacturer.Trim(),
                Category = NewProductCategory,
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
