using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Data.Repositories;
using POSAI.Services.FBR;

namespace POSAI.App.ViewModels;

/// <summary>
/// Process a return against an existing invoice. Stock is credited back
/// to the ORIGINAL batch so the FEFO ledger stays correct.
/// </summary>
public class ReturnRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private int _quantity;
    
    public int     OriginalInvoiceItemId { get; set; }
    public int     MedicineId            { get; set; }
    public string  MedicineName          { get; set; } = string.Empty;
    public int?    BatchId               { get; set; }
    public string? BatchNo               { get; set; }
    public int     SoldQuantity          { get; set; }
    public decimal UnitPrice             { get; set; }
    
    public int Quantity
    {
        get => _quantity;
        set
        {
            var val = value;
            if (val < 0) val = 0;
            if (val > SoldQuantity) val = SoldQuantity;
            SetProperty(ref _quantity, val);
        }
    }
}

public partial class ReturnViewModel : ViewModelBase
{
    private readonly IInvoiceRepository _invoices;
    private readonly IReturnRepository  _returns;
    private readonly IFbrPralBridgeService _fbrBridge;

    [ObservableProperty] private string  _invoiceNo = string.Empty;
    [ObservableProperty] private Invoice? _invoice;
    [ObservableProperty] private Invoice? _selectedRecentInvoice;
    [ObservableProperty] private string?  _notes;

    public ObservableCollection<ReturnRow> Rows { get; } = new();
    public ObservableCollection<Invoice> RecentInvoices { get; } = new();
    public ObservableCollection<ReturnSummaryItem> TodayReturns { get; } = new();

    public ReturnViewModel(IInvoiceRepository invoices, IReturnRepository returns, IFbrPralBridgeService fbrBridge)
    {
        _invoices = invoices; _returns = returns; _fbrBridge = fbrBridge;
    }

    public async Task InitializeAsync()
    {
        RecentInvoices.Clear();
        TodayReturns.Clear();
        try
        {
            var list = await _invoices.GetInvoicesAfterDateAsync(DateTime.Today.AddDays(-14)).ConfigureAwait(true);
            foreach (var inv in list)
            {
                RecentInvoices.Add(inv);
            }

            var today = await _returns.GetTodayReturnsAsync().ConfigureAwait(true);
            foreach (var r in today)
            {
                TodayReturns.Add(r);
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "ReturnViewModel initialization failed.");
            StatusMessage = "Failed to load recent invoices or today's returns: " + ex.Message;
        }
    }

    partial void OnSelectedRecentInvoiceChanged(Invoice? value)
    {
        if (value is not null)
        {
            InvoiceNo = value.InvoiceNo;

            System.Windows.Application.Current?.Dispatcher?.InvokeAsync(async () =>
            {
                await LoadInvoiceAsync().ConfigureAwait(true);
            });
        }
    }

