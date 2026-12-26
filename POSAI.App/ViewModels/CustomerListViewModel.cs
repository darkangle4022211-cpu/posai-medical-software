using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public partial class CustomerListViewModel : ViewModelBase
{
    private readonly ICustomerRepository _repo;
    private readonly ISettingsService    _settings;

    [ObservableProperty] private string  _query = string.Empty;
    [ObservableProperty] private string  _currencySymbol = "Rs.";

    public ObservableCollection<Customer>                  Customers   { get; } = new();
    public ObservableCollection<CustomerOutstandingRow>    Outstanding { get; } = new();

    public CustomerListViewModel(ICustomerRepository repo, ISettingsService settings)
    {
        _repo = repo; _settings = settings;
    }

    public async Task InitializeAsync()
    {
        CurrencySymbol = await _settings.GetCurrencySymbolAsync().ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var selectedId = SelectedCustomer?.Id;

            var list = await _repo.SearchAsync(Query, 200).ConfigureAwait(true);
            Customers.Clear(); foreach (var c in list) Customers.Add(c);

            var outList = await _repo.GetOutstandingAsync().ConfigureAwait(true);
            Outstanding.Clear(); foreach (var r in outList) Outstanding.Add(r);

            if (selectedId is not null)
            {
                SelectedCustomer = System.Linq.Enumerable.FirstOrDefault(Customers, c => c.Id == selectedId);
            }

            StatusMessage = $"{Customers.Count} customer(s), {Outstanding.Count} with outstanding balance.";
        }
        finally { IsBusy = false; }
    }

    [ObservableProperty] private Customer? _selectedCustomer;
    [ObservableProperty] private CustomerOutstandingRow? _selectedOutstanding;
    [ObservableProperty] private decimal _amountPaid;
    [ObservableProperty] private string _selectedTransactionType = "Payment Received";

    public string[] TransactionTypes { get; } = { "Payment Received", "Add Debt / Udhaar" };

    public decimal RemainingBalance
    {
        get
        {
            if (SelectedCustomer is null) return 0m;
            if (SelectedTransactionType == "Add Debt / Udhaar" || SelectedTransactionType == "ADD_UDHAAR")
                return SelectedCustomer.CurrentBalance + AmountPaid;
            return Math.Max(0m, SelectedCustomer.CurrentBalance - AmountPaid);
        }
    }

    partial void OnSelectedTransactionTypeChanged(string value)
    {
        OnPropertyChanged(nameof(RemainingBalance));
    }

    partial void OnSelectedOutstandingChanged(CustomerOutstandingRow? value)
    {
        if (value is not null)
        {
            _ = SelectCustomerByIdAsync(value.CustomerId);
        }
    }

    private async Task SelectCustomerByIdAsync(int id)
    {
        var match = Customers.FirstOrDefault(c => c.Id == id);
        if (match is not null)
        {
            SelectedCustomer = match;
        }
        else
        {
            var customer = await _repo.GetByIdAsync(id).ConfigureAwait(true);
            if (customer is not null)
            {
                SelectedCustomer = customer;
            }
        }
    }

    partial void OnSelectedCustomerChanged(Customer? value)
    {
        if (value is not null && SelectedOutstanding?.CustomerId != value.Id)
        {
            SelectedOutstanding = null;
        }
        AmountPaid = 0m;
        OnPropertyChanged(nameof(RemainingBalance));
    }

    partial void OnAmountPaidChanged(decimal value)
    {
        OnPropertyChanged(nameof(RemainingBalance));
    }

    [RelayCommand]
    public async Task SavePaymentAsync()
    {
        if (SelectedCustomer is null && SelectedOutstanding is not null)
        {
            SelectedCustomer = System.Linq.Enumerable.FirstOrDefault(Customers, c => c.Id == SelectedOutstanding.CustomerId);
        }
        if (SelectedCustomer is null)
        {
            StatusMessage = "Please select a customer first.";
            return;
        }
        if (AmountPaid <= 0m)
        {
            StatusMessage = "Enter an amount > 0.";
            return;
        }

        try
        {
            bool isAdd = SelectedTransactionType == "Add Debt / Udhaar" || SelectedTransactionType == "ADD_UDHAAR";
            string typeCode = isAdd ? "ADD_UDHAAR" : "PAYMENT";
            string notes = isAdd ? "Manual Udhaar/Charge added" : "Partial/full account credit payment";

            await _repo.RecordCustomerTransactionAsync(SelectedCustomer.Id, AmountPaid, typeCode, notes).ConfigureAwait(true);
            string successMsg = isAdd
                ? $"Added {CurrencySymbol}{AmountPaid:N2} to {SelectedCustomer.Name}'s balance."
                : $"Payment of {CurrencySymbol}{AmountPaid:N2} recorded for {SelectedCustomer.Name}.";
            AmountPaid = 0m;
            await RefreshAsync().ConfigureAwait(true);
            StatusMessage = successMsg;
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to save transaction: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task SaveAsync(Customer? c)
    {
        if (c is null) return;
        if (c.Id == 0) c.Id = await _repo.InsertAsync(c).ConfigureAwait(true);
        else           await _repo.UpdateAsync(c).ConfigureAwait(true);
        StatusMessage = "Saved.";
        await RefreshAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task NewAsync()
    {
        var c = new Customer { Name = "New customer" };
        c.Id = await _repo.InsertAsync(c).ConfigureAwait(true);
        Customers.Insert(0, c);
    }
}
