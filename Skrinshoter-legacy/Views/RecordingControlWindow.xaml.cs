using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

public sealed class RecordingFinishedEventArgs : EventArgs
{
    public RecordingFinishedEventArgs(string? path, bool canceled, string? error = null)
    {
        Path = path;
        Canceled = canceled;
        Error = error;
    }

    public string? Path { get; }
    public bool Canceled { get; }
    public string? Error { get; }
}

public partial class RecordingControlWindow : Window
{
    private const int SWP_NOACTIVATE = 0x0010;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly RecordingService _service;
    private readonly Rect _areaPixels;
    private readonly DispatcherTimer _timer;
    private bool _finished;

    public RecordingControlWindow(RecordingService service, string outputPath, Rect areaPixels)
    {
        InitializeComponent();
        _service = service;
        _areaPixels = areaPixels;
        OutputPath = outputPath;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
            (_, _) => UpdateTimer(), Dispatcher);
        _timer.Start();

        service.StateChanged += Service_StateChanged;
        RefreshState();

        Loaded += (_, _) =>
        {
            PlaceNearArea();
            Opacity = 1;
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            service.StateChanged -= Service_StateChanged;
        };
        Closing += RecordingControlWindow_Closing;
    }

    public string OutputPath { get; }

    public event EventHandler<RecordingFinishedEventArgs>? Finished;

    private void Service_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshState);
            return;
        }

        RefreshState();
    }

    public void RefreshState()
    {
        if (_service.IsPaused)
        {
            PauseGlyph.Visibility = Visibility.Collapsed;
            PlayGlyph.Visibility = Visibility.Visible;
            PauseButton.ToolTip = "Продолжить";
            AutomationProperties.SetName(PauseButton, "Продолжить");
            Dot.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x5C));
            TimerText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x97));
        }
        else
        {
            PauseGlyph.Visibility = Visibility.Visible;
            PlayGlyph.Visibility = Visibility.Collapsed;
            PauseButton.ToolTip = "Пауза";
            AutomationProperties.SetName(PauseButton, "Пауза");
            Dot.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x66));
            TimerText.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xFA));
        }

        UpdateTimer();
    }

    private void UpdateTimer()
    {
        var elapsed = _service.Elapsed;
        TimerText.Text = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private void PlaceNearArea()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = (int)Math.Round(Width * dpi.DpiScaleX);
            var height = (int)Math.Round(Height * dpi.DpiScaleY);

            var virtualScreen = ScreenInfo.GetVirtualScreen();
            var fullDesktop =
                Math.Abs(_areaPixels.X - virtualScreen.Left) < 2 &&
                Math.Abs(_areaPixels.Y - virtualScreen.Top) < 2 &&
                Math.Abs(_areaPixels.Width - virtualScreen.Width) < 2 &&
                Math.Abs(_areaPixels.Height - virtualScreen.Height) < 2;

            var centerX = (int)Math.Round(_areaPixels.X + _areaPixels.Width / 2);
            var centerY = (int)Math.Round(_areaPixels.Y + _areaPixels.Height / 2);
            var work = fullDesktop
                ? ScreenInfo.GetPrimaryWorkArea()
                : ScreenInfo.GetWorkAreaForPoint(centerX, centerY);

            var x = centerX - width / 2;
            x = Math.Clamp(x, work.Left + 8, Math.Max(work.Left + 8, work.Right - width - 8));

            if (fullDesktop)
            {
                x = work.Left + (work.Width - width) / 2;
            }

            var below = (int)Math.Round(_areaPixels.Bottom + 14);
            var above = (int)Math.Round(_areaPixels.Top - height - 14);
            int y;
            if (fullDesktop)
                y = work.Bottom - height - 16;
            else if (below + height <= work.Bottom - 8)
                y = below;
            else if (above >= work.Top + 8)
                y = above;
            else
                y = work.Bottom - height - 8;

            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, HwndTopmost, x, y, width, height, SWP_NOACTIVATE);

            try
            {
                SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
            }
            catch
            {
                // Панель и так размещается вне записываемой области, когда это возможно.
            }
        }
        catch
        {
            // Если позиционирование не удалось, останется позиция по умолчанию.
        }
    }

    private async void Pause_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _service.TogglePauseAsync();
            RefreshState();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Пауза записи", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) => await StopAndCloseAsync();

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Отменить запись? Видеофайл будет удалён.", "Отмена записи",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        if (_finished)
            return;
        _finished = true;
        SetButtonsEnabled(false);
        await _service.CancelAsync();
        Finished?.Invoke(this, new RecordingFinishedEventArgs(null, true));
        Close();
    }

    public async Task StopAndCloseAsync()
    {
        if (_finished)
            return;
        _finished = true;
        SetButtonsEnabled(false);
        try
        {
            var path = await _service.StopAsync();
            Finished?.Invoke(this, new RecordingFinishedEventArgs(path, false));
        }
        catch (Exception ex)
        {
            Finished?.Invoke(this, new RecordingFinishedEventArgs(null, false, ex.Message));
        }

        Close();
    }

    private void SetButtonsEnabled(bool enabled)
    {
        PauseButton.IsEnabled = enabled;
        StopButton.IsEnabled = enabled;
        CancelButton.IsEnabled = enabled;
    }

    private async void RecordingControlWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_finished || !_service.IsRecording)
            return;

        e.Cancel = true;
        await StopAndCloseAsync();
    }

    private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;

        if (e.OriginalSource is DependencyObject source && FindButton(source) != null)
            return;

        DragMove();
    }

    private static System.Windows.Controls.Button? FindButton(DependencyObject source)
    {
        var current = source;
        while (current != null)
        {
            if (current is System.Windows.Controls.Button button)
                return button;
            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy,
        int uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
