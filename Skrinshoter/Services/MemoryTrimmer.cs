using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace SkrinshoterClone.Services;

/// <summary>
/// Возвращает неиспользуемую память системе, когда приложение свёрнуто в трей.
/// Для фоновой утилиты это важнее скорости повторного открытия редактора.
/// </summary>
public static class MemoryTrimmer
{
    private static DispatcherTimer? _timer;

    public static void Schedule(TimeSpan? delay = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null)
            return;

        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => Schedule(delay));
            return;
        }

        if (_timer == null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, dispatcher);
            _timer.Tick += OnTick;
        }

        _timer.Stop();
        _timer.Interval = delay ?? TimeSpan.FromSeconds(2);
        _timer.Start();
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        _timer?.Stop();

        // Не трогаем память, пока на экране есть окна приложения.
        if (Application.Current?.Windows.OfType<Window>().Any(window => window.IsVisible) == true)
            return;

        Trim();
    }

    private static void Trim()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

            using var process = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Освобождение памяти не должно влиять на работу приложения.
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimumWorkingSetSize,
        IntPtr maximumWorkingSetSize);
}
