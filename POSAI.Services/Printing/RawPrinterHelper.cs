using System;
using System.IO;
using System.Runtime.InteropServices;

namespace POSAI.Services.Printing;

/// <summary>
/// Minimal Win32 wrapper for sending raw bytes to a printer. ESC/POS printers
/// need raw data (no driver translation), so we use the documented
/// <c>OpenPrinter</c> + <c>StartDocPrinter</c> + <c>WritePrinter</c> path.
/// </summary>
public static class RawPrinterHelper
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOCINFOW
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
    }

    [DllImport("winspool.Drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool OpenPrinter(string szPrinter, out IntPtr hPrinter, IntPtr pd);

    [DllImport("winspool.Drv", EntryPoint = "ClosePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern int StartDocPrinter(IntPtr hPrinter, int level, ref DOCINFOW di);

    [DllImport("winspool.Drv", EntryPoint = "EndDocPrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "StartPagePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "EndPagePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "WritePrinter", SetLastError = true, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

    /// <summary>Send raw bytes to a named printer. Pass null/empty to use the Windows default or thermal printer.</summary>
    public static bool SendBytesToPrinter(string? printerName, byte[] data)
    {
        if (data is null || data.Length == 0) return false;
        
        if (string.IsNullOrWhiteSpace(printerName) || 
            printerName.Contains("PDF", StringComparison.OrdinalIgnoreCase) || 
            printerName.Contains("XPS", StringComparison.OrdinalIgnoreCase) ||
            printerName.Contains("Fax", StringComparison.OrdinalIgnoreCase))
        {
            printerName = GetDefaultPrinterName();
        }

        if (string.IsNullOrEmpty(printerName))
            throw new InvalidOperationException("No thermal printer found or default printer installed.");

        if (!OpenPrinter(printerName.Normalize(), out var hPrinter, IntPtr.Zero))
            throw new InvalidOperationException($"OpenPrinter failed for '{printerName}': {Marshal.GetLastWin32Error()}");

        try
        {
            var di = new DOCINFOW
            {
                pDocName  = "POSAI Receipt",
                pDataType = "RAW"
            };
            if (StartDocPrinter(hPrinter, 1, ref di) == 0)
                throw new InvalidOperationException("StartDocPrinter failed: " + Marshal.GetLastWin32Error());
            try
            {
                if (!StartPagePrinter(hPrinter))
                    throw new InvalidOperationException("StartPagePrinter failed: " + Marshal.GetLastWin32Error());
                try
                {
                    var unmanagedBytes = Marshal.AllocCoTaskMem(data.Length);
                    try
                    {
                        Marshal.Copy(data, 0, unmanagedBytes, data.Length);
                        if (!WritePrinter(hPrinter, unmanagedBytes, data.Length, out var written))
                            throw new InvalidOperationException("WritePrinter failed: " + Marshal.GetLastWin32Error());
                        return written == data.Length;
                    }
                    finally { Marshal.FreeCoTaskMem(unmanagedBytes); }
                }
                finally { EndPagePrinter(hPrinter); }
            }
            finally { EndDocPrinter(hPrinter); }
        }
        finally { ClosePrinter(hPrinter); }
    }

    public static string? GetDefaultPrinterName()
    {
        // 1. Scan installed printers for a thermal / POS / 58mm printer first
        try
        {
            foreach (string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
            {
                if (p.Contains("58", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("POS", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("Thermal", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("XP", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("Receipt", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("Zjiang", StringComparison.OrdinalIgnoreCase) ||
                    p.Contains("Epson", StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }
            }
        }
        catch { }

        // 2. Check System.Drawing.Printing.PrinterSettings for Windows Default Printer
        try
        {
            var ps = new System.Drawing.Printing.PrinterSettings();
            if (ps.IsValid && !string.IsNullOrWhiteSpace(ps.PrinterName))
            {
                return ps.PrinterName;
            }
        }
        catch { }

        // 3. Fallback to first non-virtual printer in InstalledPrinters
        try
        {
            foreach (string p in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
            {
                if (!p.Contains("PDF", StringComparison.OrdinalIgnoreCase) &&
                    !p.Contains("XPS", StringComparison.OrdinalIgnoreCase) &&
                    !p.Contains("Fax", StringComparison.OrdinalIgnoreCase) &&
                    !p.Contains("OneNote", StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }
            }
        }
        catch { }

        // 4. Win32 API GetDefaultPrinterW fallback
        try
        {
            var bufferSize = 512;
            var bytes = new byte[bufferSize * 2];
            if (GetDefaultPrinterW(bytes, ref bufferSize) && bufferSize > 0)
            {
                var name = System.Text.Encoding.Unicode.GetString(bytes, 0, bufferSize * 2).TrimEnd('\0');
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
        }
        catch { }

        return null;
    }

    [DllImport("winspool.Drv", EntryPoint = "GetDefaultPrinterW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    private static extern bool GetDefaultPrinterW(byte[] pszBuffer, ref int pcchBuffer);
}
