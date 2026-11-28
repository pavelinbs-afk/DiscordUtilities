using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace DiscordUtilities.Translation;

public sealed class TranslationCache
{
    private readonly ConcurrentDictionary<string, string> _map = new(StringComparer.Ordinal);
    private const int MaxEntries = 2000;

    public bool TryGet(string text, string targetLanguage, out string translated)
    {
        return _map.TryGetValue(Key(text, targetLanguage), out translated!);
    }

    public void Set(string text, string targetLanguage, string translated)
    {
        if (_map.Count > MaxEntries)
            _map.Clear();

        _map[Key(text, targetLanguage)] = translated;
    }

    private static string Key(string text, string lang)
    {
        var payload = lang + "|" + text;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }
}
