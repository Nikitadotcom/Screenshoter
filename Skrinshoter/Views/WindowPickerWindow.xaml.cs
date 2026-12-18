using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>
/// Полноэкранный слой выбора окна или элемента по «замороженному» снимку.
/// Подсвечивает цель под курсором и возвращает её прямоугольник в пикселях.
/// </summary>
public partial class WindowPickerWindow : Window
{
    private readonly BitmapSource _background;
    private readonly Rect _virtualRect;
    private readonly WindowPickerService _picker = new();
    private readonly DispatcherTimer _timer;
    private readonly Rectangle[] _dims = new Rectangle[4];

    private Border _targetBorder = null!;
    private Border _targetLabel = null!;
    private TextBlock _targetText = null!;
    private Rect _targetPx = Rect.Empty;
    private string _targetTitle = string.Empty;

    public WindowPickerWindow(BitmapSource background, Rect virtualRect)
    {
        InitializeComponent();
        _background = background;
        _virtualRect = virtualRect;
        ScreenImage.Source = background;

        CreateAdorners();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => UpdateTarget();

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    public Rect TargetRectPixels => _targetPx;

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        Activate();
        Focus();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PositionHint));
        UpdateTarget();
        _timer.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        ScreenImage.Source = null;
    }

    private void CreateAdorners()
    {
        var dimBrush = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
        dimBrush.Freeze();

        for (var i = 0; i < _dims.Length; i++)
        {
            _dims[i] = new Rectangle
            {
                Fill = dimBrush,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Overlay.Children.Add(_dims[i]);
        }

        _targetBorder = new Border
        {
            BorderBrush = (Brush)FindResource("AccentBrush"),
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Overlay.Children.Add(_targetBorder);

        _targetText = new TextBlock
        {
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 480
        };

        _targetLabel = new Border
        {
            Background = (Brush)FindResource("GlassBrush"),
            BorderBrush = (Brush)FindResource("GlassBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 4, 9, 4),
            Child = _targetText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Overlay.Children.Add(_targetLabel);
    }

    private void UpdateTarget()
    {
        if (_background == null || Overlay.ActualWidth < 1 || Overlay.ActualHeight < 1)
            return;

        if (!GetCursorPos(out var cursor))
            return;

        var target = _picker.FindTargetAt(cursor.X, cursor.Y);
        var pixels = target?.Bounds ?? _virtualRect;
        pixels = Rect.Intersect(pixels, _virtualRect);
        if (pixels.IsEmpty)
        {
            pixels = _virtualRect;
            target = null;
        }

        _targetPx = pixels;
        _targetTitle = target?.Title ?? "Рабочий стол";

        var scaleX = _background.PixelWidth / Overlay.ActualWidth;
        var scaleY = _background.PixelHeight / Overlay.ActualHeight;
        var rect = new Rect(
            (pixels.X - _virtualRect.X) / scaleX,
            (pixels.Y - _virtualRect.Y) / scaleY,
            pixels.Width / scaleX,
            pixels.Height / scaleY);

        UpdateAdorners(rect, pixels);
    }

    private void UpdateAdorners(Rect rect, Rect pixels)
    {
        var width = Overlay.ActualWidth;
        var height = Overlay.ActualHeight;
        if (width < 1 || height < 1)
            return;

        var left = Math.Clamp(rect.Left, 0, width);
        var top = Math.Clamp(rect.Top, 0, height);
        var right = Math.Clamp(rect.Right, 0, width);
        var bottom = Math.Clamp(rect.Bottom, 0, height);

        SetRect(_dims[0], 0, 0, width, top);
        SetRect(_dims[1], 0, bottom, width, height - bottom);
        SetRect(_dims[2], 0, top, left, bottom - top);
        SetRect(_dims[3], right, top, width - right, bottom - top);

        var showDims = right - left < width - 1 || bottom - top < height - 1;
        foreach (var dim in _dims)
            dim.Visibility = showDims ? Visibility.Visible : Visibility.Collapsed;

        Canvas.SetLeft(_targetBorder, left);
        Canvas.SetTop(_targetBorder, top);
        _targetBorder.Width = Math.Max(1, right - left);
        _targetBorder.Height = Math.Max(1, bottom - top);
        _targetBorder.Visibility = Visibility.Visible;

        _targetText.Text = $"{_targetTitle} · {(int)Math.Round(pixels.Width)}×{(int)Math.Round(pixels.Height)}";
        _targetLabel.MaxWidth = Math.Max(120, width - 24);

        var labelTop = top - 32;
        if (labelTop < 4)
            labelTop = Math.Min(height - 34, bottom + 8);
        var labelLeft = Math.Clamp(left, 8, Math.Max(8, width - 300));

        Canvas.SetLeft(_targetLabel, labelLeft);
        Canvas.SetTop(_targetLabel, labelTop);
        _targetLabel.Visibility = Visibility.Visible;
    }

    private static void SetRect(FrameworkElement element, double left, double top, double width, double height)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        element.Width = Math.Max(0, width);
        element.Height = Math.Max(0, height);
    }

    private void PositionHint()
    {
        if (!GetCursorPos(out var cursor))
            return;

        var monitor = MonitorFromPoint(cursor, 2);
        if (monitor == IntPtr.Zero)
            return;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;

        var monitorLeft = info.rcMonitor.Left;
        var monitorTop = info.rcMonitor.Top;
        var monitorWidth = info.rcMonitor.Right - info.rcMonitor.Left;

        var relativeLeft = monitorLeft - Left;
        var relativeTop = monitorTop - Top;

        HintBorder.HorizontalAlignment = HorizontalAlignment.Left;
        HintBorder.Margin = new Thickness(
            Math.Max(8, relativeLeft + (monitorWidth - HintBorder.ActualWidth) / 2),
            Math.Max(8, relativeTop + 20),
            0,
            0);
    }

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        UpdateTarget();
        if (_targetPx.IsEmpty)
            return;

        DialogResult = true;
        Close();
    }

    private void Overlay_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        DialogResult = false;
        Close();
        e.Handled = true;
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => PositionHint();

    private struct POINT
    {
        public int X;
        public int Y;
    }

    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
