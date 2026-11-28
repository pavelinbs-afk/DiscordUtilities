namespace DiscordUtilities.Translation;

public sealed class CachingTranslationService(ITranslationService inner, TranslationCache cache) : ITranslationService
{
    public string ProviderName => inner.ProviderName;

    public async Task<string> TranslateAsync(
        string text,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        var normalized = text.Trim();
        if (cache.TryGet(normalized, targetLanguage, out var hit))
            return hit;

        var translated = await inner.TranslateAsync(normalized, targetLanguage, cancellationToken);
        cache.Set(normalized, targetLanguage, translated);
        return translated;
    }
}
