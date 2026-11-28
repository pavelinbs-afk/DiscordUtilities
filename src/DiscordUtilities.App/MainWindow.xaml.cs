using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DiscordUtilities.App.Models;
using DiscordUtilities.App.Services;
using DiscordUtilities.Core.Discord;
using DiscordUtilities.Core.Network;
using DiscordUtilities.Core.Options;
using DiscordUtilities.MediaCache;
using DiscordUtilities.Translation;

namespace DiscordUtilities.App;

public partial class MainWindow : Window
{
    private readonly MediaCacheOptions _mediaOptions;
    private readonly TranslationOptions _translationOptions;
    private readonly MediaCacheHostedService _mediaHost;
    private readonly GifOcrIndexerService _ocrIndexer;
    private readonly Func<ITranslationService> _reloadTranslation;
    private readonly DispatcherTimer _statsTimer;

    public MainWindow(
        MediaCacheOptions mediaOptions,
        TranslationOptions translationOptions,
        MediaCacheHostedService mediaHost,
        GifOcrIndexerService ocrIndexer,
        Func<ITranslationService> reloadTranslation,
        string hotkeyDisplayName)
    {
        InitializeComponent();

        _mediaOptions = mediaOptions;
        _translationOptions = translationOptions;
        _mediaHost = mediaHost;
        _ocrIndexer = ocrIndexer;
        _reloadTranslation = reloadTranslation;

        HotkeyHintText.Text = $"Перевод выделенного текста: {hotkeyDisplayName}";

        CacheEnabledCheck.IsChecked = mediaOptions.Enabled;
        PrefetchCheck.IsChecked = mediaOptions.PrefetchWhenGoodNetwork;
        OcrEnabledCheck.IsChecked = mediaOptions.OcrEnabled;
        TranslateEnabledCheck.IsChecked = translationOptions.Enabled;
        TargetLangBox.Text = translationOptions.TargetLanguage;
        LibreUrlBox.Text = translationOptions.LibreTranslateUrl;
        ProviderCombo.SelectedIndex = translationOptions.Provider.Equals("LibreTranslate", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        CacheEnabledCheck.Checked += (_, _) => mediaOptions.Enabled = true;
        CacheEnabledCheck.Unchecked += (_, _) => mediaOptions.Enabled = false;
        PrefetchCheck.Checked += (_, _) => mediaOptions.PrefetchWhenGoodNetwork = true;
        PrefetchCheck.Unchecked += (_, _) => mediaOptions.PrefetchWhenGoodNetwork = false;
        OcrEnabledCheck.Checked += (_, _) => mediaOptions.OcrEnabled = true;
        OcrEnabledCheck.Unchecked += (_, _) => mediaOptions.OcrEnabled = false;
        TranslateEnabledCheck.Checked += (_, _) => translationOptions.Enabled = true;
        TranslateEnabledCheck.Unchecked += (_, _) => translationOptions.Enabled = false;

        TargetLangBox.LostFocus += (_, _) =>
        {
            translationOptions.TargetLanguage = TargetLangBox.Text.Trim();
            _reloadTranslation();
        };
        LibreUrlBox.LostFocus += (_, _) =>
        {
            translationOptions.LibreTranslateUrl = LibreUrlBox.Text.Trim();
            _reloadTranslation();
        };
        ProviderCombo.SelectionChanged += (_, _) =>
        {
            translationOptions.Provider = ProviderCombo.SelectedIndex == 1 ? "LibreTranslate" : "Google";
            _reloadTranslation();
        };

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statsTimer.Tick += (_, _) => RefreshStats();
        _statsTimer.Start();
        RefreshStats();
    }

    private void RefreshStats()
    {
        var quality = _mediaHost.Network.Current switch
        {
            NetworkQuality.Good => "хороший",
            NetworkQuality.Poor => "слабый",
            _ => "измеряется…"
        };

        NetworkStatusText.Text =
            $"Сеть: {quality}  |  ping {_mediaHost.Network.LastLatencyMs:0} ms  |  ~{_mediaHost.Network.LastMbps:0.0} Mbps";

        var proxy = _mediaHost.Proxy;
        if (proxy is null)
            CacheStatsText.Text = "Прокси не запущен.";
        else
        {
            var cache = proxy.Cache;
            CacheStatsText.Text =
                $"Кэш: {FormatBytes(cache.TotalBytes)} / {cache.EntryCount} файлов  |  " +
                $"хиты {cache.Hits}, промахи {cache.Misses}  |  сэкономлено {FormatBytes(cache.SavedBytes)}  |  " +
                $"порт {proxy.Port}";
        }

        OcrStatusText.Text = _ocrIndexer.IsAvailable
            ? $"OCR: {_ocrIndexer.Status}"
            : "OCR: недоступен — установите языковой пакет OCR в параметрах Windows";
    }

    private void LaunchDiscord_Click(object sender, RoutedEventArgs e)
    {
        var proxy = _mediaHost.Proxy;
        if (proxy is null)
        {
            MessageBox.Show("Сначала включите кэш медиа и перезапустите Discord Utilities.", "Discord Utilities");
            return;
        }

        if (!proxy.Authority.IsRootInstalled())
            proxy.Authority.InstallRoot();

        if (DiscordLocator.IsDiscordRunning())
        {
            var result = MessageBox.Show(
                "Discord уже запущен. Закройте его и запустите снова через эту кнопку, иначе прокси-кэш не подключится.\n\nВсё равно попробовать запустить ещё один экземпляр?",
                "Discord Utilities",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;
        }

        var process = DiscordLocator.LaunchWithProxy("127.0.0.1", proxy.Port);
        if (process is null)
        {
            MessageBox.Show("Не найден Discord.exe. Установите Discord Desktop.", "Discord Utilities");
            return;
        }

        MessageBox.Show(
            "Discord запущен через локальный кэш-прокси.\nGIF и картинки будут сохраняться на диск и отдаваться без повторной загрузки.",
            "Discord Utilities");
    }

    private void InstallCert_Click(object sender, RoutedEventArgs e)
    {
        var proxy = _mediaHost.Proxy;
        if (proxy is null)
        {
            MessageBox.Show("Прокси не запущен.", "Discord Utilities");
            return;
        }

        try
        {
            proxy.Authority.InstallRoot();
            MessageBox.Show(
                "Локальный сертификат установлен в хранилище текущего пользователя.\nОн нужен, чтобы Discord доверял кэширующему прокси для HTTPS-медиа.",
                "Discord Utilities");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось установить сертификат: " + ex.Message, "Discord Utilities");
        }
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        _mediaHost.Proxy?.Cache.Clear();
        _ocrIndexer.Index?.Clear();
        GifResultsList.ItemsSource = null;
        RefreshStats();
    }

    private void Reindex_Click(object sender, RoutedEventArgs e)
    {
        _ocrIndexer.ReindexAll();
        GifSearchStatusText.Text = "Переиндексация поставлена в очередь.";
        RefreshStats();
    }

    private void GifSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            SearchGif_Click(sender, e);
    }

    private void SearchGif_Click(object sender, RoutedEventArgs e)
    {
        var query = GifSearchBox.Text.Trim();
        if (query.Length < 2)
        {
            GifSearchStatusText.Text = "Введите хотя бы 2 символа.";
            return;
        }

        var cache = _mediaHost.Proxy?.Cache;
        if (cache is null)
        {
            GifSearchStatusText.Text = "Кэш не запущен.";
            return;
        }

        var hits = _ocrIndexer.Search(query);
        var items = new List<GifSearchResultItem>();

        foreach (var hit in hits)
        {
            if (!cache.TryGetEntry(hit.Key, out var entry))
                continue;

            var temp = cache.ExportToTemp(entry);
            if (temp is null)
                continue;

            items.Add(new GifSearchResultItem
            {
                Key = hit.Key,
                FileName = hit.FileName,
                Text = hit.Text,
                Format = hit.Format,
                TempPath = temp,
                Preview = TryLoadPreview(temp),
                // score shown via Meta override below
            });
        }

        // Update Meta with score — recreate with score in text via local function result list
        GifResultsList.ItemsSource = items.Select((item, i) => new GifSearchResultItem
        {
            Key = item.Key,
            FileName = item.FileName,
            Text = item.Text,
            Format = $"{item.Format} · совпадение #{i + 1}",
            TempPath = item.TempPath,
            Preview = item.Preview
        }).ToList();

        GifSearchStatusText.Text = items.Count == 0
            ? "Ничего не найдено. Откройте больше GIF в Discord через кэш или нажмите «Переиндексировать»."
            : $"Найдено: {items.Count}";
    }

    private void OpenGif_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GifSearchResultItem item })
            return;

        if (!File.Exists(item.TempPath))
        {
            MessageBox.Show("Файл не найден.", "Discord Utilities");
            return;
        }

        Process.Start(new ProcessStartInfo(item.TempPath) { UseShellExecute = true });
    }

    private void OpenGifFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GifSearchResultItem item })
            return;

        if (!File.Exists(item.TempPath))
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.TempPath}\"")
        {
            UseShellExecute = true
        });
    }

    private void CopyGif_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GifSearchResultItem item })
            return;

        try
        {
            var files = new System.Collections.Specialized.StringCollection { item.TempPath };
            Clipboard.SetFileDropList(files);
            GifSearchStatusText.Text = "Файл скопирован — можно вставить в Discord (Ctrl+V).";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось скопировать: " + ex.Message, "Discord Utilities");
        }
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e) => Hide();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private static BitmapImage? TryLoadPreview(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var frames = GifFrameExtractor.ExtractPngFrames(bytes, maxFrames: 1);
            if (frames.Count == 0)
            {
                // fallback: load file directly if static image
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.DecodePixelWidth = 88;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }

            using var ms = new MemoryStream(frames[0]);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = ms;
            image.DecodePixelWidth = 88;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
    }
}
