using System.Net.Http;
using System.Windows;
using System.Windows.Interop;
using DiscordUtilities.App.Services;
using DiscordUtilities.Core.Network;
using DiscordUtilities.Core.Options;
using DiscordUtilities.Translation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DiscordUtilities.App;

public partial class App : Application
{
    private IHost? _host;
    private GlobalHotkeyService? _hotkeyService;
    private TrayIconManager? _tray;
    private ITranslationService? _translation;
    private TranslationPopupService? _popupService;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(config =>
            {
                config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
            })
            .ConfigureServices((context, services) =>
            {
                var appOptions = context.Configuration.Get<AppOptions>() ?? new AppOptions();
                services.AddSingleton(appOptions);
                services.AddSingleton(appOptions.MediaCache);
                services.AddSingleton(appOptions.Translation);
                services.AddSingleton(appOptions.Hotkey);

                services.AddSingleton(sp =>
                {
                    var media = sp.GetRequiredService<MediaCacheOptions>();
                    return new NetworkQualityMonitor(media.GoodLatencyMs, media.GoodDownloadMbps);
                });

                services.AddHttpClient("translation", client =>
                {
                    client.Timeout = TimeSpan.FromSeconds(20);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordUtilities/1.0");
                }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    AutomaticDecompression = System.Net.DecompressionMethods.All
                });

                services.AddSingleton<TranslationCache>();
                services.AddSingleton<ClipboardSelectionService>();
                services.AddSingleton<WindowsOcrService>();
                services.AddSingleton<MediaCacheHostedService>();
                services.AddSingleton<GifOcrIndexerService>();
                services.AddHostedService(sp => sp.GetRequiredService<MediaCacheHostedService>());
                services.AddHostedService(sp => sp.GetRequiredService<GifOcrIndexerService>());
            })
            .Build();

        await _host.StartAsync();

        var translationOptions = _host.Services.GetRequiredService<TranslationOptions>();
        var hotkeyOptions = _host.Services.GetRequiredService<HotkeyOptions>();
        var mediaOptions = _host.Services.GetRequiredService<MediaCacheOptions>();
        var mediaHost = _host.Services.GetRequiredService<MediaCacheHostedService>();
        var cache = _host.Services.GetRequiredService<TranslationCache>();
        var httpFactory = _host.Services.GetRequiredService<IHttpClientFactory>();
        var clipboard = _host.Services.GetRequiredService<ClipboardSelectionService>();

        ITranslationService ReloadTranslation()
        {
            _translation = TranslationServiceFactory.Create(
                httpFactory.CreateClient("translation"),
                translationOptions,
                cache);
            _popupService = new TranslationPopupService(clipboard, _translation, translationOptions);
            return _translation;
        }

        ReloadTranslation();

        var ocrIndexer = _host.Services.GetRequiredService<GifOcrIndexerService>();

        var mainWindow = new MainWindow(
            mediaOptions,
            translationOptions,
            mediaHost,
            ocrIndexer,
            ReloadTranslation,
            FormatHotkey(hotkeyOptions));

        // Need HWND for hotkey before Show
        var helper = new WindowInteropHelper(mainWindow);
        helper.EnsureHandle();

        _hotkeyService = new GlobalHotkeyService(helper.Handle, hotkeyOptions);
        _hotkeyService.HotkeyPressed += () =>
        {
            // На фоновом потоке, чтобы не блокировать WndProc и дождаться отпускания клавиш.
            _ = Task.Run(async () =>
            {
                try
                {
                    if (_popupService is not null)
                        await _popupService.TranslateSelectionAsync();
                }
                catch
                {
                    // ignore
                }
            });
        };

        _tray = new TrayIconManager(mainWindow);
        _tray.ShowStartupNotification(_hotkeyService.DisplayName);

        mainWindow.Hide();
    }

    private static string FormatHotkey(HotkeyOptions options)
    {
        var parts = new List<string>();
        if (options.Control) parts.Add("Ctrl");
        if (options.Shift) parts.Add("Shift");
        if (options.Alt) parts.Add("Alt");
        parts.Add(options.Key.Trim().ToUpperInvariant());
        return string.Join("+", parts);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _hotkeyService?.Dispose();
        _tray?.Dispose();

        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
