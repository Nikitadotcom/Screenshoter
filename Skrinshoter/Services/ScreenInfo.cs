using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SkrinshoterClone.Services;

public readonly record struct ScreenArea(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

/// <summary>Работа с мониторами без System.Windows.Forms.</summary>
public static class ScreenInfo
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    public static ScreenArea GetCursorWorkArea()
    {
        return GetCursorPos(out var point)
            ? GetWorkAreaForPoint(point.X, point.Y)
            : GetPrimaryWorkArea();
    }

    public static ScreenArea GetWorkAreaForPoint(int x, int y)
    {
        var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        return GetWorkArea(monitor) ?? GetVirtualScreen();
    }

    public static ScreenArea GetPrimaryWorkArea()
    {
        var monitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        return GetWorkArea(monitor) ?? GetVirtualScreen();
    }

    public static IReadOnlyList<ScreenArea> GetWorkAreas()
    {
        var areas = new List<ScreenArea>();

        bool Collect(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                areas.Add(new ScreenArea(
                    info.rcWork.Left,
                    info.rcWork.Top,
                    Math.Max(1, info.rcWork.Right - info.rcWork.Left),
                    Math.Max(1, info.rcWork.Bottom - info.rcWork.Top)));
            }

            return true;
        }

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Collect, IntPtr.Zero);
        return areas;
    }

    public static ScreenArea GetVirtualScreen()
    {
        var x = GetSystemMetrics(76);
        var y = GetSystemMetrics(77);
        var width = GetSystemMetrics(78);
        var height = GetSystemMetrics(79);
        if (width <= 0 || height <= 0)
        {
            width = GetSystemMetrics(0);
            height = GetSystemMetrics(1);
        }

        return new ScreenArea(x, y, Math.Max(1, width), Math.Max(1, height));
    }

    private static ScreenArea? GetWorkArea(IntPtr monitor)
    {
        if (monitor == IntPtr.Zero)
            return null;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return null;

        return new ScreenArea(
            info.rcWork.Left,
            info.rcWork.Top,
            Math.Max(1, info.rcWork.Right - info.rcWork.Left),
            Math.Max(1, info.rcWork.Bottom - info.rcWork.Top));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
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
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
