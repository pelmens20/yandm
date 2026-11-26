using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace YandexMusicController.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModWin = 0x0008, ModNoRepeat = 0x4000;
    private const int PreviousId = 1, NextId = 2, ToggleId = 3, VolumeUpId = 4, VolumeDownId = 5, ShowHideId = 6;

    private readonly Window _window;
    private HwndSource? _source;
    private readonly HashSet<int> _registered = [];
    private bool _disposed;
    private bool _registeredOnce;

    public string Status { get; private set; } = "Горячие клавиши ещё не зарегистрированы";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public HotkeyService(Window window)
    {
        _window = window;
        _window.SourceInitialized += (_, _) =>
        {
            if (!_registeredOnce && !_disposed)
                Register();
        };
    }

    public void Register()
    {
        if (_disposed) return;
        UnregisterAll();

        var helper = new WindowInteropHelper(_window);
        helper.EnsureHandle();
        var handle = helper.Handle;
        if (handle == IntPtr.Zero)
        {
            Status = "Не удалось получить дескриптор окна для горячих клавиш";
            return;
        }

        _source ??= HwndSource.FromHwnd(handle);
        if (_source is null)
        {
            Status = "HwndSource недоступен";
            return;
        }

        _source.RemoveHook(Hook);
        _source.AddHook(Hook);

        var settings = SettingsService.Current;
        var failed = new List<string>();
        var configured = new HashSet<(uint Modifiers, uint VirtualKey)>();
        RegisterParsed(handle, PreviousId, settings.HotkeyPrevious, "Предыдущий", configured, failed);
        RegisterParsed(handle, NextId, settings.HotkeyNext, "Следующий", configured, failed);
        RegisterParsed(handle, ToggleId, settings.HotkeyToggle, "Play/Pause", configured, failed);
        RegisterParsed(handle, VolumeUpId, settings.HotkeyVolumeUp, "Громкость+", configured, failed);
        RegisterParsed(handle, VolumeDownId, settings.HotkeyVolumeDown, "Громкость−", configured, failed);
        RegisterParsed(handle, ShowHideId, settings.HotkeyShowHide, "Показать/скрыть", configured, failed);

        _registeredOnce = true;
        Status = failed.Count == 0
            ? $"Все {_registered.Count} комбинаций активны"
            : $"Активно: {_registered.Count}. Не зарегистрированы: {string.Join(", ", failed)}";
    }

    private void RegisterParsed(IntPtr handle, int id, string combo, string label,
        HashSet<(uint Modifiers, uint VirtualKey)> configured, List<string> failed)
    {
        if (!TryParseHotkey(combo, out var mods, out var vk))
        {
            failed.Add($"{label} (неверный формат: {combo})");
            return;
        }
        if (!configured.Add((mods, vk)))
        {
            failed.Add($"{label} (конфликт: комбинация уже назначена другой команде)");
            return;
        }
        if (RegisterHotKey(handle, id, mods | ModNoRepeat, vk))
            _registered.Add(id);
        else
            failed.Add($"{label} (комбинация занята другой программой, код {Marshal.GetLastWin32Error()})");
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= ModControl; break;
                case "alt": modifiers |= ModAlt; break;
                case "shift": modifiers |= ModShift; break;
                case "win": case "windows": modifiers |= ModWin; break;
                default: return false;
            }
        }
        var keyPart = parts[^1];
        virtualKey = keyPart.ToLowerInvariant() switch
        {
            "left" or "←" => 0x25,
            "right" or "→" => 0x27,
            "up" or "↑" => 0x26,
            "down" or "↓" => 0x28,
            "space" or " " or "␣" => 0x20,
            "enter" or "return" => 0x0D,
            "tab" => 0x09,
            "esc" or "escape" => 0x1B,
            "back" or "backspace" => 0x08,
            "delete" or "del" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pgup" or "pageup" => 0x21,
            "pgdn" or "pagedown" => 0x22,
            "f1" => 0x70, "f2" => 0x71, "f3" => 0x72, "f4" => 0x73,
            "f5" => 0x74, "f6" => 0x75, "f7" => 0x76, "f8" => 0x77,
            "f9" => 0x78, "f10" => 0x79, "f11" => 0x7A, "f12" => 0x7B,
            _ when keyPart.Length == 1 && char.IsLetterOrDigit(keyPart[0]) =>
                (uint)char.ToUpperInvariant(keyPart[0]),
            _ when uint.TryParse(keyPart, out var num) => num,
            _ => 0
        };
        // Глобальные клавиши без модификатора перехватывают обычный ввод и здесь не допускаются.
        return virtualKey is > 0 and < 0xFF && modifiers != 0;
    }

    private void UnregisterAll()
    {
        try
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle != IntPtr.Zero)
            {
                foreach (var id in _registered)
                    UnregisterHotKey(handle, id);
            }
        }
        catch { }
        _registered.Clear();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey) return IntPtr.Zero;
        handled = true;
        switch (wParam.ToInt32())
        {
            case PreviousId: _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(MediaCommands.Previous); break;
            case NextId: _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(MediaCommands.Next); break;
            case ToggleId: _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(MediaCommands.Toggle); break;
            case VolumeUpId: _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(MediaCommands.VolumeUp); break;
            case VolumeDownId: _ = System.Windows.Application.Current.Dispatcher.InvokeAsync(MediaCommands.VolumeDown); break;
            case ShowHideId: System.Windows.Application.Current.Dispatcher.Invoke(MediaCommands.ShowHide); break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        try { _source?.RemoveHook(Hook); } catch { }
        _source = null;
    }
}
