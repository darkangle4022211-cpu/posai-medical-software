using System;
using System.Collections.Generic;
using POSAI.Core.Enums;

namespace POSAI.Core.DTOs;

/// <summary>
/// One line on the active cart. Mirrors the visible state of the
/// <c>BillingCounterView</c> DataGrid. Serialised into <c>HeldBills.CartJson</c>
/// when the cashier parks the bill with F2.
/// </summary>
public class CartLineDto : System.ComponentModel.INotifyPropertyChanged
{
    private int _medicineId;
    private string _medicineName = string.Empty;
    private string? _barcode;
    private int? _batchId;
    private string? _batchNo;
    private DateTime? _expiryDate;
    private int _quantity = 1;
    private decimal _unitPrice;
    private decimal _discountPct;
    private decimal _taxRatePct;
    private bool _isManualItem;
    private bool _isUnmatchedItem;

    public int MedicineId
    {
        get => _medicineId;
        set => SetProperty(ref _medicineId, value);
    }
    public string MedicineName
    {
        get => _medicineName;
        set => SetProperty(ref _medicineName, value);
    }
    public string? Barcode
    {
        get => _barcode;
        set => SetProperty(ref _barcode, value);
    }
    public int? BatchId
    {
        get => _batchId;
        set => SetProperty(ref _batchId, value);
    }
    public string? BatchNo
    {
        get => _batchNo;
        set => SetProperty(ref _batchNo, value);
    }
    public DateTime? ExpiryDate
    {
        get => _expiryDate;
        set => SetProperty(ref _expiryDate, value);
    }
    public int Quantity
    {
        get => _quantity;
        set
        {
            if (SetProperty(ref _quantity, value))
            {
                RaiseDerivedPropertiesChanged();
            }
        }
    }
    public decimal UnitPrice
    {
        get => _unitPrice;
        set
        {
            if (SetProperty(ref _unitPrice, value))
            {
                RaiseDerivedPropertiesChanged();
            }
        }
    }
    public decimal DiscountPct
    {
        get => _discountPct;
        set
        {
            if (SetProperty(ref _discountPct, value))
            {
                RaiseDerivedPropertiesChanged();
            }
        }
    }
    public decimal TaxRatePct
    {
        get => _taxRatePct;
        set
        {
            if (SetProperty(ref _taxRatePct, value))
            {
                RaiseDerivedPropertiesChanged();
            }
        }
    }
    public bool IsManualItem
    {
        get => _isManualItem;
        set => SetProperty(ref _isManualItem, value);
    }
    public bool IsUnmatchedItem
    {
        get => _isUnmatchedItem;
        set => SetProperty(ref _isUnmatchedItem, value);
    }

    public decimal LineSubtotal   => Math.Round(UnitPrice * Quantity, 2);
    public decimal DiscountAmount => Math.Round(LineSubtotal * DiscountPct / 100m, 2);
    public decimal TaxableValue   => Math.Round(LineSubtotal - DiscountAmount, 2);
    public decimal TaxAmount      => Math.Round(TaxableValue * TaxRatePct / 100m, 2);
    public decimal LineTotal      => Math.Round(TaxableValue + TaxAmount, 2);

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
        return true;
    }

    private void RaiseDerivedPropertiesChanged()
    {
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LineSubtotal)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DiscountAmount)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(TaxableValue)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(TaxAmount)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LineTotal)));
    }
}

/// <summary>
/// One whole bill parked on F2 or being checked out. Owned by the
/// <c>BillingCounterViewModel</c>; persisted to <c>HeldBills</c> on hold,
/// mutated in memory during checkout, then converted into an
/// <c>Invoice</c> + <c>InvoiceItems</c> by the data layer.
/// </summary>
public class CartDto
{
    public int?                      CustomerId   { get; set; }
    public string?                   CustomerName { get; set; }
    public string?                   CustomerPhone{ get; set; }
    public decimal                   BillDiscountPct  { get; set; }     // bill-level discount
    public PaymentMethod             PaymentMethod   { get; set; } = PaymentMethod.Cash;
    public decimal                   PaidAmount      { get; set; }     // cash + card portions; rest is credit
    public string?                   Notes           { get; set; }
    public List<CartLineDto>         Lines           { get; set; } = new();
}
