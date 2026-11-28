using System.Windows;
using DiscordUtilities.App.Overlay;
using DiscordUtilities.Core.Options;
using DiscordUtilities.Translation;

namespace DiscordUtilities.App.Services;

public sealed class TranslationPopupService(
    ClipboardSelectionService clipboard,
    ITranslationService translation,
    TranslationOptions options)
{
    private TranslationPopupWindow? _popup;

    public async Task TranslateSelectionAsync()
    {
        if (!options.Enabled)
            return;

        // Не показываем окно до чтения — иначе Discord потеряет фокус и Ctrl+C не сработает.
        var text = await clipboard.CaptureSelectedTextAsync();
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowMessage("Не удалось скопировать выделение.\nОтпустите Ctrl+Shift, затем снова нажмите хоткей на выделенном тексте.");
            return;
        }

        if (LooksLikeRussian(text) && options.TargetLanguage.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
        {
            ShowTranslation(text, text);
            return;
        }

        ShowMessage("Перевожу…");

        try
        {
            var translated = await translation.TranslateAsync(text, options.TargetLanguage);
            ShowTranslation(text, translated);
        }
        catch (Exception ex)
        {
            ShowMessage("Ошибка перевода: " + ex.Message);
        }
    }

    private void ShowTranslation(string original, string translated)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            EnsurePopup();
            _popup!.ShowTranslation(original, translated);
        });
    }

    private void ShowMessage(string message)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            EnsurePopup();
            _popup!.ShowStatus(message);
        });
    }

    private void EnsurePopup()
    {
        if (_popup is not null)
            return;

        _popup = new TranslationPopupWindow();
        _popup.Show();
    }

    private static bool LooksLikeRussian(string text)
    {
        var letters = text.Where(char.IsLetter).ToList();
        if (letters.Count == 0)
            return true;

        var cyrillic = letters.Count(c => c is >= '\u0400' and <= '\u04FF');
        return cyrillic / (double)letters.Count > 0.6;
    }
}
