using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiscordUtilities.Core.Options;

namespace DiscordUtilities.Translation.Providers;

public sealed class GoogleTranslateService(HttpClient httpClient) : ITranslationService
{
    public string ProviderName => "Google";

    public async Task<string> TranslateAsync(
        string text,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var encoded = Uri.EscapeDataString(text);
        var url =
            $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={targetLanguage}&dt=t&q={encoded}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<List<JsonElement>>(cancellationToken);
        if (payload is null || payload.Count == 0)
            throw new InvalidOperationException("Пустой ответ от Google Translate.");

        var chunks = payload[0].EnumerateArray()
            .Select(item => item[0].GetString())
            .Where(chunk => !string.IsNullOrEmpty(chunk));

        return string.Concat(chunks);
    }
}

public sealed class LibreTranslateService(HttpClient httpClient, TranslationOptions options) : ITranslationService
{
    public string ProviderName => "LibreTranslate";

    public async Task<string> TranslateAsync(
        string text,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var request = new LibreTranslateRequest
        {
            Q = text,
            Source = "auto",
            Target = targetLanguage,
            Format = "text",
            ApiKey = options.LibreTranslateApiKey
        };

        var baseUrl = options.LibreTranslateUrl.TrimEnd('/');
        using var response = await httpClient.PostAsJsonAsync($"{baseUrl}/translate", request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<LibreTranslateResponse>(cancellationToken);
        if (result?.TranslatedText is null)
            throw new InvalidOperationException("Пустой ответ от LibreTranslate.");

        return result.TranslatedText;
    }

    private sealed class LibreTranslateRequest
    {
        [JsonPropertyName("q")] public required string Q { get; init; }
        [JsonPropertyName("source")] public required string Source { get; init; }
        [JsonPropertyName("target")] public required string Target { get; init; }
        [JsonPropertyName("format")] public required string Format { get; init; }
        [JsonPropertyName("api_key")] public string? ApiKey { get; init; }
    }

    private sealed class LibreTranslateResponse
    {
        [JsonPropertyName("translatedText")] public string? TranslatedText { get; init; }
    }
}
