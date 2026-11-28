using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace DiscordUtilities.App.Services;

public sealed class WindowsOcrService
{
    private readonly OcrEngine? _engine;

    public bool IsAvailable => _engine is not null;

    public WindowsOcrService()
    {
        _engine = OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? TryLanguage("en-US")
                  ?? TryLanguage("ru")
                  ?? TryLanguage("ru-RU");
    }

    public async Task<string> RecognizeAsync(byte[] pngBytes, CancellationToken cancellationToken = default)
    {
        if (_engine is null || pngBytes.Length == 0)
            return string.Empty;

        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(pngBytes);
            await writer.StoreAsync().AsTask(cancellationToken);
            await writer.FlushAsync().AsTask(cancellationToken);
            writer.DetachStream();
        }

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancellationToken);

        // OCR требует Gray8 / Bgra8
        SoftwareBitmap bitmapForOcr = softwareBitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8
            && softwareBitmap.BitmapAlphaMode == BitmapAlphaMode.Premultiplied
            ? softwareBitmap
            : SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var result = await _engine.RecognizeAsync(bitmapForOcr).AsTask(cancellationToken);
        return result?.Text?.Trim() ?? string.Empty;
    }

    public async Task<string> RecognizeManyAsync(IEnumerable<byte[]> pngFrames, CancellationToken cancellationToken = default)
    {
        var parts = new List<string>();
        foreach (var frame in pngFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = await RecognizeAsync(frame, cancellationToken);
            if (!string.IsNullOrWhiteSpace(text))
                parts.Add(text);
        }

        if (parts.Count == 0)
            return string.Empty;

        // Склеиваем уникальные куски (кадры часто повторяют один и тот же текст)
        return string.Join(" | ", parts.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static OcrEngine? TryLanguage(string tag)
    {
        try
        {
            return OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
        }
        catch
        {
            return null;
        }
    }
}
