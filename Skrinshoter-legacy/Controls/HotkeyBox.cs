using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Controls;

/// <summary>
/// Поле захвата горячей клавиши. Хранит VK-коды через запятую.
/// Наследуется от Button, чтобы поле корректно получало фокус мышью и с клавиатуры.
/// </summary>
public sealed class HotkeyBox : Button
{
    private readonly TextBlock _text = new();
    private readonly Brush _normalBorder;
    private readonly Brush _focusBorder;
    private readonly LowLevelKeyboardHook _keyboardHook = new();
    private bool _windowHooked;

    public HotkeyBox()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x13, 0x1A));
        _normalBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x32, 0x40));
        _focusBorder = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x66));
        BorderBrush = _normalBorder;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(11, 8, 11, 8);
        Height = 36;
        Focusable = true;
        Cursor = Cursors.Hand;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        VerticalContentAlignment = VerticalAlignment.Center;
        _text.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xFA));
        _text.FontSize = 12;
        _text.VerticalAlignment = VerticalAlignment.Center;
        Content = _text;

        UpdateDisplay();

        _keyboardHook.KeyDown += OnHookKeyDown;

        Click += (_, _) =>
        {
            Focus();
            Keyboard.Focus(this);
        };
        GotKeyboardFocus += (_, _) =>
        {
            BorderBrush = _focusBorder;
            _text.Text = "Нажмите сочетание…";
            if (!_keyboardHook.Start())
                AppLog.Write("Keyboard hook: не удалось установить низкоуровневый хук");
        };
        LostKeyboardFocus += (_, _) =>
        {
            BorderBrush = _normalBorder;
            _keyboardHook.Stop();
            UpdateDisplay();
        };
        Loaded += (_, _) =>
        {
            if (_windowHooked)
                return;

            var window = Window.GetWindow(this);
            if (window == null)
                return;

            _windowHooked = true;
            window.Deactivated += (_, _) => _keyboardHook.Stop();
            window.Activated += (_, _) =>
            {
                if (IsKeyboardFocused)
                    _keyboardHook.Start();
            };
            window.Closed += (_, _) => _keyboardHook.Stop();
        };
        Unloaded += (_, _) => _keyboardHook.Stop();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public string HotkeyValue { get; private set; } = string.Empty;

    public event EventHandler? HotkeyChanged;

    public void SetHotkey(string spec)
    {
        HotkeyValue = spec ?? string.Empty;
        UpdateDisplay();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab)
            return;

        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return;

        if (key is Key.Back or Key.Delete)
        {
            SetHotkeyValue(string.Empty);
            return;
        }

        var codes = new List<int>();
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Control))
            codes.Add(17);
        if (modifiers.HasFlag(ModifierKeys.Shift))
            codes.Add(16);
        if (modifiers.HasFlag(ModifierKeys.Alt))
            codes.Add(18);
        if (modifiers.HasFlag(ModifierKeys.Windows))
            codes.Add(91);

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0)
            return;

        codes.Add(virtualKey);
        SetHotkeyValue(string.Join(",", codes));
    }

    private bool OnHookKeyDown(int virtualKey, int modifiers)
    {
        if (virtualKey <= 0 || IsModifierKey(virtualKey) || virtualKey == 0x09)
            return false;

        if (virtualKey is 0x08 or 0x2E)
        {
            SetHotkeyValue(string.Empty);
            return true;
        }

        var codes = new List<int>();
        if ((modifiers & 1) != 0)
            codes.Add(17);
        if ((modifiers & 2) != 0)
            codes.Add(16);
        if ((modifiers & 4) != 0)
            codes.Add(18);
        if ((modifiers & 8) != 0)
            codes.Add(91);
        codes.Add(virtualKey);

        SetHotkeyValue(string.Join(",", codes));
        return true;
    }

    private static bool IsModifierKey(int virtualKey) =>
        virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    private void SetHotkeyValue(string value)
    {
        HotkeyValue = value ?? string.Empty;
        UpdateDisplay();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateDisplay()
    {
        _text.Text = string.IsNullOrWhiteSpace(HotkeyValue)
            ? "Не назначено — нажмите клавиши"
            : HotkeyService.Format(HotkeyValue);
        _text.Foreground = string.IsNullOrWhiteSpace(HotkeyValue)
            ? new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA5))
            : new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xF0));
    }
}
