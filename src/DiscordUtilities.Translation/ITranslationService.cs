namespace DiscordUtilities.Translation;

public interface ITranslationService
{
    string ProviderName { get; }
    Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken cancellationToken = default);
}
