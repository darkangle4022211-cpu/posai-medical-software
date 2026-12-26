using System.Threading.Tasks;
using POSAI.Core.DTOs;
using POSAI.Services.Settings;

namespace POSAI.Services.Printing;

/// <summary>
/// High-level entry point: <c>PrintAsync</c> turns a <see cref="Receipt"/>
/// into ESC/POS bytes and pushes them to the configured 58mm thermal
/// printer. <c>PreviewAsync</c> returns the bytes for an in-app preview
/// (used by the BillingCounter's "preview receipt" button if you wire it).
/// </summary>
public interface IReceiptPrinter
{
    Task<bool>     PrintAsync(Receipt receipt, string? printerName = null);
    Task<byte[]>   BuildBytesAsync(Receipt receipt);
}

public sealed class ReceiptPrinter : IReceiptPrinter
{
    private readonly IEscPosPrinter  _escpos;
    private readonly ISettingsService _settings;

    public ReceiptPrinter(IEscPosPrinter escpos, ISettingsService settings)
    {
        _escpos   = escpos;
        _settings = settings;
    }

    public async Task<byte[]> BuildBytesAsync(Receipt receipt)
    {
        var sym = await _settings.GetCurrencySymbolAsync().ConfigureAwait(false);
        return _escpos.Build(receipt, sym);
    }

    public async Task<bool> PrintAsync(Receipt receipt, string? printerName = null)
    {
        var bytes = await BuildBytesAsync(receipt).ConfigureAwait(false);
        // Run on a background thread so the Win32 call never blocks the UI.
        return await Task.Run(() => RawPrinterHelper.SendBytesToPrinter(printerName, bytes)).ConfigureAwait(false);
    }
}
