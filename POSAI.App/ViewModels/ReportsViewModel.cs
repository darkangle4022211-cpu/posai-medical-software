using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dapper;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;
using POSAI.Data.Services;
using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public class CustomerLedgerRow
{
    public DateTime Date { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal RunningBalance { get; set; }
}

public partial class ReportsViewModel : ViewModelBase
{
    private readonly IInvoiceRepository       _invoices;
    private readonly IStockMovementRepository _stock;
    private readonly ICustomerRepository      _customers;
    private readonly ISupplierRepository      _suppliers;
    private readonly ISettingsService         _settings;
    private readonly IPharmacyDataService     _pharmacy;

    [ObservableProperty] private DateTime _from = DateTime.Today.AddDays(-7);
    [ObservableProperty] private DateTime _to   = DateTime.Today;
    [ObservableProperty] private string  _currencySymbol = "Rs.";

    // --- Hourly (time-of-day) filter. When enabled, sales are further
    //     restricted to invoices whose local time falls in [FromTime, ToTime].
    //     e.g. 02:00 to 08:00. Leaving it off preserves the original behavior. ---
    [ObservableProperty] private bool   _useHourlyFilter;
    [ObservableProperty] private string _fromTime = "00:00";
    [ObservableProperty] private string _toTime   = "23:59";

    public ObservableCollection<DailySalesSummary> Daily      { get; } = new();
    public ObservableCollection<ItemSalesRow>      ItemSales  { get; } = new();
    public ObservableCollection<CustomerOutstandingRow> Outstanding { get; } = new();
    public ObservableCollection<NearExpiryRow>    NearExpiry { get; } = new();
    public ObservableCollection<LowStockRow>      LowStock   { get; } = new();
    public ObservableCollection<Supplier>         Suppliers  { get; } = new();
    public ObservableCollection<RefusedSaleDto>   RefusedSales { get; } = new();
    public ObservableCollection<ExpenseDto>       StoreExpenses { get; } = new();
    public ObservableCollection<MedicineAlertReportDto> MedicineAlerts { get; } = new();
    public ObservableCollection<PurchaseReturnReportDto> PurchaseReturns { get; } = new();
    public ObservableCollection<ShortageDemandDto> ShortageDemands { get; } = new();
    [ObservableProperty] private decimal          _totalStoreExpenses;

    private readonly Data.Database.SqliteConnectionFactory _factory;

    [ObservableProperty] private Customer? _selectedLedgerCustomer;
    public ObservableCollection<Customer> LedgerCustomers { get; } = new();
    public ObservableCollection<CustomerLedgerRow> Ledger { get; } = new();

    public ReportsViewModel(
        IInvoiceRepository inv, IStockMovementRepository stock,
        ICustomerRepository customers, ISupplierRepository suppliers,
        ISettingsService settings, Data.Database.SqliteConnectionFactory factory,
        IPharmacyDataService pharmacy)
    {
        _invoices = inv; _stock = stock; _customers = customers; _suppliers = suppliers; _settings = settings; _factory = factory; _pharmacy = pharmacy;
    }

    public async Task InitializeAsync()
    {
        CurrencySymbol = await _settings.GetCurrencySymbolAsync().ConfigureAwait(true);
        await RefreshAsync().ConfigureAwait(true);
    }

    partial void OnSelectedLedgerCustomerChanged(Customer? value)
    {
        _ = LoadLedgerAsync();
    }

    public async Task LoadLedgerAsync()
    {
        Ledger.Clear();
        if (SelectedLedgerCustomer is null) return;

        try
        {
            var invoices = await _invoices.GetAllInvoicesAsync().ConfigureAwait(true);
            var customerInvoices = invoices
                .Where(i => i.CustomerId == SelectedLedgerCustomer.Id)
                .ToList();

            var payments = await _customers.GetPaymentsAsync(SelectedLedgerCustomer.Id, 1000).ConfigureAwait(true);

            decimal preInvoiceSum = customerInvoices
                .Where(i => i.InvoiceDate.Date < From.Date)
                .Sum(i => i.GrandTotal);

            decimal prePaymentSum = payments
                .Where(p => p.PaymentDate.Date < From.Date)
                .Sum(p => p.Amount);

            decimal initialBalance = SelectedLedgerCustomer.OpeningBalance + preInvoiceSum - prePaymentSum;

            Ledger.Add(new CustomerLedgerRow
            {
                Date = From,
                Type = "Opening Balance",
                Reference = "OPB",
                Amount = initialBalance,
                RunningBalance = initialBalance
            });

            var rangeInvoices = customerInvoices
                .Where(i => i.InvoiceDate.Date >= From.Date && i.InvoiceDate.Date <= To.Date)
                .Select(i => new
                {
                    Date = i.InvoiceDate,
                    Type = "Invoice",
                    Reference = i.InvoiceNo,
                    Amount = i.GrandTotal,
                    Sign = 1
                });

            var rangePayments = payments
                .Where(p => p.PaymentDate.Date >= From.Date && p.PaymentDate.Date <= To.Date)
                .Select(p => new
                {
                    Date = p.PaymentDate,
                    Type = "Payment",
                    Reference = $"PMT-{p.Id}",
                    Amount = p.Amount,
                    Sign = -1
                });

            var combined = rangeInvoices.Concat(rangePayments).OrderBy(x => x.Date).ToList();

            decimal balance = initialBalance;
            foreach (var r in combined)
            {
                balance += r.Amount * r.Sign;
                Ledger.Add(new CustomerLedgerRow
                {
                    Date = r.Date,
                    Type = r.Type,
                    Reference = r.Reference,
                    Amount = r.Amount,
                    RunningBalance = balance
                });
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to load ledger: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            Daily.Clear();
            ItemSales.Clear();
            if (UseHourlyFilter && TryParseTime(FromTime, out var ft) && TryParseTime(ToTime, out var tt))
            {
                foreach (var d in await GetHourlyDailySummaryAsync(From, To, ft, tt).ConfigureAwait(true)) Daily.Add(d);
                foreach (var i in await GetHourlyItemSalesAsync(From, To, ft, tt, 200).ConfigureAwait(true)) ItemSales.Add(i);
            }
            else
            {
                foreach (var d in await _invoices.GetDailySummaryAsync(From, To).ConfigureAwait(true)) Daily.Add(d);
                foreach (var i in await _invoices.GetItemSalesAsync(From, To, 200).ConfigureAwait(true)) ItemSales.Add(i);
            }
            Outstanding.Clear();
            foreach (var c in await _customers.GetOutstandingAsync().ConfigureAwait(true)) Outstanding.Add(c);
            NearExpiry.Clear();
            foreach (var n in await _stock.GetNearExpiryAsync(90).ConfigureAwait(true)) NearExpiry.Add(n);
            LowStock.Clear();
            foreach (var l in await _stock.GetLowStockAsync().ConfigureAwait(true))      LowStock.Add(l);
            Suppliers.Clear();
            foreach (var s in await _suppliers.SearchAsync(string.Empty, 200).ConfigureAwait(true)) Suppliers.Add(s);
            RefusedSales.Clear();
            foreach (var r in await _pharmacy.GetRecentRefusedSalesAsync().ConfigureAwait(true)) RefusedSales.Add(r);
            StoreExpenses.Clear();
            var expList = await _pharmacy.GetExpensesByDateRangeAsync(From, To).ConfigureAwait(true);
            foreach (var e in expList) StoreExpenses.Add(e);
            TotalStoreExpenses = expList.Sum(x => x.Amount);

            MedicineAlerts.Clear();
            foreach (var a in await _pharmacy.GetMedicineAlertsAsync().ConfigureAwait(true)) MedicineAlerts.Add(a);

            PurchaseReturns.Clear();
            foreach (var pr in await _pharmacy.GetPurchaseReturnsReportAsync().ConfigureAwait(true)) PurchaseReturns.Add(pr);

            ShortageDemands.Clear();
            foreach (var sd in await _pharmacy.GetShortageDemandReportAsync().ConfigureAwait(true)) ShortageDemands.Add(sd);

            // Populate customers for ledger dropdown
            LedgerCustomers.Clear();
            var activeCustomers = await _customers.SearchAsync(string.Empty, 200).ConfigureAwait(true);
            foreach (var c in activeCustomers) LedgerCustomers.Add(c);

            // Reload ledger if a customer is selected
            if (SelectedLedgerCustomer is not null)
            {
                // Refresh SelectedLedgerCustomer reference in case balance changed
                SelectedLedgerCustomer = LedgerCustomers.FirstOrDefault(c => c.Id == SelectedLedgerCustomer.Id);
                await LoadLedgerAsync().ConfigureAwait(true);
            }

            var timeNote = UseHourlyFilter ? $" [time {FromTime}–{ToTime}]" : string.Empty;
            StatusMessage = $"Loaded {Daily.Count} day(s), {ItemSales.Count} item(s), {Outstanding.Count} outstanding, {Suppliers.Count} supplier(s).{timeNote}";
        }
        finally { IsBusy = false; }
    }

    // ------------------------------------------------------------------
    //  Hourly (time-of-day) filtered variants of the sales queries.
    //  These narrow results to invoices whose local time-of-day is within
    //  [fromTime, toTime]. Handles overnight ranges (e.g. 22:00–06:00) too.
    // ------------------------------------------------------------------
    private static bool TryParseTime(string? value, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(value)) return false;
        return TimeSpan.TryParse(value.Trim(), out time);
    }

    private static string BuildTimeClause(TimeSpan from, TimeSpan to, string dateExpr)
    {
        // dateExpr is a SQL expression yielding local time as 'HH:MM'.
        // Overnight range (from > to) wraps past midnight.
        if (from <= to)
            return $"AND {dateExpr} BETWEEN @FT AND @TT";
        return $"AND ({dateExpr} >= @FT OR {dateExpr} <= @TT)";
    }

    private async Task<System.Collections.Generic.List<DailySalesSummary>> GetHourlyDailySummaryAsync(
        DateTime from, DateTime to, TimeSpan fromTime, TimeSpan toTime)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var timeClause = BuildTimeClause(fromTime, toTime, "strftime('%H:%M', InvoiceDate, 'localtime')");
        var sql = $@"
             SELECT date(InvoiceDate, 'localtime')         AS Date,
                    COUNT(*)                  AS InvoiceCount,
                    IFNULL(SUM(Subtotal),0)   AS Subtotal,
                    IFNULL(SUM(TaxAmount),0)  AS TaxTotal,
                    IFNULL(SUM(DiscountAmount),0) AS DiscountTotal,
                    IFNULL(SUM(GrandTotal),0) AS GrandTotal,
                    IFNULL(SUM(CASE WHEN PaymentMethod='Cash'  THEN PaidAmount ELSE 0 END),0) AS CashTotal,
                    IFNULL(SUM(CASE WHEN PaymentMethod='Credit' THEN (GrandTotal - PaidAmount) ELSE 0 END),0) AS CreditTotal
               FROM Invoices
              WHERE date(InvoiceDate, 'localtime') BETWEEN date(@F) AND date(@T)
                {timeClause}
              GROUP BY date(InvoiceDate, 'localtime')
              ORDER BY date(InvoiceDate, 'localtime') DESC;";
        var rows = await conn.QueryAsync<DailySalesSummary>(sql, new
        {
            F = from.ToString("yyyy-MM-dd"),
            T = to.ToString("yyyy-MM-dd"),
            FT = fromTime.ToString(@"hh\:mm"),
            TT = toTime.ToString(@"hh\:mm")
        }).ConfigureAwait(false);
        return rows.ToList();
    }

    private async Task<System.Collections.Generic.List<ItemSalesRow>> GetHourlyItemSalesAsync(
        DateTime from, DateTime to, TimeSpan fromTime, TimeSpan toTime, int limit)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var timeClause = BuildTimeClause(fromTime, toTime, "strftime('%H:%M', i.InvoiceDate, 'localtime')");
        var sql = $@"
            SELECT ii.MedicineId      AS MedicineId,
                   ii.MedicineName    AS MedicineName,
                   SUM(ii.Quantity)   AS QuantitySold,
                   SUM(ii.LineTotal)  AS GrossTotal,
                   SUM(ii.TaxAmount)  AS TaxCollected
              FROM InvoiceItems ii
              JOIN Invoices i ON i.Id = ii.InvoiceId
             WHERE date(i.InvoiceDate, 'localtime') BETWEEN date(@F) AND date(@T)
                {timeClause}
             GROUP BY ii.MedicineId, ii.MedicineName
             ORDER BY GrossTotal DESC
             LIMIT @L;";
        var rows = await conn.QueryAsync<ItemSalesRow>(sql, new
        {
            F = from.ToString("yyyy-MM-dd"),
            T = to.ToString("yyyy-MM-dd"),
            FT = fromTime.ToString(@"hh\:mm"),
            TT = toTime.ToString(@"hh\:mm"),
            L = limit
        }).ConfigureAwait(false);
        return rows.ToList();
    }
}
