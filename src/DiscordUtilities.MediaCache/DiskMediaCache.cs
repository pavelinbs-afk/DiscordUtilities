using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscordUtilities.MediaCache;

public sealed class DiskMediaCache : IDisposable
{
    private readonly string _root;
    private readonly string _metaPath;
    private readonly long _maxBytes;
    private readonly ConcurrentDictionary<string, CacheEntry> _index = new(StringComparer.Ordinal);
    private readonly object _gcLock = new();
    private long _totalBytes;
    private long _hits;
    private long _misses;
    private long _savedBytes;

    public string Root => _root;
    public long TotalBytes => Interlocked.Read(ref _totalBytes);
    public int EntryCount => _index.Count;
    public long Hits => Interlocked.Read(ref _hits);
    public long Misses => Interlocked.Read(ref _misses);
    public long SavedBytes => Interlocked.Read(ref _savedBytes);

    public event Action<CacheEntry>? ItemCached;

    public DiskMediaCache(string root, long maxBytes)
    {
        _root = root;
        _maxBytes = Math.Max(maxBytes, 64L * 1024 * 1024);
        _metaPath = Path.Combine(root, "index.json");
        Directory.CreateDirectory(root);
        LoadIndex();
    }

    public IReadOnlyList<CacheEntry> GetEntries() => _index.Values.ToList();

    public string GetFilePath(string fileName) => Path.Combine(_root, "files", fileName);

    public bool TryGetEntry(string cacheKey, out CacheEntry entry) =>
        _index.TryGetValue(cacheKey, out entry!);

    public bool TryGet(string cacheKey, out CachedMedia media)
    {
        media = default!;
        if (!_index.TryGetValue(cacheKey, out var entry))
        {
            Interlocked.Increment(ref _misses);
            return false;
        }

        var path = GetFilePath(entry.FileName);
        if (!File.Exists(path))
        {
            _index.TryRemove(cacheKey, out _);
            Interlocked.Increment(ref _misses);
            return false;
        }

        entry.LastAccessUtc = DateTime.UtcNow;
        var bytes = File.ReadAllBytes(path);
        Interlocked.Increment(ref _hits);
        Interlocked.Add(ref _savedBytes, bytes.LongLength);
        media = new CachedMedia(bytes, entry.ContentType, entry.StatusCode);
        return true;
    }

    public void Put(string cacheKey, byte[] body, string contentType, int statusCode)
    {
        if (statusCode is < 200 or >= 300 || body.Length == 0)
            return;

        var format = MediaFormatDetector.Detect(body, contentType);
        var fileName = ToFileName(cacheKey);
        var path = GetFilePath(fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, body);

        var entry = new CacheEntry
        {
            Key = cacheKey,
            FileName = fileName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            StatusCode = statusCode,
            SizeBytes = body.LongLength,
            LastAccessUtc = DateTime.UtcNow,
            Format = format.ToString()
        };

        if (_index.TryGetValue(cacheKey, out var old))
            Interlocked.Add(ref _totalBytes, -old.SizeBytes);

        _index[cacheKey] = entry;
        Interlocked.Add(ref _totalBytes, entry.SizeBytes);
        EnforceLimit();
        SaveIndex();
        ItemCached?.Invoke(entry);
    }

    public void Clear()
    {
        foreach (var entry in _index.Values)
        {
            try { File.Delete(GetFilePath(entry.FileName)); } catch { /* ignore */ }
        }

        _index.Clear();
        Interlocked.Exchange(ref _totalBytes, 0);
        SaveIndex();
    }

    /// <summary>
    /// Копирует файл кэша во временную папку с правильным расширением и возвращает путь.
    /// </summary>
    public string? ExportToTemp(CacheEntry entry)
    {
        var path = GetFilePath(entry.FileName);
        if (!File.Exists(path))
            return null;

        var bytes = File.ReadAllBytes(path);
        var format = Enum.TryParse<MediaFormat>(entry.Format, true, out var parsed)
            ? parsed
            : MediaFormatDetector.Detect(bytes, entry.ContentType);

        var temp = Path.Combine(Path.GetTempPath(), "DiscordUtilities", entry.FileName + MediaFormatDetector.ToExtension(format));
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        File.WriteAllBytes(temp, bytes);
        return temp;
    }

    private void EnforceLimit()
    {
        if (TotalBytes <= _maxBytes)
            return;

        lock (_gcLock)
        {
            if (TotalBytes <= _maxBytes)
                return;

            foreach (var entry in _index.Values.OrderBy(e => e.LastAccessUtc))
            {
                if (TotalBytes <= _maxBytes * 0.85)
                    break;

                if (_index.TryRemove(entry.Key, out var removed))
                {
                    Interlocked.Add(ref _totalBytes, -removed.SizeBytes);
                    try { File.Delete(GetFilePath(removed.FileName)); } catch { /* ignore */ }
                }
            }

            SaveIndex();
        }
    }

    private void LoadIndex()
    {
        if (!File.Exists(_metaPath))
            return;

        try
        {
            var json = File.ReadAllText(_metaPath);
            var entries = JsonSerializer.Deserialize<List<CacheEntry>>(json) ?? [];
            long total = 0;
            foreach (var entry in entries)
            {
                if (!File.Exists(GetFilePath(entry.FileName)))
                    continue;
                _index[entry.Key] = entry;
                total += entry.SizeBytes;
            }
            Interlocked.Exchange(ref _totalBytes, total);
        }
        catch
        {
            // corrupt index — start fresh
        }
    }

    private void SaveIndex()
    {
        try
        {
            var json = JsonSerializer.Serialize(_index.Values.ToList(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_metaPath, json);
        }
        catch
        {
            // ignore
        }
    }

    private static string ToFileName(string cacheKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey));
        return Convert.ToHexString(hash).ToLowerInvariant() + ".bin";
    }

    public void Dispose() => SaveIndex();
}

public sealed class CacheEntry
{
    public string Key { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public int StatusCode { get; set; } = 200;
    public long SizeBytes { get; set; }
    public DateTime LastAccessUtc { get; set; }
    public string Format { get; set; } = MediaFormat.Unknown.ToString();
}

public sealed record CachedMedia(byte[] Body, string ContentType, int StatusCode);
