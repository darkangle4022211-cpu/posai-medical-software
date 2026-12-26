using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Data.Repositories;

using POSAI.Data.Services;

namespace POSAI.App.ViewModels;

public partial class SupplierListViewModel : ViewModelBase
{
    private readonly ISupplierRepository _repo;
    private readonly IPharmacyDataService _dataService;

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private Supplier? _selectedSupplier;
    [ObservableProperty] private decimal _paymentAmount;
    [ObservableProperty] private string? _paymentNotes;
    [ObservableProperty] private string _selectedTransactionType = "PAYMENT";

    public string[] TransactionTypes { get; } = { "PAYMENT", "PURCHASE" };
    
    public ObservableCollection<Supplier> Suppliers { get; } = new();
    public ObservableCollection<SupplierTransactionDto> SelectedSupplierTransactions { get; } = new();

    public SupplierListViewModel(ISupplierRepository repo, IPharmacyDataService dataService)
    {
        _repo = repo;
        _dataService = dataService;
    }

    public decimal DisplayPayableBalance
    {
        get
        {
            if (SelectedSupplier is null) return 0m;
            decimal currentBal = (decimal)SelectedSupplier.CurrentBalance;
            if (SelectedTransactionType == "PAYMENT")
                return currentBal - PaymentAmount;
            else
                return currentBal + PaymentAmount;
        }
    }

    partial void OnSelectedSupplierChanged(Supplier? value)
    {
        _ = RefreshSupplierTransactionsAsync();
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    partial void OnPaymentAmountChanged(decimal value)
    {
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    partial void OnSelectedTransactionTypeChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayPayableBalance));
    }

    public async Task RefreshSupplierTransactionsAsync()
    {
        if (SelectedSupplier is null || SelectedSupplier.Id == 0)
        {
            SelectedSupplierTransactions.Clear();
            return;
        }

        try
        {
            var list = await _dataService.GetSupplierTransactionsAsync(SelectedSupplier.Id).ConfigureAwait(true);
            SelectedSupplierTransactions.Clear();
            foreach (var t in list) SelectedSupplierTransactions.Add(t);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to load transactions: " + ex.Message;
        }
    }

    public async Task InitializeAsync() => await RefreshAsync().ConfigureAwait(true);

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var list = await _repo.SearchAsync(Query, 200).ConfigureAwait(true);
            Suppliers.Clear();
            foreach (var s in list) Suppliers.Add(s);
            StatusMessage = $"{Suppliers.Count} supplier(s).";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task SaveAsync(Supplier? s)
    {
        if (s is null) return;
        if (s.Id == 0) s.Id = await _repo.InsertAsync(s).ConfigureAwait(true);
        else           await _repo.UpdateAsync(s).ConfigureAwait(true);
        StatusMessage = "Saved.";
        await RefreshAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task NewAsync()
    {
        var s = new Supplier { Name = "New supplier" };
        s.Id = await _repo.InsertAsync(s).ConfigureAwait(true);
        Suppliers.Insert(0, s);
    }

    [RelayCommand]
    public async Task ProcessPaymentAsync()
    {
        if (SelectedSupplier is null)
        {
            StatusMessage = "Please select a supplier first.";
            return;
        }

        if (PaymentAmount <= 0)
        {
            StatusMessage = "Please enter a valid amount.";
            return;
        }

        try
        {
            await _dataService.ProcessSupplierPaymentAsync(SelectedSupplier.Id, PaymentAmount, PaymentNotes, SelectedTransactionType).ConfigureAwait(true);
            StatusMessage = $"Processed {SelectedTransactionType} of Rs. {PaymentAmount:F2} for {SelectedSupplier.Name}.";
            PaymentAmount = 0m;
            PaymentNotes = string.Empty;
            
            var selectedId = SelectedSupplier.Id;
            await RefreshAsync().ConfigureAwait(true);
            SelectedSupplier = Suppliers.FirstOrDefault(s => s.Id == selectedId);
            await RefreshSupplierTransactionsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to process transaction: " + ex.Message;
        }
    }
}
