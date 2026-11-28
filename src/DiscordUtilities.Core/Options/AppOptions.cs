namespace DiscordUtilities.Core.Options;

public sealed class AppOptions
{
    public MediaCacheOptions MediaCache { get; set; } = new();
    public TranslationOptions Translation { get; set; } = new();
    public HotkeyOptions Hotkey { get; set; } = new();
}

public sealed class MediaCacheOptions
{
    public bool Enabled { get; set; } = true;
    public int ProxyPort { get; set; } = 17443;
    public string CacheDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DiscordUtilities",
        "MediaCache");
    public long MaxCacheSizeBytes { get; set; } = 2L * 1024 * 1024 * 1024; // 2 GB
    public double GoodLatencyMs { get; set; } = 80;
    public double GoodDownloadMbps { get; set; } = 5;
    public bool PrefetchWhenGoodNetwork { get; set; } = true;
    public bool AutoLaunchDiscordWithProxy { get; set; } = false;
    public bool OcrEnabled { get; set; } = true;
    public int OcrMaxFrames { get; set; } = 3;
}

public sealed class TranslationOptions
{
    public bool Enabled { get; set; } = true;
    public string TargetLanguage { get; set; } = "ru";
    public string Provider { get; set; } = "Google";
    public string LibreTranslateUrl { get; set; } = "http://localhost:5000";
    public string? LibreTranslateApiKey { get; set; }
}

public sealed class HotkeyOptions
{
    public bool Control { get; set; } = true;
    public bool Shift { get; set; } = true;
    public bool Alt { get; set; } = false;
    public string Key { get; set; } = "T";
}
