using System.Runtime.InteropServices;
using System.Windows;

namespace DiscordUtilities.App.Services;

public sealed class ClipboardSelectionService
{
    private const byte VkShift = 0x10;
    private const byte VkControl = 0x11;
    private const byte VkMenu = 0x12; // Alt
    private const byte VkC = 0x43;
    private const byte VkT = 0x54;

    private const uint KeyeventfKeyup = 0x0002;
    private const uint InputKeyboard = 1;
    private const uint WmCopy = 0x0301;
    private const int KeyPressed = 0x8000;

    public async Task<string?> CaptureSelectedTextAsync(CancellationToken cancellationToken = default)
    {
        string? previousText = null;
        var hadText = false;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    previousText = Clipboard.GetText();
                    hadText = true;
                }

                Clipboard.Clear();
            }
            catch
            {
                // clipboard busy
            }
        });

        // Хоткей Ctrl+Shift+T оставляет модификаторы зажатыми — без отпускания Ctrl+C не срабатывает.
        await WaitForHotkeyKeysReleasedAsync(cancellationToken);
        ForceReleaseModifiers();

        // Даём Discord снова стать активным получателем ввода.
        await Task.Delay(40, cancellationToken);

        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero)
            SendMessage(foreground, WmCopy, IntPtr.Zero, IntPtr.Zero);

        await Task.Delay(80, cancellationToken);

        var selected = await TryReadClipboardAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(selected))
        {
            SendCtrlC();
            await Task.Delay(150, cancellationToken);
            selected = await TryReadClipboardAsync(cancellationToken);
        }

        // Иногда Electron запаздывает — ещё одна попытка.
        if (string.IsNullOrWhiteSpace(selected))
        {
            ForceReleaseModifiers();
            SendCtrlC();
            await Task.Delay(250, cancellationToken);
            selected = await TryReadClipboardAsync(cancellationToken);
        }

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (hadText)
                    Clipboard.SetText(previousText ?? string.Empty);
                else
                    Clipboard.Clear();
            }
            catch
            {
                // ignore
            }
        });

        return string.IsNullOrWhiteSpace(selected) ? null : selected.Trim();
    }

    private static async Task<string?> TryReadClipboardAsync(CancellationToken cancellationToken)
    {
        for (var i = 0; i < 12; i++)
        {
            string? text = null;
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                        text = Clipboard.GetText();
                }
                catch
                {
                    // clipboard locked by another app
                }
            });

            if (!string.IsNullOrWhiteSpace(text))
                return text;

            await Task.Delay(35, cancellationToken);
        }

        return null;
    }

    private static async Task WaitForHotkeyKeysReleasedAsync(CancellationToken cancellationToken)
    {
        // Ждём, пока пользователь отпустит Ctrl/Shift/Alt/T (до ~800 мс).
        for (var i = 0; i < 40; i++)
        {
            var shift = (GetAsyncKeyState(VkShift) & KeyPressed) != 0;
            var ctrl = (GetAsyncKeyState(VkControl) & KeyPressed) != 0;
            var alt = (GetAsyncKeyState(VkMenu) & KeyPressed) != 0;
            var t = (GetAsyncKeyState(VkT) & KeyPressed) != 0;

            if (!shift && !ctrl && !alt && !t)
                return;

            await Task.Delay(20, cancellationToken);
        }
    }

    private static void ForceReleaseModifiers()
    {
        // Синтетически отпускаем модификаторы, даже если физически ещё зажаты.
        var inputs = new INPUT[]
        {
            Up(VkT),
            Up(VkShift),
            Up(VkControl),
            Up(VkMenu),
            // Левый/правый варианты тоже
            Up(0xA0), // VK_LSHIFT
            Up(0xA1), // VK_RSHIFT
            Up(0xA2), // VK_LCONTROL
            Up(0xA3), // VK_RCONTROL
            Up(0xA4), // VK_LMENU
            Up(0xA5), // VK_RMENU
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendCtrlC()
    {
        var inputs = new INPUT[]
        {
            Down(VkControl),
            Down(VkC),
            Up(VkC),
            Up(VkControl),
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT Down(ushort vk) => new()
    {
        type = InputKeyboard,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = 0,
                time = 0,
                dwExtraInfo = GetMessageExtraInfo()
            }
        }
    };

    private static INPUT Up(ushort vk) => new()
    {
        type = InputKeyboard,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = KeyeventfKeyup,
                time = 0,
                dwExtraInfo = GetMessageExtraInfo()
            }
        }
    };

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetMessageExtraInfo();

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
