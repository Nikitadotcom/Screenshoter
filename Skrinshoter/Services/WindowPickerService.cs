using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace SkrinshoterClone.Services;

/// <summary>
/// Определяет окно или элемент интерфейса под курсором для снимка.
/// Сначала идёт по z-порядку окон (Win32), затем уточняет элемент через
/// UI Automation и дочерние окна.
/// </summary>
public sealed class WindowPickerService
{
    public readonly record struct Target(Rect Bounds, string Title, string Kind);

    private const uint GwHwndNext = 2;
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020;
    private const int DwmwaExtendedFrameBounds = 9;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };

    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private IntPtr _cachedRoot;
    private AutomationElement? _cachedRootElement;

    public Target? FindTargetAt(int screenX, int screenY)
    {
        var hwnd = FindTopWindowAt(screenX, screenY);
        if (hwnd == IntPtr.Zero)
            return null;

        var best = new Target(GetWindowBounds(hwnd), GetWindowTitle(hwnd), "Окно");

        if (TryFindChildWindow(hwnd, screenX, screenY, out var childBounds, out var childTitle))
        {
            var child = new Target(childBounds, childTitle, "Элемент");
            best = Smaller(best, child);
        }

        try
        {
            var root = GetRootElement(hwnd);
            if (root != null)
            {
                var element = FindDeepestElement(root, screenX, screenY);
                if (element != null)
                {
                    var bounds = element.Current.BoundingRectangle;
                    if (IsUsableRect(bounds) && bounds.Contains(new Point(screenX, screenY)))
                    {
                        var name = GetElementName(element);
                        best = Smaller(best, new Target(bounds, name, "Элемент"));
                    }
                }
            }
        }
        catch
        {
            // UI Automation может быть недоступен для конкретного приложения.
        }

        return IsUsableRect(best.Bounds) ? best : null;
    }

    private IntPtr FindTopWindowAt(int x, int y)
    {
        var hwnd = GetTopWindow(IntPtr.Zero);
        while (hwnd != IntPtr.Zero)
        {
            if (IsWindowVisible(hwnd) && !IsIconic(hwnd) && !IsOwnWindow(hwnd) &&
                (GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() & WsExTransparent) == 0 &&
                !IsShellSurface(hwnd))
            {
                var bounds = GetWindowBounds(hwnd);
                if (IsUsableRect(bounds) && bounds.Contains(new Point(x, y)))
                    return hwnd;
            }

            hwnd = GetWindow(hwnd, GwHwndNext);
        }

        return IntPtr.Zero;
    }

    private bool TryFindChildWindow(IntPtr root, int x, int y, out Rect bounds, out string title)
    {
        var best = Rect.Empty;
        var bestTitle = string.Empty;

        EnumChildWindows(root, (child, _) =>
        {
            if (!IsWindowVisible(child) || IsOwnWindow(child) ||
                (GetWindowLongPtr(child, GwlExStyle).ToInt64() & WsExTransparent) != 0)
                return true;

            var childBounds = GetWindowBounds(child);
            if (!IsUsableRect(childBounds) || !childBounds.Contains(new Point(x, y)))
                return true;

            if (best.IsEmpty ||
                childBounds.Width * childBounds.Height < best.Width * best.Height)
            {
                best = childBounds;
                bestTitle = GetWindowTitle(child);
            }

            return true;
        }, IntPtr.Zero);

        bounds = best;
        title = string.IsNullOrWhiteSpace(bestTitle) ? "Элемент" : bestTitle;
        return !best.IsEmpty;
    }

    private AutomationElement? GetRootElement(IntPtr hwnd)
    {
        if (_cachedRoot == hwnd)
            return _cachedRootElement;

        _cachedRoot = hwnd;
        _cachedRootElement = AutomationElement.FromHandle(hwnd);
        return _cachedRootElement;
    }

    private static AutomationElement? FindDeepestElement(AutomationElement root, int x, int y)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = root;

        for (var depth = 0; depth < 80; depth++)
        {
            AutomationElement? next = null;
            AutomationElement? child;
            try
            {
                child = walker.GetFirstChild(current);
            }
            catch
            {
                break;
            }

            while (child != null)
            {
                var contains = false;
                try
                {
                    if (!child.Current.IsOffscreen)
                    {
                        var bounds = child.Current.BoundingRectangle;
                        contains = IsUsableRect(bounds) && bounds.Contains(new Point(x, y));
                    }
                }
                catch
                {
                    // Пропускаем элемент, свойства которого недоступны.
                }

                if (contains)
                {
                    next = child;
                    break;
                }

                try
                {
                    child = walker.GetNextSibling(child);
                }
                catch
                {
                    break;
                }
            }

            if (next == null)
                break;

            current = next;
        }

        return current;
    }

    private static string GetElementName(AutomationElement element)
    {
        try
        {
            var name = element.Current.Name;
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();

            var type = element.Current.LocalizedControlType;
            return string.IsNullOrWhiteSpace(type) ? "Элемент" : type;
        }
        catch
        {
            return "Элемент";
        }
    }

    private static Target Smaller(Target first, Target second)
    {
        if (!IsUsableRect(second.Bounds))
            return first;

        var firstArea = first.Bounds.Width * first.Bounds.Height;
        var secondArea = second.Bounds.Width * second.Bounds.Height;
        return secondArea < firstArea ? second : first;
    }

    private static bool IsUsableRect(Rect rect) =>
        !rect.IsEmpty && rect.Width >= 4 && rect.Height >= 4 &&
        rect.Width < 20000 && rect.Height < 20000;

    private static Rect GetWindowBounds(IntPtr hwnd)
    {
        var rect = new RECT();
        var result = DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out rect,
            Marshal.SizeOf<RECT>());
        if (result != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            GetWindowRect(hwnd, out rect);

        return new Rect(rect.Left, rect.Top,
            Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
    }

    private bool IsOwnWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == _ownPid;
    }

    private static bool IsShellSurface(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, sb.Capacity);
        return ShellClasses.Contains(sb.ToString());
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetWindowText(hwnd, sb, sb.Capacity);
        if (!string.IsNullOrWhiteSpace(sb.ToString()))
            return sb.ToString().Trim();

        var cls = new StringBuilder(128);
        GetClassName(hwnd, cls, cls.Capacity);
        return string.IsNullOrWhiteSpace(cls.ToString()) ? "Окно" : cls.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hWnd, EnumChildProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
}