    [RelayCommand]
    public async Task LoadInvoiceAsync()
    {
        IsBusy = true;
        try
        {
            var search = InvoiceNo?.Trim();
            if (string.IsNullOrWhiteSpace(search) && SelectedRecentInvoice is not null)
            {
                search = SelectedRecentInvoice.InvoiceNo;
                InvoiceNo = search;
            }

            if (string.IsNullOrWhiteSpace(search))
            {
                StatusMessage = "Please enter or select an invoice number.";
                return;
            }

            // 1. If user selected from dropdown or search matches SelectedRecentInvoice
            if (SelectedRecentInvoice is not null && 
                (SelectedRecentInvoice.InvoiceNo.Equals(search, StringComparison.OrdinalIgnoreCase) || 
                 SelectedRecentInvoice.InvoiceNo.EndsWith(search, StringComparison.OrdinalIgnoreCase)))
            {
                Invoice = SelectedRecentInvoice;
            }
            else
            {
                Invoice = await _invoices.GetByInvoiceNoAsync(search).ConfigureAwait(true);
            }

            // 2. Fallback: match search against RecentInvoices list if not found yet
            if (Invoice is null && RecentInvoices.Count > 0)
            {
                var match = RecentInvoices.FirstOrDefault(i => 
                    i.InvoiceNo != null && (
                    i.InvoiceNo.Equals(search, StringComparison.OrdinalIgnoreCase) ||
                    i.InvoiceNo.EndsWith("-" + search, StringComparison.OrdinalIgnoreCase) ||
                    i.InvoiceNo.EndsWith(search, StringComparison.OrdinalIgnoreCase)));
                if (match is not null)
                {
                    Invoice = match;
                }
            }

            if (Invoice is null)
            {
                StatusMessage = $"Invoice '{search}' not found.";
                Rows.Clear();
                return;
            }

            if (await _returns.IsInvoiceFullyReturnedAsync(Invoice.Id).ConfigureAwait(true))
            {
                StatusMessage = $"Invoice '{Invoice.InvoiceNo}' has already been fully returned.";
                Invoice = null;
                Rows.Clear();
                return;
            }

            Rows.Clear();
            var items = await _invoices.GetRemainingItemsForInvoiceAsync(Invoice.Id).ConfigureAwait(true);
            if (items is null || items.Count == 0)
            {
                StatusMessage = $"Invoice '{Invoice.InvoiceNo}' has no returnable items remaining.";
                Invoice = null;
                return;
            }

            foreach (var it in items)
            {
                if (it is null || it.Quantity <= 0) continue; // Skip fully returned items

                Rows.Add(new ReturnRow
                {
                    OriginalInvoiceItemId = it.Id,
                    MedicineId            = it.MedicineId,
                    MedicineName          = it.MedicineName ?? "Item",
                    BatchId               = it.BatchId,
                    BatchNo               = it.BatchNo ?? string.Empty,
                    SoldQuantity          = it.Quantity, // Remaining quantity
                    UnitPrice             = it.UnitPrice,
                    Quantity              = 0
                });
            }
            StatusMessage = $"Loaded {Rows.Count} line(s) for Invoice '{Invoice.InvoiceNo}'.";
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to load invoice for return.");
            StatusMessage = "Error loading invoice: " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    public async Task CommitAsync()
    {
        if (Invoice is null) { StatusMessage = "Load an invoice first."; return; }
        var lines = Rows.Where(r => r.Quantity > 0)
                        .Select(r => new ReturnLineRequest
                        {
                            OriginalInvoiceItemId = r.OriginalInvoiceItemId,
                            MedicineId            = r.MedicineId,
                            BatchId               = r.BatchId,
                            Quantity              = r.Quantity,
                            UnitPrice             = r.UnitPrice
                        }).ToList();

        if (lines.Count == 0) { StatusMessage = "No quantities entered."; return; }
        
        IsBusy = true;
        try
        {
            var id = await _returns.CommitReturnAsync(Invoice.Id, Invoice.CustomerId, lines, Notes).ConfigureAwait(true);
            StatusMessage = $"Return {id} committed. Stock credited back to original batches.";
            
            // FBR Integration: Post Return as Credit Note
            try
            {
                var retDoc = await _returns.GetByIdAsync(id).ConfigureAwait(true);
                var retItems = await _returns.GetItemsForReturnAsync(id).ConfigureAwait(true);
                if (retDoc != null && retItems != null)
                {
                    var fbrRes = await _fbrBridge.PostReturnToFbrAsync(retDoc, retItems, Invoice).ConfigureAwait(true);
                    if (fbrRes.Success)
                    {
                        StatusMessage += $" (FBR Credit Note: #{fbrRes.FbrInvoiceNumber})";
                    }
                    else if (fbrRes.IsQueuedOffline)
                    {
                        StatusMessage += " (FBR Queued Offline)";
                    }
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Failed to post return to FBR.");
            }

            Invoice = null; Rows.Clear(); InvoiceNo = string.Empty; Notes = null;
            await InitializeAsync().ConfigureAwait(true);
        }
        catch (Exception ex) 
        { 
            Serilog.Log.Error(ex, "Return commit failed.");
            StatusMessage = "Return failed: " + ex.Message; 
        }
        finally { IsBusy = false; }
    }

    public async Task<IReadOnlyList<ReturnItemDetail>> GetReturnItemsAsync(string returnNo)
    {
        return await _returns.GetReturnItemsByNoAsync(returnNo).ConfigureAwait(false);
    }
}
