using System.Runtime.InteropServices;

namespace SkrinshoterClone.Controls;

/// <summary>
/// Глобальный низкоуровневый хук клавиатуры. Нужен только на время, пока поле
/// горячей клавиши в фокусе: он позволяет поймать PrintScreen и комбинации,
/// которые уже заняты другим приложением, и не даёт системе их обработать.
/// </summary>
internal sealed class LowLevelKeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    private HookProc? _proc;
    private IntPtr _hook;
    private int _capturedVirtualKey;

    /// <summary>Возвращает true, если нажатие нужно проглотить.</summary>
    public event Func<int, int, bool>? KeyDown;

    public bool IsRunning => _hook != IntPtr.Zero;

    public bool Start()
    {
        if (_hook != IntPtr.Zero)
            return true;

        _proc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero)
            return;

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _capturedVirtualKey = 0;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var virtualKey = (int)info.vkCode;

            if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
            {
                if (KeyDown?.Invoke(virtualKey, GetModifiers()) == true)
                {
                    _capturedVirtualKey = virtualKey;
                    return new IntPtr(1);
                }
            }
            else if ((message is WM_KEYUP or WM_SYSKEYUP) && _capturedVirtualKey != 0)
            {
                if (virtualKey == _capturedVirtualKey)
                {
                    _capturedVirtualKey = 0;
                    return new IntPtr(1);
                }
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static int GetModifiers()
    {
        var modifiers = 0;
        if (IsDown(VK_CONTROL))
            modifiers |= 1;
        if (IsDown(VK_SHIFT))
            modifiers |= 2;
        if (IsDown(VK_MENU))
            modifiers |= 4;
        if (IsDown(VK_LWIN) || IsDown(VK_RWIN))
            modifiers |= 8;
        return modifiers;
    }

    private static bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    public void Dispose() => Stop();

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
