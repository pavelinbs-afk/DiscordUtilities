using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DiscordUtilities.App.Overlay;

public sealed class TranslationPopupWindow : Window
{
    private readonly Border _card;
    private readonly TextBlock _title;
    private readonly TextBlock _body;
    private readonly DispatcherTimer _hideTimer;

    public TranslationPopupWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 460;

        _title = new TextBlock
        {
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(163, 163, 180)),
            Margin = new Thickness(0, 0, 0, 6)
        };

        _body = new TextBlock
        {
            FontSize = 14,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        };

        var copyButton = new Button
        {
            Content = "Копировать",
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(10, 4, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromRgb(88, 101, 242)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        copyButton.Click += (_, _) =>
        {
            try { Clipboard.SetText(_body.Text); } catch { /* ignore */ }
        };

        _card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 30, 31, 34)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(200, 88, 101, 242)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Effect = null,
            Child = new StackPanel
            {
                Children = { _title, _body, copyButton }
            }
        };

        Content = _card;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };

        MouseLeftButtonDown += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    public void ShowStatus(string message)
    {
        _title.Text = "Discord Utilities";
        _body.Text = message;
        PlaceNearCursor();
        Show();
        Activate();
        RestartHideTimer(TimeSpan.FromSeconds(3));
    }

    public void ShowTranslation(string original, string translated)
    {
        _title.Text = original.Length > 80 ? original[..80] + "…" : original;
        _body.Text = translated;
        PlaceNearCursor();
        Show();
        Activate();
        RestartHideTimer(TimeSpan.FromSeconds(12));
    }

    private void RestartHideTimer(TimeSpan delay)
    {
        _hideTimer.Stop();
        _hideTimer.Interval = delay;
        _hideTimer.Start();
    }

    private void PlaceNearCursor()
    {
        GetCursorPos(out var point);
        var dpi = VisualTreeHelper.GetDpi(this);
        Left = point.X / dpi.DpiScaleX + 16;
        Top = point.Y / dpi.DpiScaleY + 16;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
