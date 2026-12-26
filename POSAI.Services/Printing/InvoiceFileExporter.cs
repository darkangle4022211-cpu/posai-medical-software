using System;
using System.IO;
using System.Text;
using POSAI.Core.DTOs;

namespace POSAI.Services.Printing;

public static class InvoiceFileExporter
{
    public static void Export(Receipt r, string? folderPath = null)
    {
        try
        {
            var rawInvoiceNo = r.InvoiceNo ?? "INV_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var invalidChars = Path.GetInvalidFileNameChars();
            var safeInvoiceNoBuilder = new StringBuilder();
            foreach (var ch in rawInvoiceNo)
            {
                if (Array.IndexOf(invalidChars, ch) < 0)
                    safeInvoiceNoBuilder.Append(ch);
                else
                    safeInvoiceNoBuilder.Append('_');
            }
            var safeInvoiceNo = safeInvoiceNoBuilder.ToString();
            var fileName = $"{safeInvoiceNo}.txt";

            var targetFolders = new List<string>();

            // 1. Explicit folder parameter
            if (!string.IsNullOrWhiteSpace(folderPath))
            {
                targetFolders.Add(folderPath);
            }

            // 2. Windows SpecialFolder.Desktop (handles OneDrive Desktop redirection)
            try
            {
                var desktop1 = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (!string.IsNullOrWhiteSpace(desktop1))
                {
                    targetFolders.Add(Path.Combine(desktop1, "POSAI sold out record"));
                }
            }
            catch { }

            // 3. UserProfile\Desktop (handles local non-OneDrive desktop)
            try
            {
                var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(userProfile))
                {
                    targetFolders.Add(Path.Combine(userProfile, "Desktop", "POSAI sold out record"));
                }
            }
            catch { }

            // 4. Local C:\POSAI\Sold Out Records
            targetFolders.Add(@"C:\POSAI\Sold Out Records");

            var sb = new StringBuilder();
            sb.AppendLine("==================================================");
            sb.AppendLine(CenterText(r.StoreName ?? "POSAI Pharmacy", 50));
            if (!string.IsNullOrEmpty(r.StoreAddress))
                sb.AppendLine(CenterText(r.StoreAddress, 50));
            if (!string.IsNullOrEmpty(r.StorePhone))
                sb.AppendLine(CenterText("Phone: " + r.StorePhone, 50));
            if (!string.IsNullOrEmpty(r.TaxId))
                sb.AppendLine(CenterText("Tax ID: " + r.TaxId, 50));
            sb.AppendLine("==================================================");
            sb.AppendLine($"Invoice No : {r.InvoiceNo}");
            sb.AppendLine($"Date       : {r.InvoiceDate:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Customer   : {r.CustomerName ?? "Walk-in"}");
            if (!string.IsNullOrEmpty(r.CustomerPhone))
                sb.AppendLine($"Phone      : {r.CustomerPhone}");
            sb.AppendLine("--------------------------------------------------");
            sb.AppendLine(string.Format("{0,-25} {1,5} {2,8} {3,8}", "Item", "Qty", "Price", "Total"));
            sb.AppendLine("--------------------------------------------------");
            foreach (var item in r.Items)
            {
                var name = item.Name;
                if (name.Length > 24) name = name.Substring(0, 21) + "...";
                sb.AppendLine(string.Format("{0,-25} {1,5} {2,8:N2} {3,8:N2}", name, item.Quantity, item.UnitPrice, item.LineTotal));
                if (!string.IsNullOrEmpty(item.BatchNo))
                {
                    sb.AppendLine($"  Batch: {item.BatchNo}  Exp: {item.Expiry:yyyy-MM-dd}");
                }
            }
            sb.AppendLine("--------------------------------------------------");
            sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "Subtotal", r.Subtotal));
            if (r.DiscountTotal > 0)
                sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "Discount", -r.DiscountTotal));
            if (r.TaxTotal > 0)
                sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "Tax Total", r.TaxTotal));
            sb.AppendLine("--------------------------------------------------");
            sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "GRAND TOTAL", r.GrandTotal));
            sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "Paid Amount", r.PaidAmount));
            sb.AppendLine(string.Format("{0,-30} {1,18:N2}", "Balance Due", r.BalanceDue));
            sb.AppendLine($"Payment    : {r.PaymentMethod}");
            sb.AppendLine("==================================================");
            sb.AppendLine(CenterText(r.Footer ?? "Thank you for your visit!", 50));
            sb.AppendLine("==================================================");

            string fileText = sb.ToString();

            foreach (var folder in targetFolders)
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var filePath = Path.Combine(folder, fileName);
                    File.WriteAllText(filePath, fileText, Encoding.UTF8);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to export invoice {r.InvoiceNo} to file: {ex}");
        }
    }

    private static string CenterText(string text, int width)
    {
        if (text.Length >= width) return text;
        int left = (width - text.Length) / 2;
        return new string(' ', left) + text;
    }
}
