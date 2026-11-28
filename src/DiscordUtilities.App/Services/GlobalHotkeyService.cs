using System.Runtime.InteropServices;
using System.Windows.Interop;
using DiscordUtilities.Core.Options;

namespace DiscordUtilities.App.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4455;

    private readonly nint _hwnd;
    private readonly HwndSource _source;
    private bool _registered;

    public event Action? HotkeyPressed;
    public string DisplayName { get; }

    public GlobalHotkeyService(nint hwnd, HotkeyOptions options)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd)
                 ?? throw new InvalidOperationException("Не удалось создать HwndSource для горячей клавиши.");
        _source.AddHook(WndProc);
        DisplayName = Format(options);
        Register(options);
    }

    private void Register(HotkeyOptions options)
    {
        uint mods = 0;
        if (options.Control) mods |= 0x0002;
        if (options.Shift) mods |= 0x0004;
        if (options.Alt) mods |= 0x0001;

        var key = options.Key.Trim().ToUpperInvariant();
        if (key.Length != 1)
            key = "T";

        var vk = (uint)key[0];
        if (!RegisterHotKey(_hwnd, HotkeyId, mods, vk))
            throw new InvalidOperationException("Не удалось зарегистрировать горячую клавишу. Возможно, она уже занята.");

        _registered = true;
    }

    private static string Format(HotkeyOptions options)
    {
        var parts = new List<string>();
        if (options.Control) parts.Add("Ctrl");
        if (options.Shift) parts.Add("Shift");
        if (options.Alt) parts.Add("Alt");
        parts.Add(options.Key.Trim().ToUpperInvariant());
        return string.Join("+", parts);
    }

    private IntPtr WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam == HotkeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }

        return 0;
    }

    public void Dispose()
    {
        if (_registered)
            UnregisterHotKey(_hwnd, HotkeyId);

        _source.RemoveHook(WndProc);
        _registered = false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
