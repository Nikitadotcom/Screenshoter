using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace SkrinshoterClone.Services;

/// <summary>
/// Глобальные горячие клавиши через RegisterHotKey. Формат хранения — VK-коды через запятую,
/// как в settings.json оригинала (например "18,44" = Alt+PrintScreen).
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    private readonly Dictionary<string, int> _registered = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _byId = new();
    private readonly Dictionary<string, string> _specs = new(StringComparer.Ordinal);
    private HwndSource? _source;
    private int _nextId = 100;
    private int _probeId = 900000;
    private bool _suspended;

    public event EventHandler<string>? HotkeyPressed;

    public void Initialize()
    {
        if (_source != null)
            return;

        var parameters = new HwndSourceParameters("SkrinshoterHotkeyHost")
        {
            Width = 1,
            Height = 1,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public bool Register(string action, string spec, out string error)
    {
        error = string.Empty;
        Initialize();
        Unregister(action);
        _specs[action] = spec ?? string.Empty;

        if (_suspended)
            return true;

        if (string.IsNullOrWhiteSpace(spec))
            return true;

        if (!TryParse(spec, out var modifiers, out var virtualKey, out error))
            return false;

        var id = _nextId++;
        if (!RegisterHotKey(_source!.Handle, id, modifiers | MOD_NOREPEAT, virtualKey))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        _registered[action] = id;
        _byId[id] = action;
        return true;
    }

    public void Unregister(string action)
    {
        if (_registered.Remove(action, out var id))
        {
            if (_source != null)
                UnregisterHotKey(_source.Handle, id);
            _byId.Remove(id);
        }
    }

    public void Suspend()
    {
        if (_suspended)
            return;
        _suspended = true;
        foreach (var id in _registered.Values.ToList())
        {
            if (_source != null)
                UnregisterHotKey(_source.Handle, id);
        }

        _byId.Clear();
        _registered.Clear();
    }

    public IReadOnlyList<(string Action, string Error)> Resume()
    {
        var failures = new List<(string Action, string Error)>();
        if (!_suspended)
            return failures;

        _suspended = false;
        foreach (var (action, spec) in _specs.ToList())
        {
            if (string.IsNullOrWhiteSpace(spec))
                continue;
            if (!Register(action, spec, out var error) && !string.IsNullOrWhiteSpace(error))
                failures.Add((action, error));
        }

        return failures;
    }

    /// <summary>
    /// Проверка, свободна ли комбинация: пробно регистрирует и сразу снимает её.
    /// Вызывать при приостановленных глобальных клавишах (окно настроек).
    /// </summary>
    public bool Probe(string spec, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(spec))
            return true;

        if (!_suspended && _specs.Values.Contains(spec, StringComparer.Ordinal))
            return true;

        if (!TryParse(spec, out var modifiers, out var virtualKey, out error))
            return false;

        Initialize();
        var id = ++_probeId;
        if (!RegisterHotKey(_source!.Handle, id, modifiers | MOD_NOREPEAT, virtualKey))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        UnregisterHotKey(_source.Handle, id);
        return true;
    }

    public static bool TryParse(string spec, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = string.Empty;

        var codes = (spec ?? string.Empty)
            .Split(new[] { ',', '+', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part.Trim(), out var code) ? code : -1)
            .Where(code => code > 0)
            .ToList();

        foreach (var code in codes)
        {
            switch (code)
            {
                case 16:
                    modifiers |= MOD_SHIFT;
                    break;
                case 17:
                    modifiers |= MOD_CONTROL;
                    break;
                case 18:
                    modifiers |= MOD_ALT;
                    break;
                case 91:
                case 92:
                    modifiers |= MOD_WIN;
                    break;
                default:
                    virtualKey = (uint)code;
                    break;
            }
        }

        if (virtualKey == 0)
        {
            error = "Не задана основная клавиша";
            return false;
        }

        return true;
    }

    public static string Format(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return "не назначено";

        var parts = new List<string>();
        foreach (var token in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(token.Trim(), out var code))
                continue;

            parts.Add(code switch
            {
                16 => "Shift",
                17 => "Ctrl",
                18 => "Alt",
                91 or 92 => "Win",
                _ => KeyName(code)
            });
        }

        return parts.Count == 0 ? "не назначено" : string.Join("+", parts);
    }

    public static string KeyName(int virtualKey)
    {
        try
        {
            var key = KeyInterop.KeyFromVirtualKey(virtualKey);
            return key switch
            {
                Key.Snapshot => "PrintScreen",
                Key.Pause => "Pause",
                Key.Return => "Enter",
                Key.Escape => "Esc",
                Key.Back => "Backspace",
                Key.Delete => "Delete",
                Key.Space => "Space",
                Key.LeftCtrl => "Ctrl",
                Key.RightCtrl => "Ctrl",
                Key.LeftShift => "Shift",
                Key.RightShift => "Shift",
                Key.LeftAlt => "Alt",
                Key.RightAlt => "Alt",
                Key.Next => "PageDown",
                Key.Prior => "PageUp",
                Key.OemPlus => "+",
                Key.OemMinus => "-",
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.OemQuestion => "/",
                Key.OemSemicolon => ";",
                Key.OemQuotes => "'",
                Key.OemOpenBrackets => "[",
                Key.OemCloseBrackets => "]",
                Key.OemPipe => "\\",
                Key.OemTilde => "`",
                _ => key.ToString()
            };
        }
        catch
        {
            return "VK" + virtualKey;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _byId.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            HotkeyPressed?.Invoke(this, action);
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _registered.Values.ToList())
        {
            if (_source != null)
                UnregisterHotKey(_source.Handle, id);
        }

        _registered.Clear();
        _byId.Clear();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
