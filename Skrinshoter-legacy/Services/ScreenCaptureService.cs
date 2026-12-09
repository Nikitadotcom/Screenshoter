using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DrawingPoint = System.Drawing.Point;
using DrawingSize = System.Drawing.Size;

namespace SkrinshoterClone.Services;

/// <summary>
/// Захват экрана через GDI (аналог ScreenCaptureGdi из оригинала).
/// </summary>
public sealed class ScreenCaptureService
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int CURSOR_SHOWING = 1;
    private const int DI_NORMAL = 3;

    public Rect GetVirtualScreenRect()
    {
        var x = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        var h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (w <= 0 || h <= 0)
        {
            x = 0;
            y = 0;
            w = Math.Max(1, GetSystemMetrics(0));
            h = Math.Max(1, GetSystemMetrics(1));
        }

        return new Rect(x, y, w, h);
    }

    public BitmapSource CaptureVirtualScreen(bool includeCursor) =>
        CaptureRect(GetVirtualScreenRect(), includeCursor);

    public BitmapSource CaptureRect(Rect rect, bool includeCursor)
    {
        var virtualRect = GetVirtualScreenRect();
        var target = Rect.Intersect(rect, virtualRect);
        if (target.IsEmpty || target.Width < 1 || target.Height < 1)
            target = virtualRect;

        var x = (int)Math.Round(target.X);
        var y = (int)Math.Round(target.Y);
        var w = Math.Max(1, (int)Math.Round(target.Width));
        var h = Math.Max(1, (int)Math.Round(target.Height));

        using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(x, y, 0, 0, new DrawingSize(w, h), CopyPixelOperation.SourceCopy);
            if (includeCursor)
                DrawCursor(graphics, x, y);
        }

        return ToBitmapSource(bitmap);
    }

    public (BitmapSource Image, Rect Rect) CaptureForegroundWindow(bool includeCursor)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || IsOwnWindow(hwnd))
            return (CaptureVirtualScreen(includeCursor), GetVirtualScreenRect());

        var rect = GetWindowBounds(hwnd);
        var virtualRect = GetVirtualScreenRect();
        var clipped = Rect.Intersect(rect, virtualRect);
        if (clipped.IsEmpty || clipped.Width < 4 || clipped.Height < 4)
            return (CaptureVirtualScreen(includeCursor), GetVirtualScreenRect());

        return (CaptureRect(clipped, includeCursor), clipped);
    }

    public (BitmapSource Image, Rect Rect) CaptureActiveMonitor(bool includeCursor)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd != IntPtr.Zero && !IsOwnWindow(hwnd))
        {
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var monitorRect = new Rect(
                        info.rcMonitor.Left,
                        info.rcMonitor.Top,
                        info.rcMonitor.Right - info.rcMonitor.Left,
                        info.rcMonitor.Bottom - info.rcMonitor.Top);
                    return (CaptureRect(monitorRect, includeCursor), monitorRect);
                }
            }
        }

        return (CaptureVirtualScreen(includeCursor), GetVirtualScreenRect());
    }

    public static BitmapSource Crop(BitmapSource source, Int32Rect region)
    {
        var x = Math.Clamp(region.X, 0, Math.Max(0, source.PixelWidth - 1));
        var y = Math.Clamp(region.Y, 0, Math.Max(0, source.PixelHeight - 1));
        var w = Math.Clamp(region.Width, 1, source.PixelWidth - x);
        var h = Math.Clamp(region.Height, 1, source.PixelHeight - y);
        var crop = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
        crop.Freeze();
        return crop;
    }

    private static Rect GetWindowBounds(IntPtr hwnd)
    {
        var rect = new RECT();
        var hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>());
        if (hr != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            GetWindowRect(hwnd, out rect);

        return new Rect(rect.Left, rect.Top, Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
    }

    private static bool IsOwnWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    private static void DrawCursor(Graphics graphics, int originX, int originY)
    {
        var cursorInfo = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref cursorInfo) || cursorInfo.flags != CURSOR_SHOWING || cursorInfo.hCursor == IntPtr.Zero)
            return;

        var hdc = graphics.GetHdc();
        try
        {
            DrawIconEx(
                hdc,
                cursorInfo.ptScreenPos.X - originX,
                cursorInfo.ptScreenPos.Y - originY,
                cursorInfo.hCursor,
                0,
                0,
                0,
                IntPtr.Zero,
                DI_NORMAL);
        }
        finally
        {
            graphics.ReleaseHdc(hdc);
        }
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        var handle = bitmap.GetHbitmap(Color.FromArgb(0));
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                handle,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth,
        int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
