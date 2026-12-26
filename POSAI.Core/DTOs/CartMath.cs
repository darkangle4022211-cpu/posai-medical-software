using System;
using System.Collections.Generic;
using System.Linq;
using POSAI.Core.Enums;

namespace POSAI.Core.DTOs;

/// <summary>Aggregations over a list of <see cref="CartLineDto"/>.</summary>
public static class CartMath
{
    public static decimal Subtotal(IReadOnlyCollection<CartLineDto> lines)
        => Math.Round(lines.Sum(l => l.LineSubtotal), 2);

    public static decimal PerLineDiscountTotal(IReadOnlyCollection<CartLineDto> lines)
        => Math.Round(lines.Sum(l => l.DiscountAmount), 2);

    public static decimal TaxableValue(IReadOnlyCollection<CartLineDto> lines)
        => Math.Round(lines.Sum(l => l.TaxableValue), 2);

    public static decimal TaxAmount(IReadOnlyCollection<CartLineDto> lines)
        => Math.Round(lines.Sum(l => l.TaxAmount), 2);

    public static decimal PreBillDiscountTotal(IReadOnlyCollection<CartLineDto> lines)
        => Math.Round(Subtotal(lines) - PerLineDiscountTotal(lines), 2);

    public static decimal BillDiscountAmount(IReadOnlyCollection<CartLineDto> lines, decimal billDiscountPct)
        => Math.Round(PreBillDiscountTotal(lines) * billDiscountPct / 100m, 2);

    public static decimal GrandTotal(IReadOnlyCollection<CartLineDto> lines, decimal billDiscountPct)
    {
        var after   = PreBillDiscountTotal(lines) - BillDiscountAmount(lines, billDiscountPct);
        var tax     = TaxAmount(lines); // tax was computed on taxable-value, keep it
        return Math.Round(after + tax, 2);
    }

    public static decimal DueAfterPayment(decimal grandTotal, decimal paid)
        => Math.Round(grandTotal - paid, 2);

    public static PaymentStatus Classify(decimal grandTotal, decimal paid, bool isCredit)
    {
        if (isCredit || paid <= 0m)                                return PaymentStatus.Credit;
        if (paid >= grandTotal)                                    return PaymentStatus.Paid;
        return PaymentStatus.Partial;
    }
}
