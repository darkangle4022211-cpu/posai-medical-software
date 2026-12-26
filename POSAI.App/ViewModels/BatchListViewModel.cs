using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Data.Services;

namespace POSAI.App.ViewModels;

public partial class BatchListViewModel : ViewModelBase
{
    private readonly IStockMovementRepository _stock;
    private readonly IBatchRepository         _batches;

    [ObservableProperty] private int   _withinDays = 90;
    [ObservableProperty] private NearExpiryRow? _selectedBatch;
    [ObservableProperty] private decimal  _adjustmentQty;
    [ObservableProperty] private string _allBatchesQuery = string.Empty;

    public ObservableCollection<NearExpiryRow> NearExpiry { get; } = new();
    public ObservableCollection<LowStockRow>   LowStock   { get; } = new();
    public ObservableCollection<NearExpiryRow> AllBatches { get; } = new();

    public BatchListViewModel(IStockMovementRepository stock, IBatchRepository batches)
    {
        _stock = stock; _batches = batches;
    }

    public async Task InitializeAsync()
    {
        await RefreshAsync().ConfigureAwait(true);
    }

    partial void OnAllBatchesQueryChanged(string value)
    {
        _ = RefreshAllBatchesAsync();
    }

    public async Task RefreshAllBatchesAsync()
    {
        try
        {
            var list = await _stock.GetAllBatchesAsync(AllBatchesQuery).ConfigureAwait(true);
            AllBatches.Clear();
            foreach (var r in list) AllBatches.Add(r);
        }
        catch { }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            NearExpiry.Clear();
            foreach (var r in await _stock.GetNearExpiryAsync(WithinDays).ConfigureAwait(true)) NearExpiry.Add(r);
            LowStock.Clear();
            foreach (var r in await _stock.GetLowStockAsync().ConfigureAwait(true))            LowStock.Add(r);
            await RefreshAllBatchesAsync().ConfigureAwait(true);
            StatusMessage = $"Loaded {AllBatches.Count} total batches, {NearExpiry.Count} near-expiry, {LowStock.Count} low-stock.";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public void Restock(int medicineId)
    {
        try
        {
            var services = ((App)System.Windows.Application.Current).Services;
            var mainVm = (MainWindowViewModel)services.GetService(typeof(MainWindowViewModel))!;
            var purchaseVm = (PurchaseReceiptViewModel)services.GetService(typeof(PurchaseReceiptViewModel))!;

            var med = purchaseVm.Medicines.FirstOrDefault(m => m.Id == medicineId);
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
}
