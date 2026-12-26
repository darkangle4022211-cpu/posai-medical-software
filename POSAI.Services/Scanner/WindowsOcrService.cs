using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace POSAI.Services.Scanner;

public static class WindowsOcrService
{
    public static async Task<string> ExtractTextFromImageBytesAsync(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0) return string.Empty;

        try
        {
            using var ms = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(ms);
            writer.WriteBytes(imageBytes);
            await writer.StoreAsync().AsTask().ConfigureAwait(false);
            await writer.FlushAsync().AsTask().ConfigureAwait(false);
            writer.DetachStream();
            ms.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(ms).AsTask().ConfigureAwait(false);
            
            // Convert to Bgra8 + respect phone camera EXIF portrait orientation
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb).AsTask().ConfigureAwait(false);

            var ocrEngine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")) 
                            ?? OcrEngine.TryCreateFromUserProfileLanguages();

            if (ocrEngine == null && OcrEngine.AvailableRecognizerLanguages.Count > 0)
            {
                ocrEngine = OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]);
            }

            if (ocrEngine == null) return string.Empty;

            var ocrResult = await ocrEngine.RecognizeAsync(softwareBitmap).AsTask().ConfigureAwait(false);
            if (ocrResult == null || string.IsNullOrWhiteSpace(ocrResult.Text)) return string.Empty;

            return ocrResult.Text;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Windows OCR Error: {ex.Message}");
            return string.Empty;
        }
    }
}

