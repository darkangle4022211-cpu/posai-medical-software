using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using POSAI.Core.DTOs;
using POSAI.Services.Settings;

namespace POSAI.Services.Printing;

/// <summary>
/// ESC/POS byte-stream builder for 58mm thermal receipt printers
/// (Xprinter XP-58, Epson TM-T82, generic Chinese 58mm). Default line
/// width is 32 characters; printer auto-wraps.
/// </summary>
public interface IEscPosPrinter
{
    byte[] Build(Receipt receipt, string currencySymbol);
}

public sealed class EscPosPrinter : IEscPosPrinter
{
    // ESC/POS command bytes
    private static readonly byte[] ESC_INIT      = { 0x1B, 0x40 };                       // ESC @ — reset
    private static readonly byte[] ESC_LEFT      = { 0x1B, 0x61, 0x00 };                  // align left
    private static readonly byte[] ESC_CENTER    = { 0x1B, 0x61, 0x01 };                  // align center
    private static readonly byte[] ESC_RIGHT     = { 0x1B, 0x61, 0x02 };                  // align right
    private static readonly byte[] ESC_BOLD_ON   = { 0x1B, 0x45, 0x01 };
    private static readonly byte[] ESC_BOLD_OFF  = { 0x1B, 0x45, 0x00 };
    private static readonly byte[] ESC_DBL_ON    = { 0x1D, 0x21, 0x11 };                  // double-width + double-height
    private static readonly byte[] ESC_DBL_OFF   = { 0x1D, 0x21, 0x00 };
    private static readonly byte[] ESC_FEED_CUT  = { 0x1B, 0x64, 0x05, 0x1D, 0x56, 0x42, 0x00 }; // feed 5 + full cut

    private const int LineWidth = 32;

