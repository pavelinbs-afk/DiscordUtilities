using System.Collections.Concurrent;
using System.Text.Json;

namespace DiscordUtilities.MediaCache;

public sealed class OcrTextIndex
{
    private readonly string _path;
    private readonly ConcurrentDictionary<string, OcrEntry> _entries = new(StringComparer.Ordinal);
    private readonly object _saveLock = new();

    public int Count => _entries.Count;
    public int IndexedWithText => _entries.Values.Count(e => !string.IsNullOrWhiteSpace(e.Text));

    public OcrTextIndex(string cacheRoot)
    {
        _path = Path.Combine(cacheRoot, "ocr-index.json");
        Load();
    }

    public bool NeedsIndexing(string cacheKey, string fileName)
    {
        if (!_entries.TryGetValue(cacheKey, out var entry))
            return true;

        return !string.Equals(entry.FileName, fileName, StringComparison.OrdinalIgnoreCase);
    }

    public void Upsert(string cacheKey, string fileName, string text, MediaFormat format)
    {
        _entries[cacheKey] = new OcrEntry
        {
            Key = cacheKey,
            FileName = fileName,
            Text = Normalize(text),
            Format = format.ToString(),
            IndexedUtc = DateTime.UtcNow
        };
        Save();
    }

    public void Remove(string cacheKey)
    {
        if (_entries.TryRemove(cacheKey, out _))
            Save();
    }

    public void Clear()
    {
        _entries.Clear();
        Save();
    }

    /// <summary>
    /// Удаляет из индекса всё, что не GIF (старые PNG/JPEG/скриншоты).
    /// </summary>
    public int PurgeNonGifEntries()
    {
        var remove = _entries.Values
            .Where(e => !string.Equals(e.Format, nameof(MediaFormat.Gif), StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Key)
            .ToList();

        foreach (var key in remove)
            _entries.TryRemove(key, out _);

        if (remove.Count > 0)
            Save();

        return remove.Count;
    }

    public IReadOnlyList<OcrSearchHit> Search(string query, int limit = 40)
    {
        var terms = Tokenize(query);
        if (terms.Count == 0)
            return [];

        return _entries.Values
            .Where(entry => string.Equals(entry.Format, nameof(MediaFormat.Gif), StringComparison.OrdinalIgnoreCase))
            .Select(entry =>
            {
                var hay = entry.Text;
                if (string.IsNullOrWhiteSpace(hay))
                    return null;

                var score = 0;
                foreach (var term in terms)
                {
                    if (hay.Contains(term, StringComparison.OrdinalIgnoreCase))
                        score += 10 + Math.Min(term.Length, 10);
                }

                if (score == 0)
                    return null;

                // Бонус за полное совпадение фразы
                if (hay.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
                    score += 25;

                return new OcrSearchHit(entry.Key, entry.FileName, entry.Text, entry.Format, score);
            })
            .Where(h => h is not null)
            .Cast<OcrSearchHit>()
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Text.Length)
            .Take(limit)
            .ToList();
    }

    private void Load()
    {
        if (!File.Exists(_path))
            return;

        try
        {
            var json = File.ReadAllText(_path);
            var list = JsonSerializer.Deserialize<List<OcrEntry>>(json) ?? [];
            foreach (var entry in list)
            {
                if (!string.IsNullOrWhiteSpace(entry.Key))
                    _entries[entry.Key] = entry;
            }
        }
        catch
        {
            // start fresh
        }
    }

    private void Save()
    {
        lock (_saveLock)
        {
            try
            {
                var json = JsonSerializer.Serialize(_entries.Values.ToList(), new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_path, json);
            }
            catch
            {
                // ignore
            }
        }
    }

    private static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static List<string> Tokenize(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

public sealed class OcrEntry
{
    public string Key { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Text { get; set; } = "";
    public string Format { get; set; } = "";
    public DateTime IndexedUtc { get; set; }
}

public sealed record OcrSearchHit(
    string Key,
    string FileName,
    string Text,
    string Format,
    int Score);
