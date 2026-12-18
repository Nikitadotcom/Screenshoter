using System.Runtime.InteropServices;
using System.Windows.Interop;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Services;

/// <summary>
/// Значок в трее и меню на нативном Shell_NotifyIcon без System.Windows.Forms.
/// Это заметно снижает память в простое по сравнению с WinForms NotifyIcon.
/// </summary>
public sealed class TrayService : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAY = WM_APP + 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int NIN_BALLOONUSERCLICK = 0x0405;

    private const int NIM_ADD = 0;
    private const int NIM_MODIFY = 1;
    private const int NIM_DELETE = 2;

    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;
    private const int NIIF_INFO = 0x00000001;

    private const int MF_STRING = 0x00000000;
    private const int MF_SEPARATOR = 0x00000800;
    private const int MF_CHECKED = 0x00000008;
    private const int MF_GRAYED = 0x00000001;
    private const int MF_POPUP = 0x00000010;

    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const int CmdRegion = 1;
    private const int CmdWindow = 2;
    private const int CmdScreen = 3;
    private const int CmdRecordArea = 4;
    private const int CmdRecordScreen = 5;
    private const int CmdPause = 6;
    private const int CmdEditVideo = 7;
    private const int CmdEditLast = 8;
    private const int CmdShotQualityBase = 20;
    private const int CmdShotQualityCustom = 29;
    private const int CmdVideoQualityBase = 30;
    private const int CmdVideoQualityCustom = 39;
    private const int CmdSettings = 40;
    private const int CmdHotkeys = 41;
    private const int CmdOpenScreenshots = 42;
    private const int CmdOpenVideos = 43;
    private const int CmdFloatingPanel = 46;
    private const int CmdWindowPicker = 47;
    private const int CmdOpenImage = 48;
    private const int CmdAbout = 44;
    private const int CmdExit = 45;

    private readonly HwndSource _source;
    private readonly IntPtr _hwnd;
    private IntPtr _icon;
    private readonly bool _ownsIcon;
    private bool _disposed;

    private string _tooltip = "Скриншотер";
    private Action? _balloonAction;
    private bool _recording;
    private bool _paused;
    private bool _lastVideoAvailable;
    private string _screenshotFormat = "png";
    private int _jpegQuality = 80;
    private string _videoQuality = "Среднее";

    public TrayService()
    {
        var parameters = new HwndSourceParameters("SkrinshoterTrayHost")
        {
            Width = 1,
            Height = 1,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        _hwnd = _source.Handle;

        _icon = LoadAppIcon(out _ownsIcon);
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        data.uCallbackMessage = WM_TRAY;
        data.hIcon = _icon;
        data.szTip = _tooltip;
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    public event EventHandler? RegionScreenshotRequested;
    public event EventHandler? ActiveWindowScreenshotRequested;
    public event EventHandler? WindowPickerScreenshotRequested;
    public event EventHandler? ScreenScreenshotRequested;
    public event EventHandler? RecordAreaRequested;
    public event EventHandler? RecordScreenRequested;
    public event EventHandler? PauseRecordingRequested;
    public event EventHandler? EditVideoRequested;
    public event EventHandler? EditLastVideoRequested;
    public event EventHandler<string>? ScreenshotQualityRequested;
    public event EventHandler<string>? VideoQualityRequested;
    public event EventHandler? ScreenshotQualitySettingsRequested;
    public event EventHandler? VideoQualitySettingsRequested;
    public event EventHandler? OpenImageInEditorRequested;
    public event EventHandler? FloatingPanelRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? HotkeysSettingsRequested;
    public event EventHandler? OpenScreenshotsFolderRequested;
    public event EventHandler? OpenVideosFolderRequested;
    public event EventHandler? AboutRequested;
    public event EventHandler? ExitRequested;

    public bool NotificationsEnabled { get; set; } = true;

    public void SetRecordingState(bool recording, bool paused)
    {
        _recording = recording;
        _paused = paused;
    }

    public void SetLastVideoAvailable(bool available)
    {
        _lastVideoAvailable = available;
    }

    public void UpdateQualityChecks(string screenshotFormat, int jpegQuality, string videoQuality)
    {
        _screenshotFormat = screenshotFormat;
        _jpegQuality = jpegQuality;
        _videoQuality = videoQuality;
    }

    public void SetTooltip(string text)
    {
        _tooltip = Truncate(string.IsNullOrWhiteSpace(text) ? "Скриншотер" : text, 127);
        var data = CreateData(NIF_TIP);
        data.szTip = _tooltip;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    public void Notify(string title, string text, Action? onClick = null)
    {
        if (!NotificationsEnabled)
            return;

        _balloonAction = onClick;
        var data = CreateData(NIF_INFO);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = NIIF_INFO;
        data.uTimeoutOrVersion = 5000;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private NOTIFYICONDATA CreateData(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        szTip = _tooltip
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_TRAY)
            return IntPtr.Zero;

        var evt = (int)(lParam.ToInt64() & 0xFFFF);
        if (evt is WM_LBUTTONUP or WM_RBUTTONUP)
        {
            ShowMenu();
            handled = true;
        }
        else if (evt == NIN_BALLOONUSERCLICK)
        {
            var action = _balloonAction;
            _balloonAction = null;
            action?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();

        Append(menu, MF_STRING, CmdRegion, "Скриншот области");
        Append(menu, MF_STRING, CmdWindow, "Скриншот активного окна");
        Append(menu, MF_STRING, CmdWindowPicker, "Скриншот с выбором окна");
        Append(menu, MF_STRING, CmdScreen, "Скриншот экрана");
        Append(menu, MF_STRING, CmdOpenImage, "Открыть изображение в редакторе…");
        AppendSeparator(menu);

        Append(menu, MF_STRING, CmdRecordArea, _recording ? "Остановить запись" : "Записать видео области");
        Append(menu, MF_STRING | (_recording ? MF_GRAYED : 0), CmdRecordScreen, "Записать видео экрана");
        Append(menu, MF_STRING | (_recording ? 0 : MF_GRAYED), CmdPause,
            _paused ? "Продолжить запись" : "Пауза записи");
        Append(menu, MF_STRING | (_recording ? MF_GRAYED : 0), CmdEditVideo, "Редактировать видео…");
        Append(menu, MF_STRING | (_recording || !_lastVideoAvailable ? MF_GRAYED : 0), CmdEditLast,
            "Редактировать последнее видео");
        AppendSeparator(menu);

        Append(menu, MF_POPUP, CreateScreenshotQualityMenu(), "Качество скриншотов");
        Append(menu, MF_POPUP, CreateVideoQualityMenu(), "Качество видео");
        AppendSeparator(menu);

        Append(menu, MF_STRING, CmdFloatingPanel, "Плавающая панель");
        Append(menu, MF_STRING, CmdSettings, "Настройки…");
        Append(menu, MF_STRING, CmdHotkeys, "Горячие клавиши…");
        Append(menu, MF_STRING, CmdOpenScreenshots, "Открыть папку скриншотов");
        Append(menu, MF_STRING, CmdOpenVideos, "Открыть папку видео");
        AppendSeparator(menu);
        Append(menu, MF_STRING, CmdAbout, "О программе");
        Append(menu, MF_STRING, CmdExit, "Выход");

        GetCursorPos(out var point);
        SetForegroundWindow(_hwnd);
        var command = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, point.X, point.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);

        if (command != 0)
            HandleCommand(command);
    }

    private IntPtr CreateScreenshotQualityMenu()
    {
        var menu = CreatePopupMenu();
        var current = QualityPresets.MatchScreenshotKey(_screenshotFormat, _jpegQuality);

        for (var i = 0; i < QualityPresets.Screenshots.Length; i++)
        {
            var preset = QualityPresets.Screenshots[i];
            var flags = MF_STRING | (preset.Key == current ? MF_CHECKED : 0);
            Append(menu, flags, CmdShotQualityBase + i, preset.Title);
        }

        AppendSeparator(menu);
        Append(menu, MF_STRING, CmdShotQualityCustom, "Настроить…");
        return menu;
    }

    private IntPtr CreateVideoQualityMenu()
    {
        var menu = CreatePopupMenu();
        for (var i = 0; i < QualityPresets.Videos.Length; i++)
        {
            var preset = QualityPresets.Videos[i];
            var flags = MF_STRING | (preset.Name == _videoQuality ? MF_CHECKED : 0);
            Append(menu, flags, CmdVideoQualityBase + i, preset.Name);
        }

        AppendSeparator(menu);
        Append(menu, MF_STRING, CmdVideoQualityCustom, "Настроить…");
        return menu;
    }

    private void HandleCommand(int command)
    {
        if (command >= CmdShotQualityBase && command < CmdShotQualityCustom)
        {
            var index = command - CmdShotQualityBase;
            if (index < QualityPresets.Screenshots.Length)
                ScreenshotQualityRequested?.Invoke(this, QualityPresets.Screenshots[index].Key);
            return;
        }

        if (command >= CmdVideoQualityBase && command < CmdVideoQualityCustom)
        {
            var index = command - CmdVideoQualityBase;
            if (index < QualityPresets.Videos.Length)
                VideoQualityRequested?.Invoke(this, QualityPresets.Videos[index].Name);
            return;
        }

        switch (command)
        {
            case CmdRegion:
                RegionScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdWindow:
                ActiveWindowScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdWindowPicker:
                WindowPickerScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdOpenImage:
                OpenImageInEditorRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdScreen:
                ScreenScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdRecordArea:
                RecordAreaRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdRecordScreen:
                RecordScreenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdPause:
                PauseRecordingRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdEditVideo:
                EditVideoRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdEditLast:
                EditLastVideoRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdShotQualityCustom:
                ScreenshotQualitySettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdVideoQualityCustom:
                VideoQualitySettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdFloatingPanel:
                FloatingPanelRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdSettings:
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdHotkeys:
                HotkeysSettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdOpenScreenshots:
                OpenScreenshotsFolderRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdOpenVideos:
                OpenVideosFolderRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdAbout:
                AboutRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CmdExit:
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private static void Append(IntPtr menu, int flags, int id, string text) =>
        AppendMenu(menu, (uint)flags, new IntPtr(id), text);

    private static void Append(IntPtr menu, int flags, IntPtr subMenu, string text) =>
        AppendMenu(menu, (uint)flags, subMenu, text);

    private static void AppendSeparator(IntPtr menu) =>
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..maxLength];

    private static IntPtr LoadAppIcon(out bool ownsIcon)
    {
        ownsIcon = false;
        var executable = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(executable))
        {
            try
            {
                if (ExtractIconEx(executable, 0, out var large, out var small, 1) > 0)
                {
                    var icon = small != IntPtr.Zero ? small : large;
                    if (icon != IntPtr.Zero)
                    {
                        if (large != IntPtr.Zero && large != icon)
                            DestroyIcon(large);
                        if (small != IntPtr.Zero && small != icon)
                            DestroyIcon(small);
                        ownsIcon = true;
                        return icon;
                    }
                }
            }
            catch
            {
                // Используем системную иконку.
            }
        }

        return LoadIcon(IntPtr.Zero, new IntPtr(32512));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        var data = CreateData(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        if (_ownsIcon && _icon != IntPtr.Zero)
            DestroyIcon(_icon);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd,
        IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out IntPtr largeIcon, out IntPtr smallIcon,
        uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
