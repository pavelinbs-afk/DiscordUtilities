using System.Windows;
using Hardcodet.Wpf.TaskbarNotification;

namespace DiscordUtilities.App.Services;

public sealed class TrayIconManager : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly MainWindow _mainWindow;

    public TrayIconManager(MainWindow mainWindow)
    {
        _mainWindow = mainWindow;
        _icon = new TaskbarIcon
        {
            ToolTipText = "Discord Utilities",
            Icon = CreateTrayIcon(),
            Visibility = Visibility.Visible,
            ContextMenu = BuildMenu()
        };

        _icon.TrayMouseDoubleClick += (_, _) => ShowSettings();
    }

    private System.Windows.Controls.ContextMenu BuildMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();

        var open = new System.Windows.Controls.MenuItem { Header = "Открыть настройки" };
        open.Click += (_, _) => ShowSettings();

        var exit = new System.Windows.Controls.MenuItem { Header = "Выход" };
        exit.Click += (_, _) => Application.Current.Shutdown();

        menu.Items.Add(open);
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(exit);
        return menu;
    }

    public void ShowSettings()
    {
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void ToggleSettings()
    {
        if (_mainWindow.IsVisible)
            _mainWindow.Hide();
        else
            ShowSettings();
    }

    public void ShowStartupNotification(string hotkey)
    {
        _icon.ShowBalloonTip(
            "Discord Utilities",
            $"Работает в трее. Перевод: {hotkey}. Запустите Discord через кнопку в настройках, чтобы включить кэш GIF.",
            BalloonIcon.Info);
    }

    private static System.Drawing.Icon CreateTrayIcon()
    {
        // Simple generated icon so we don't depend on WinForms SystemIcons.
        using var bmp = new System.Drawing.Bitmap(16, 16);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(88, 101, 242));
            using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            g.FillEllipse(brush, 3, 3, 10, 10);
        }

        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose() => _icon.Dispose();
}
