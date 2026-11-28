namespace DiscordUtilities.MediaCache;

public enum MediaFormat
{
    Unknown,
    Gif,
    Webp,
    Png,
    Jpeg,
    Mp4
}

public static class MediaFormatDetector
{
    public static MediaFormat Detect(ReadOnlySpan<byte> data, string? contentType = null)
    {
        if (data.Length >= 6 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F')
            return MediaFormat.Gif;

        if (data.Length >= 12 &&
            data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
            data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            return MediaFormat.Webp;

        if (data.Length >= 8 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            return MediaFormat.Png;

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return MediaFormat.Jpeg;

        if (data.Length >= 12 &&
            data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p')
            return MediaFormat.Mp4;

        contentType = contentType?.ToLowerInvariant() ?? "";
        if (contentType.Contains("gif")) return MediaFormat.Gif;
        if (contentType.Contains("webp")) return MediaFormat.Webp;
        if (contentType.Contains("png")) return MediaFormat.Png;
        if (contentType.Contains("jpeg") || contentType.Contains("jpg")) return MediaFormat.Jpeg;
        if (contentType.Contains("mp4")) return MediaFormat.Mp4;

        return MediaFormat.Unknown;
    }

    public static string ToExtension(MediaFormat format) => format switch
    {
        MediaFormat.Gif => ".gif",
        MediaFormat.Webp => ".webp",
        MediaFormat.Png => ".png",
        MediaFormat.Jpeg => ".jpg",
        MediaFormat.Mp4 => ".mp4",
        _ => ".bin"
    };

    /// <summary>
    /// OCR только для GIF — не индексируем PNG/JPEG (скриншоты, превью, вложения).
    /// </summary>
    public static bool IsOcrCandidate(MediaFormat format) => format == MediaFormat.Gif;

    public static bool IsGifSourceKey(string cacheKey)
    {
        // Явный .gif в URL/ключе
        if (cacheKey.Contains(".gif", StringComparison.OrdinalIgnoreCase))
            return true;

        // Tenor / Giphy часто отдают gif без расширения в path — но обычно host узнаваем
        return cacheKey.Contains("tenor.com", StringComparison.OrdinalIgnoreCase)
               || cacheKey.Contains("giphy.com", StringComparison.OrdinalIgnoreCase);
    }
}
