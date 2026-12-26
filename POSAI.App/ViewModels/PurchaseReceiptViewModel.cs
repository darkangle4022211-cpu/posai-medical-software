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
using POSAI.Core.Enums;
using POSAI.Data.Repositories;

namespace POSAI.App.ViewModels;

/// <summary>
/// Quick-purchase receipt: one screen, supplier + batch + qty + cost + MRP.
/// No PO/GRN workflow. Saves the new batch and logs a stock movement.
/// </summary>
public partial class PurchaseReceiptViewModel : ViewModelBase
{
    private readonly IMedicineRepository _meds;
    private readonly IBatchRepository    _batches;
    private readonly ISupplierRepository _suppliers;
    private readonly IStockMovementRepository _stock;
    private readonly Data.Database.SqliteConnectionFactory _factory;

    [ObservableProperty] private Supplier?      _supplier;
    [ObservableProperty] private Medicine?      _medicine;
    [ObservableProperty] private string         _batchNo = string.Empty;
    [ObservableProperty] private DateTime       _expiryDate = DateTime.Today.AddYears(2);
    [ObservableProperty] private int            _packs;
    [ObservableProperty] private int            _quantity;
    [ObservableProperty] private decimal        _purchasePrice;
    [ObservableProperty] private decimal        _mrp;
    [ObservableProperty] private string         _paymentMethod = "Cash";

    // Pieces-per-Pack display info
    [ObservableProperty] private int            _selectedPiecesPerPack = 1;
    [ObservableProperty] private string         _packInfoText = string.Empty;

    // Dialogue/overlay visibilities
    [ObservableProperty] private bool           _isAddingSupplier;
    [ObservableProperty] private bool           _isAddingMedicine;

    // Add Supplier Form
    [ObservableProperty] private string         _newSupplierName = string.Empty;
    [ObservableProperty] private string         _newSupplierContact = string.Empty;
    [ObservableProperty] private string         _newSupplierPhone = string.Empty;
    [ObservableProperty] private string         _newSupplierAddress = string.Empty;

    // Add Medicine Form
    [ObservableProperty] private string         _newMedicineName = string.Empty;
    [ObservableProperty] private string         _newMedicineBarcode = string.Empty;
    [ObservableProperty] private string         _newMedicineComposition = string.Empty;
    [ObservableProperty] private string         _newMedicineManufacturer = string.Empty;
    [ObservableProperty] private string         _newMedicineCategory = "Medical";
    [ObservableProperty] private decimal        _newMedicineTaxRatePct;
    [ObservableProperty] private int            _newMedicineReorderLevel = 10;
    [ObservableProperty] private int            _newMedicinePiecesPerPack = 1;

    public string[] Categories { get; } = { "Medical", "Cosmetics", "Nursing" };

    public ObservableCollection<Supplier> Suppliers { get; } = new();
    public ObservableCollection<Medicine> Medicines { get; } = new();
    public ObservableCollection<LowStockRow> LowStock { get; } = new();
    public ObservableCollection<PurchaseLineItem> Items { get; } = new();

    public decimal TotalCost => Items.Sum(x => x.TotalCost);

    public PurchaseReceiptViewModel(
        IMedicineRepository meds, IBatchRepository batches,
        ISupplierRepository suppliers, IStockMovementRepository stock,
        Data.Database.SqliteConnectionFactory factory)
    {
        _meds = meds; _batches = batches; _suppliers = suppliers; _stock = stock; _factory = factory;
    }

    public async Task InitializeAsync()
    {
        Suppliers.Clear();
        Medicines.Clear();
        foreach (var s in await _suppliers.GetAllActiveAsync().ConfigureAwait(true)) Suppliers.Add(s);
        foreach (var m in await _meds.GetAllActiveAsync().ConfigureAwait(true))     Medicines.Add(m);
        await RefreshLowStockAsync().ConfigureAwait(true);
        StatusMessage = "Ready. Pick a supplier and a medicine, then fill the batch details.";
    }

    // --- Pieces-per-Pack auto-calculation ---
    partial void OnMedicineChanged(Medicine? value)
    {
        if (value is not null && value.PiecesPerPack > 1)
        {
            SelectedPiecesPerPack = value.PiecesPerPack;
            PackInfoText = $"1 pack = {value.PiecesPerPack} pcs";
        }
        else
        {
            SelectedPiecesPerPack = 1;
            PackInfoText = string.Empty;
        }
        Packs = 0;
        Quantity = 0;
    }

    partial void OnPacksChanged(int value)
    {
        if (SelectedPiecesPerPack > 1)
        {
            Quantity = value * SelectedPiecesPerPack;
        }
    }

    /// <summary>True when the selected medicine has a pack-size configured (PiecesPerPack > 1).</summary>
    public bool IsPackMode => SelectedPiecesPerPack > 1;

    partial void OnSelectedPiecesPerPackChanged(int value)
    {
        OnPropertyChanged(nameof(IsPackMode));
    }

