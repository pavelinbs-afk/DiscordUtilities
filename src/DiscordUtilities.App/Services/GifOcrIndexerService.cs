using System.IO;
using System.Threading.Channels;
using DiscordUtilities.Core.Options;
using DiscordUtilities.MediaCache;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscordUtilities.App.Services;

public sealed class GifOcrIndexerService : IHostedService, IDisposable
{
    private readonly MediaCacheOptions _options;
    private readonly MediaCacheHostedService _mediaHost;
    private readonly WindowsOcrService _ocr;
    private readonly ILogger<GifOcrIndexerService> _logger;
    private readonly Channel<CacheEntry> _queue = Channel.CreateUnbounded<CacheEntry>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private OcrTextIndex? _index;
    private Task? _worker;
    private int _pending;

    public OcrTextIndex? Index => _index;
    public bool IsAvailable => _ocr.IsAvailable;
    public int PendingCount => Volatile.Read(ref _pending);
    public string Status { get; private set; } = "ожидание…";

    public GifOcrIndexerService(
        MediaCacheOptions options,
        MediaCacheHostedService mediaHost,
        WindowsOcrService ocr,
        ILogger<GifOcrIndexerService> logger)
    {
        _options = options;
        _mediaHost = mediaHost;
        _ocr = ocr;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.OcrEnabled)
        {
            Status = "OCR выключен";
            return Task.CompletedTask;
        }

        if (!_ocr.IsAvailable)
        {
            Status = "Windows OCR недоступен (установите языковой пакет OCR)";
            _logger.LogWarning("Windows OCR engine is not available.");
            return Task.CompletedTask;
        }

        _index = new OcrTextIndex(_options.CacheDirectory);
        var purged = _index.PurgeNonGifEntries();
        if (purged > 0)
            _logger.LogInformation("Purged {Count} non-GIF entries from OCR index.", purged);

        _worker = Task.Run(() => WorkerAsync(_cts.Token));

        // Подпишемся, когда прокси уже мог стартовать.
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 50 && !_cts.IsCancellationRequested; i++)
            {
                var cache = _mediaHost.Proxy?.Cache;
                if (cache is not null)
                {
                    cache.ItemCached += OnItemCached;
                    EnqueueExisting(cache);
                    Status = $"GIF-индекс: {_index.IndexedWithText}/{_index.Count}";
                    return;
                }

                await Task.Delay(200, _cts.Token);
            }

            Status = "кэш ещё не запущен";
        }, _cts.Token);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cache = _mediaHost.Proxy?.Cache;
        if (cache is not null)
            cache.ItemCached -= OnItemCached;

        _cts.Cancel();
        _queue.Writer.TryComplete();
        if (_worker is not null)
        {
            try { await _worker; } catch { /* ignore */ }
        }
    }

    public IReadOnlyList<OcrSearchHit> Search(string query) =>
        _index?.Search(query) ?? [];

    public void ReindexAll()
    {
        var cache = _mediaHost.Proxy?.Cache;
        if (cache is null || _index is null)
            return;

        foreach (var entry in cache.GetEntries())
            TryEnqueue(entry, force: true);
    }

    private void OnItemCached(CacheEntry entry) => TryEnqueue(entry, force: false);

    private void EnqueueExisting(DiskMediaCache cache)
    {
        foreach (var entry in cache.GetEntries())
            TryEnqueue(entry, force: false);
    }

    private void TryEnqueue(CacheEntry entry, bool force)
    {
        if (_index is null)
            return;

        if (!force && !_index.NeedsIndexing(entry.Key, entry.FileName))
            return;

        if (!IsCandidate(entry))
            return;

        if (_queue.Writer.TryWrite(entry))
            Interlocked.Increment(ref _pending);
    }

    private static bool IsCandidate(CacheEntry entry)
    {
        // Строго GIF: не берём PNG/JPEG (скриншоты Win+Shift+S, превью ссылок, аватарки).
        if (Enum.TryParse<MediaFormat>(entry.Format, true, out var format) && format == MediaFormat.Gif)
            return true;

        var ct = entry.ContentType.ToLowerInvariant();
        if (ct.Contains("gif") && !ct.Contains("webp"))
            return true;

        return entry.Key.Contains(".gif", StringComparison.OrdinalIgnoreCase);
    }

    private async Task WorkerAsync(CancellationToken token)
    {
        try
        {
            await foreach (var entry in _queue.Reader.ReadAllAsync(token))
            {
                try
                {
                    Status = $"распознаю… (очередь {PendingCount})";
                    await IndexOneAsync(entry, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "OCR failed for {Key}", entry.Key);
                    // Не засоряем индекс не-GIF даже при ошибке.
                    if (Enum.TryParse<MediaFormat>(entry.Format, true, out var f) && f == MediaFormat.Gif)
                        _index?.Upsert(entry.Key, entry.FileName, string.Empty, MediaFormat.Gif);
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                    if (_index is not null)
                        Status = $"GIF-индекс: {_index.IndexedWithText}/{_index.Count}, очередь {PendingCount}";
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutdown
        }
    }

    private async Task IndexOneAsync(CacheEntry entry, CancellationToken token)
    {
        var cache = _mediaHost.Proxy?.Cache;
        if (cache is null || _index is null)
            return;

        var path = cache.GetFilePath(entry.FileName);
        if (!File.Exists(path))
            return;

        var bytes = await File.ReadAllBytesAsync(path, token);
        var format = Enum.TryParse<MediaFormat>(entry.Format, true, out var parsed)
            ? parsed
            : MediaFormatDetector.Detect(bytes, entry.ContentType);

        // Перепроверяем магические байты — в индексе только настоящие GIF.
        format = MediaFormatDetector.Detect(bytes, entry.ContentType);
        if (format != MediaFormat.Gif)
        {
            _index.Remove(entry.Key);
            return;
        }

        var frames = GifFrameExtractor.ExtractPngFrames(bytes, _options.OcrMaxFrames);
        if (frames.Count == 0)
        {
            _index.Upsert(entry.Key, entry.FileName, string.Empty, MediaFormat.Gif);
            return;
        }

        var text = await _ocr.RecognizeManyAsync(frames, token);
        _index.Upsert(entry.Key, entry.FileName, text, MediaFormat.Gif);
        _logger.LogInformation("OCR indexed GIF {Key}: {Preview}", entry.Key, text.Length > 80 ? text[..80] : text);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