    public byte[] Build(Receipt r, string currencySymbol)
    {
        var sb = new StringBuilder();
        void Header()  { sb.Append(Encoding.UTF8.GetString(ESC_INIT)); }
        void Left()    { sb.Append(Encoding.UTF8.GetString(ESC_LEFT)); }
        void Center()  { sb.Append(Encoding.UTF8.GetString(ESC_CENTER)); }
        void Right()   { sb.Append(Encoding.UTF8.GetString(ESC_RIGHT)); }
        void BoldOn()  { sb.Append(Encoding.UTF8.GetString(ESC_BOLD_ON)); }
        void BoldOff() { sb.Append(Encoding.UTF8.GetString(ESC_BOLD_OFF)); }
        void DblOn()   { sb.Append(Encoding.UTF8.GetString(ESC_DBL_ON)); }
        void DblOff()  { sb.Append(Encoding.UTF8.GetString(ESC_DBL_OFF)); }
        void Line()    { sb.Append("\n"); }
        void Divider(char c) { sb.Append(DividerStr(c, LineWidth)); }

        Header();
        Center(); DblOn(); BoldOn();
        sb.Append(SafeText(r.StoreName, LineWidth)); Line();
        DblOff(); BoldOff();

        if (!string.IsNullOrWhiteSpace(r.StoreAddress))
        { Center(); sb.Append(SafeText(r.StoreAddress!, LineWidth)); Line(); }
        if (!string.IsNullOrWhiteSpace(r.StorePhone))
        { Center(); sb.Append("Ph: ").Append(SafeText(r.StorePhone!, LineWidth - 4)); Line(); }
        if (!string.IsNullOrWhiteSpace(r.TaxId))
        { Center(); sb.Append("Tax ID: ").Append(SafeText(r.TaxId!, LineWidth - 9)); Line(); }

        Center(); Divider('-'); Line();
        Left();
        sb.Append("Invoice: ").Append(r.InvoiceNo).Append('\n');
        sb.Append("Date:    ").Append(r.InvoiceDate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append('\n');
        if (!string.IsNullOrWhiteSpace(r.CustomerName))
            sb.Append("Customer: ").Append(SafeText(r.CustomerName!, LineWidth - 10)).Append('\n');
        Divider('-'); Line();

        foreach (var item in r.Items)
        {
            // line 1: name (truncated/wrapped)
            sb.Append(SafeText(item.Name, LineWidth)).Append('\n');
            // line 2: qty x price ... total
            var left  = $"  {item.Quantity} x {currencySymbol}{item.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture)}";
            var right = $"{currencySymbol}{item.LineTotal.ToString("0.00", CultureInfo.InvariantCulture)}";
            sb.Append(PadRight(left, LineWidth - right.Length)).Append(right).Append('\n');
            if (!string.IsNullOrWhiteSpace(item.BatchNo))
                sb.Append("  Batch: ").Append(SafeText(item.BatchNo!, LineWidth - 9));
            if (item.Expiry.HasValue)
            {
                sb.Append("  Exp: ").Append(item.Expiry.Value.ToString("yyyy-MM-dd"));
            }
            sb.Append('\n');
            if (item.TaxPct > 0)
            {
                sb.Append("  (incl ").Append(currencySymbol)
                  .Append(item.TaxPct.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append("% tax)").Append('\n');
            }
        }

        Divider('-'); Line();
        sb.Append(PadRight("Subtotal:", LineWidth - 12))
          .Append(currencySymbol).Append(r.Subtotal.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        if (r.DiscountTotal > 0)
        {
            sb.Append(PadRight("Discount:", LineWidth - 12))
              .Append("-").Append(currencySymbol).Append(r.DiscountTotal.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        }
        sb.Append(PadRight("Tax:", LineWidth - 12))
          .Append(currencySymbol).Append(r.TaxTotal.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        BoldOn();
        sb.Append(PadRight("TOTAL:", LineWidth - 12))
          .Append(currencySymbol).Append(r.GrandTotal.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        BoldOff();
        Divider('='); Line();
        sb.Append(PadRight("Paid (" + r.PaymentMethod + "):", LineWidth - 12))
          .Append(currencySymbol).Append(r.PaidAmount.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        if (r.BalanceDue > 0m)
        {
            BoldOn();
            sb.Append(PadRight("Balance Due:", LineWidth - 12))
              .Append(currencySymbol).Append(r.BalanceDue.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
            BoldOff();
        }
        Center();
        sb.Append("\n");
        if (!string.IsNullOrWhiteSpace(r.Footer))
        {
            sb.Append(SafeText(r.Footer!, LineWidth)); Line();
        }
        sb.Append("Thank you for your purchase!").Append('\n');
        sb.Append("\n\n\n");

        if (!string.IsNullOrWhiteSpace(r.FbrQrCodeData))
        {
            Center();
            Line();
            sb.Append("FBR Invoice Verification").Append('\n');
            var bodyBeforeQr = sb.ToString();
            sb.Clear();
            
            var qrBytes = BuildQrCodeBytes(r.FbrQrCodeData);
            var preBody = Encoding.UTF8.GetBytes(bodyBeforeQr);
            
            var cut = ESC_FEED_CUT;
            var result = new byte[preBody.Length + qrBytes.Length + cut.Length];
            Buffer.BlockCopy(preBody, 0, result, 0, preBody.Length);
            Buffer.BlockCopy(qrBytes, 0, result, preBody.Length, qrBytes.Length);
            Buffer.BlockCopy(cut, 0, result, preBody.Length + qrBytes.Length, cut.Length);
            return result;
        }
        else
        {
            var body = sb.ToString();
            var bodyBytes = Encoding.UTF8.GetBytes(body);
            var cut = ESC_FEED_CUT;
            var result = new byte[bodyBytes.Length + cut.Length];
            Buffer.BlockCopy(bodyBytes, 0, result, 0, bodyBytes.Length);
            Buffer.BlockCopy(cut, 0, result, bodyBytes.Length, cut.Length);
            return result;
        }
    }

    private static byte[] BuildQrCodeBytes(string data)
    {
        var dataBytes = Encoding.UTF8.GetBytes(data);
        var pL = (byte)((dataBytes.Length + 3) % 256);
        var pH = (byte)((dataBytes.Length + 3) / 256);

        var list = new List<byte>();

        // 1. QR Code Model 2
        list.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x04, 0x00, 0x31, 0x41, 0x32, 0x00 });
        // 2. Size (module size 6)
        list.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x43, 0x06 });
        // 3. Error correction level (M)
        list.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x45, 0x31 });
        // 4. Store data
        list.AddRange(new byte[] { 0x1D, 0x28, 0x6B, pL, pH, 0x31, 0x50, 0x30 });
        list.AddRange(dataBytes);
        // 5. Print QR Code
        list.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x51, 0x30 });
        
        // Add a line break after
        list.Add(0x0A);

        return list.ToArray();
    }

    // Helpers — used inline above
    private static string DividerStr(char c, int width) => new string(c, width);
    private static string PadRight(string s, int total) =>
        s.Length >= total ? s.Substring(0, total) : s + new string(' ', total - s.Length);
    private static string SafeText(string s, int max) =>
        s.Length <= max ? s : s.Substring(0, max);
}