    public async Task RefreshLowStockAsync()
    {
        LowStock.Clear();
        var list = await _stock.GetLowStockAsync().ConfigureAwait(true);
        foreach (var r in list) LowStock.Add(r);
    }

    [RelayCommand]
    public void ShowAddSupplier()
    {
        NewSupplierName = string.Empty;
        NewSupplierContact = string.Empty;
        NewSupplierPhone = string.Empty;
        NewSupplierAddress = string.Empty;
        IsAddingSupplier = true;
    }

    [RelayCommand]
    public void HideAddSupplier() => IsAddingSupplier = false;

    [RelayCommand]
    public async Task SaveNewSupplierAsync()
    {
        if (string.IsNullOrWhiteSpace(NewSupplierName))
        {
            StatusMessage = "Supplier Name is required.";
            return;
        }

        try
        {
            var s = new Supplier
            {
                Name = NewSupplierName.Trim(),
                ContactPerson = NewSupplierContact.Trim(),
                Phone = NewSupplierPhone.Trim(),
                Address = NewSupplierAddress.Trim(),
                IsActive = true
            };
            var id = await _suppliers.InsertAsync(s).ConfigureAwait(true);
            s.Id = id;

            Suppliers.Clear();
            foreach (var sup in await _suppliers.GetAllActiveAsync().ConfigureAwait(true)) 
                Suppliers.Add(sup);

            Supplier = Suppliers.FirstOrDefault(x => x.Id == id);
            IsAddingSupplier = false;
            StatusMessage = $"Supplier '{s.Name}' created and selected.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to create supplier: " + ex.Message;
        }
    }

    [RelayCommand]
    public void ShowAddMedicine()
    {
        NewMedicineName = string.Empty;
        NewMedicineBarcode = string.Empty;
        NewMedicineComposition = string.Empty;
        NewMedicineManufacturer = string.Empty;
        NewMedicineCategory = "Medical";
        NewMedicineTaxRatePct = 0;
        NewMedicineReorderLevel = 10;
        NewMedicinePiecesPerPack = 1;
        IsAddingMedicine = true;
    }

    [RelayCommand]
    public void HideAddMedicine() => IsAddingMedicine = false;

    [RelayCommand]
    public async Task SaveNewMedicineAsync()
    {
        if (string.IsNullOrWhiteSpace(NewMedicineName))
        {
            StatusMessage = "Medicine Name is required.";
            return;
        }

        try
        {
            var m = new Medicine
            {
                Name = NewMedicineName?.Trim() ?? string.Empty,
                Barcode = NewMedicineBarcode?.Trim() ?? string.Empty,
                Composition = NewMedicineComposition?.Trim() ?? string.Empty,
                Manufacturer = NewMedicineManufacturer?.Trim() ?? string.Empty,
                Category = NewMedicineCategory,
                PiecesPerPack = NewMedicinePiecesPerPack > 0 ? NewMedicinePiecesPerPack : 1,
                TaxRatePct = NewMedicineTaxRatePct,
                ReorderLevel = NewMedicineReorderLevel,
                IsActive = true
            };
            var id = await _meds.InsertAsync(m).ConfigureAwait(true);
            m.Id = id;

            Medicines.Clear();
            foreach (var med in await _meds.GetAllActiveAsync().ConfigureAwait(true)) 
                Medicines.Add(med);

            Medicine = Medicines.FirstOrDefault(x => x.Id == id);
            IsAddingMedicine = false;
            StatusMessage = $"Medicine '{m.Name}' created and selected.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to create medicine: " + ex.Message;
        }
    }

    [RelayCommand]
    public void AddLineItem()
    {
        if (Medicine is null)                  { StatusMessage = "Pick a medicine first."; return; }
        if (string.IsNullOrWhiteSpace(BatchNo)) { StatusMessage = "Batch number is required."; return; }
        if (IsPackMode && Packs <= 0)           { StatusMessage = "Enter the number of packs."; return; }
        if (Quantity <= 0)                      { StatusMessage = "Quantity must be > 0."; return; }
        if (PurchasePrice < 0m)                 { StatusMessage = "Purchase Price cannot be negative."; return; }
        if (Mrp <= 0m)                          { StatusMessage = "MRP is required."; return; }
        if (Mrp < PurchasePrice)                { StatusMessage = "MRP cannot be less than Cost Price."; return; }

        var item = new PurchaseLineItem
        {
            MedicineId    = Medicine.Id,
            MedicineName  = Medicine.Name,
            BatchNo       = BatchNo.Trim(),
            ExpiryDate    = ExpiryDate.Date,
            Packs         = IsPackMode ? Packs : 0,
            PiecesPerPack = SelectedPiecesPerPack,
            Quantity      = Quantity,
            PurchasePrice = PurchasePrice,
            Mrp           = Mrp
        };

        Items.Add(item);

        // Reset medicine inputs for the next entry
        Medicine      = null;
        BatchNo       = string.Empty;
        Packs         = 0;
        Quantity      = 0;
        PurchasePrice = 0m;
        Mrp           = 0m;

        StatusMessage = IsPackMode
            ? $"Added {item.Packs} pack(s) ({item.Quantity} pcs) of {item.MedicineName} to receipt."
            : $"Added {item.Quantity} x {item.MedicineName} to receipt.";
        OnPropertyChanged(nameof(TotalCost));
    }

