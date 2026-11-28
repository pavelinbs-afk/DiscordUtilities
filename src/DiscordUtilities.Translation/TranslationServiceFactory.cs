using DiscordUtilities.Core.Options;
using DiscordUtilities.Translation.Providers;

namespace DiscordUtilities.Translation;

public static class TranslationServiceFactory
{
    public static ITranslationService Create(HttpClient httpClient, TranslationOptions options, TranslationCache cache)
    {
        ITranslationService inner = options.Provider.Equals("LibreTranslate", StringComparison.OrdinalIgnoreCase)
            ? new LibreTranslateService(httpClient, options)
            : new GoogleTranslateService(httpClient);

        return new CachingTranslationService(inner, cache);
    }
}
