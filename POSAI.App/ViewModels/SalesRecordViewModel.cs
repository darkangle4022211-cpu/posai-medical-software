using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;

namespace POSAI.App.ViewModels;

public partial class SalesRecordViewModel : ViewModelBase
{
    private readonly IInvoiceRepository _invoices;
    private readonly IMedicineRepository _medicines;
    private readonly IServiceProvider _services;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _currencySymbol = "Rs.";

    private List<Invoice> _allInvoices = new();

    public ObservableCollection<Invoice> Invoices { get; } = new();
    public ObservableCollection<MedicineSearchResult> SoldOutProducts { get; } = new();

    public SalesRecordViewModel(
        IInvoiceRepository invoices,
        IMedicineRepository medicines,
        IServiceProvider services)
    {
        _invoices = invoices;
        _medicines = medicines;
        _services = services;
    }

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            var settings = _services.GetRequiredService<POSAI.Services.Settings.ISettingsService>();
            CurrencySymbol = await settings.GetCurrencySymbolAsync().ConfigureAwait(true);

            // 1. Fetch Invoices
            var list = await _invoices.GetAllInvoicesAsync().ConfigureAwait(true);
            _allInvoices = list.ToList();
            ApplyInvoiceFilter();

            // 2. Fetch Sold Out Items
            var soldOut = await _medicines.GetSoldOutItemsAsync().ConfigureAwait(true);
            SoldOutProducts.Clear();
            foreach (var p in soldOut)
            {
                SoldOutProducts.Add(p);
            }

            StatusMessage = $"Loaded {_allInvoices.Count} invoice(s) and {SoldOutProducts.Count} sold-out product(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to load sales record data: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void OpenRecordFolder()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var folder = Path.Combine(desktop, "POSAI sold out record");
            Directory.CreateDirectory(folder);

            Process.Start("explorer.exe", $"\"{folder}\"");
            StatusMessage = "Opened sales record folder.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to open folder: " + ex.Message;
        }
    }

    [RelayCommand]
    public void SearchInvoices()
    {
        ApplyInvoiceFilter();
    }

    partial void OnSearchQueryChanged(string value)
    {
        ApplyInvoiceFilter();
    }

    private void ApplyInvoiceFilter()
    {
        Invoices.Clear();
        var query = (SearchQuery ?? string.Empty).Trim();
        var filtered = _allInvoices.AsEnumerable();

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(x =>
                x.InvoiceNo.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (x.CustomerName ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (x.CustomerPhone ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)
            );
        }

        foreach (var inv in filtered)
        {
            Invoices.Add(inv);
        }
    }

    [RelayCommand]
    public void Restock(MedicineSearchResult? product)
    {
        if (product is null) return;

        try
        {
            var mainVm = _services.GetRequiredService<MainWindowViewModel>();
            mainVm.Navigate("purchase");

            if (mainVm.CurrentView is PurchaseReceiptViewModel pvm)
            {
                var match = pvm.Medicines.FirstOrDefault(m => m.Id == product.MedicineId);
                if (match is not null)
                {
                    pvm.Medicine = match;
                    StatusMessage = $"Navigated to Purchase with '{product.Name}' selected.";
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Navigation failed: " + ex.Message;
        }
    }

    public async Task<IReadOnlyList<InvoiceItem>> GetInvoiceItemsAsync(int invoiceId)
    {
        return await _invoices.GetItemsForInvoiceAsync(invoiceId).ConfigureAwait(false);
    }
}