    [RelayCommand]
    public void RemoveLineItem(PurchaseLineItem item)
    {
        if (item is not null)
        {
            Items.Remove(item);
            StatusMessage = $"Removed {item.MedicineName} from receipt.";
            OnPropertyChanged(nameof(TotalCost));
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (Items.Count == 0) { StatusMessage = "No items added to the purchase receipt."; return; }

        IsBusy = true;
        try
        {
            await using var conn = await _factory.OpenAsync().ConfigureAwait(true);
            await using var tx   = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync().ConfigureAwait(true);
            try
            {
                decimal totalCostSum = 0;

                foreach (var item in Items)
                {
                    const string chkSql = "SELECT * FROM Batches WHERE MedicineId = @MedId AND BatchNo = @No COLLATE NOCASE LIMIT 1;";
                    var existingBatch = await conn.QuerySingleOrDefaultAsync<Batch>(chkSql, new { MedId = item.MedicineId, No = item.BatchNo.Trim() }, tx).ConfigureAwait(true);
                    
                    int batchId;
                    if (existingBatch is not null)
                    {
                        existingBatch.QuantityOnHand += item.Quantity;
                        existingBatch.PurchasePrice = item.PurchasePrice;
                        existingBatch.MRP = item.Mrp;
                        existingBatch.PaymentMethod = PaymentMethod;
                        existingBatch.UpdatedAt = DateTime.UtcNow;
                        await _batches.UpdateAsync(conn, tx, existingBatch).ConfigureAwait(true);
                        batchId = existingBatch.Id;
                    }
                    else
                    {
                        var b = new Batch
                        {
                            MedicineId     = item.MedicineId,
                            SupplierId     = Supplier?.Id,
                            BatchNo        = item.BatchNo.Trim(),
                            ExpiryDate     = item.ExpiryDate.Date,
                            QuantityOnHand = item.Quantity,
                            PurchasePrice  = item.PurchasePrice,
                            MRP            = item.Mrp,
                            PaymentMethod  = PaymentMethod
                        };
                        batchId = await _batches.InsertAsync(conn, tx, b).ConfigureAwait(true);
                    }

                    const string insMove = @"
                        INSERT INTO StockMovements
                            (MedicineId, BatchId, MovementType, QuantityDelta, ReferenceType, ReferenceId, Notes, MovedAt)
                        VALUES
                            (@M, @B, @T, @D, @R, @I, @N, datetime('now'));";
                    await conn.ExecuteAsync(insMove, new
                    {
                        M = item.MedicineId,
                        B = batchId,
                        T = StockMovementType.Purchase.ToString(),
                        D = item.Quantity,
                        R = StockReferenceType.Purchase.ToString(),
                        I = (int?)null,
                        N = $"Purchase from {Supplier?.Name ?? "(no supplier)"} (Payment: {PaymentMethod})"
                    }, tx).ConfigureAwait(true);

                    totalCostSum += item.Quantity * item.PurchasePrice;
                }

                if (PaymentMethod == "Credit" && Supplier is not null)
                {
                    const string sqlUpd = "UPDATE Suppliers SET CurrentBalance = CurrentBalance + @Amt WHERE Id = @Id;";
                    await conn.ExecuteAsync(sqlUpd, new { Amt = totalCostSum, Id = Supplier.Id }, tx).ConfigureAwait(true);
                }

                await tx.CommitAsync().ConfigureAwait(true);
                await RefreshLowStockAsync().ConfigureAwait(true);
                
                StatusMessage = $"Saved purchase receipt: {Items.Count} items, Total: Rs. {totalCostSum:N2}.";
                Items.Clear();
                OnPropertyChanged(nameof(TotalCost));
            }
            catch
            {
                try { await tx.RollbackAsync().ConfigureAwait(true); } catch { }
                throw;
            }
        }
        catch (Exception ex) { StatusMessage = "Save failed: " + ex.Message; }
        finally { IsBusy = false; }
    }
}

public class PurchaseLineItem
{
    public int      MedicineId    { get; set; }
    public string   MedicineName  { get; set; } = string.Empty;
    public string   BatchNo       { get; set; } = string.Empty;
    public DateTime ExpiryDate    { get; set; }
    public int      Packs         { get; set; }
    public int      PiecesPerPack { get; set; } = 1;
    public int      Quantity      { get; set; }
    public decimal  PurchasePrice { get; set; }
    public decimal  Mrp           { get; set; }
    public decimal  TotalCost     => Quantity * PurchasePrice;
    public string   PackDisplay   => Packs > 0 ? $"{Packs} × {PiecesPerPack}" : "—";
}
