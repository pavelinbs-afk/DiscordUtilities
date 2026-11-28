using System.Windows.Media.Imaging;

namespace DiscordUtilities.App.Models;

public sealed class GifSearchResultItem
{
    public required string Key { get; init; }
    public required string FileName { get; init; }
    public required string Text { get; init; }
    public required string Format { get; init; }
    public required string TempPath { get; init; }
    public BitmapImage? Preview { get; init; }

    public string TextPreview =>
        string.IsNullOrWhiteSpace(Text)
            ? "(текст не распознан)"
            : Text.Length > 180 ? Text[..180] + "…" : Text;

    public string Meta => Format;
}
