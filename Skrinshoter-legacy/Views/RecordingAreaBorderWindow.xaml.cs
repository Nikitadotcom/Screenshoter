using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SkrinshoterClone.Views;

/// <summary>
/// Тонкая рамка вокруг записываемой области. Рисуется снаружи захватываемого
/// прямоугольника, поэтому не попадает в видео, но остаётся видимой на экране.
/// Окно не активируется и пропускает клики насквозь.
/// </summary>
public partial class RecordingAreaBorderWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    private static readonly Brush RecordingBrush = Freeze(Color.FromRgb(0xFF, 0x5A, 0x66));
    private static readonly Brush PausedBrush = Freeze(Color.FromRgb(0xFF, 0xB4, 0x5C));

    private readonly Rect _areaPixels;

    public RecordingAreaBorderWindow(Rect areaPixels)
    {
        InitializeComponent();
        _areaPixels = areaPixels;
    }

    public void SetPaused(bool paused)
    {
        Outline.BorderBrush = paused ? PausedBrush : RecordingBrush;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE,
            new IntPtr(exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

        try
        {
            SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
        }
        catch
        {
            // На старых сборках Windows константа может быть недоступна —
            // рамка и так лежит снаружи записываемой области.
        }

        PlaceAroundArea(hwnd);
        Opacity = 1;
    }

    private void PlaceAroundArea(IntPtr hwnd)
    {
        const int margin = 6;
        var x = (int)Math.Round(_areaPixels.X) - margin;
        var y = (int)Math.Round(_areaPixels.Y) - margin;
        var width = Math.Max(1, (int)Math.Round(_areaPixels.Width) + margin * 2);
        var height = Math.Max(1, (int)Math.Round(_areaPixels.Height) + margin * 2);

        if (!SetWindowPos(hwnd, HwndTopmost, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW))
        {
            // Резервный вариант в координатах WPF (полезно при нестандартном DPI).
            Left = _areaPixels.X - margin;
            Top = _areaPixels.Y - margin;
            Width = width;
            Height = height;
        }
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy,
        int uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
