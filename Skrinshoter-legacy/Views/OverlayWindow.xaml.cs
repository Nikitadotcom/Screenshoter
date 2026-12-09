using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Views;

/// <summary>
/// Полноэкранный слой выбора области по «замороженному» снимку экрана.
/// Возвращает выделение в пикселях исходного снимка.
/// </summary>
public partial class OverlayWindow : Window
{
    private BitmapSource _background;
    private readonly bool _forRecording;

    private Rectangle _dimTop = null!;
    private Rectangle _dimBottom = null!;
    private Rectangle _dimLeft = null!;
    private Rectangle _dimRight = null!;
    private Border _selectionBorder = null!;
    private Border _sizeLabel = null!;
    private TextBlock _sizeText = null!;

    private Point? _startPoint;
    private Point? _currentPoint;
    private bool _dragging;
    private Rect _selection = Rect.Empty;

    public OverlayWindow(BitmapSource background, bool forRecording, AppSettings settings)
    {
        InitializeComponent();
        _background = background;
        _forRecording = forRecording;

        ScreenImage.Source = background;
        HintText.Text = forRecording
            ? "Выделите область — запись начнётся сразу · Esc — отмена"
            : "Выделите область — редактор откроется сразу · Esc — отмена";
        OkButton.Content = forRecording ? "Начать запись" : "Готово";
        OkButton.Visibility = Visibility.Collapsed;

        CreateAdorners();

        Closed += (_, _) =>
        {
            ScreenImage.Source = null;
            _background = null!;
        };

        Loaded += (_, _) =>
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            Activate();
            Focus();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(PositionChrome));
        };
    }

    public Int32Rect SelectedRegionPixels { get; private set; }

    public Rect SelectedRegionDip => _selection;

    private void CreateAdorners()
    {
        var dimBrush = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        dimBrush.Freeze();

        _dimTop = MakeDim(dimBrush);
        _dimBottom = MakeDim(dimBrush);
        _dimLeft = MakeDim(dimBrush);
        _dimRight = MakeDim(dimBrush);

        _selectionBorder = new Border
        {
            BorderBrush = (Brush)FindResource("AccentBrush"),
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        _sizeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        };
        _sizeLabel = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(238, 14, 17, 24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 4, 9, 4),
            Child = _sizeText,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        Overlay.Children.Add(_dimTop);
        Overlay.Children.Add(_dimBottom);
        Overlay.Children.Add(_dimLeft);
        Overlay.Children.Add(_dimRight);
        Overlay.Children.Add(_selectionBorder);
        Overlay.Children.Add(_sizeLabel);
    }

    private static Rectangle MakeDim(Brush brush) => new()
    {
        Fill = brush,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed
    };

    /// <summary>
    /// Подсказка и кнопки позиционируются на мониторе под курсором, а не в центре
    /// всей виртуальной области (важно для нескольких мониторов).
    /// </summary>
    private void PositionChrome()
    {
        var monitor = GetCursorMonitor();
        var monitorLeft = monitor?.Left ?? (int)SystemParameters.VirtualScreenLeft;
        var monitorTop = monitor?.Top ?? (int)SystemParameters.VirtualScreenTop;
        var monitorWidth = monitor?.Width ?? (int)SystemParameters.VirtualScreenWidth;

        var relativeLeft = monitorLeft - Left;
        var relativeTop = monitorTop - Top;

        HintBorder.HorizontalAlignment = HorizontalAlignment.Left;
        HintBorder.Margin = new Thickness(
            Math.Max(8, relativeLeft + (monitorWidth - HintBorder.ActualWidth) / 2),
            Math.Max(8, relativeTop + 20),
            0,
            0);

        TopButtons.HorizontalAlignment = HorizontalAlignment.Left;
        TopButtons.Margin = new Thickness(
            Math.Max(8, relativeLeft + monitorWidth - TopButtons.ActualWidth - 16),
            Math.Max(8, relativeTop + 16),
            0,
            0);
    }

    private static Rect? GetCursorMonitor()
    {
        if (!GetCursorPos(out var point))
            return null;

        var monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
            return null;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return null;

        return new Rect(
            info.rcMonitor.Left,
            info.rcMonitor.Top,
            info.rcMonitor.Right - info.rcMonitor.Left,
            info.rcMonitor.Bottom - info.rcMonitor.Top);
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

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateAdorners();

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2 && _selection.Width > 3 && _selection.Height > 3)
        {
            Confirm();
            return;
        }

        _startPoint = e.GetPosition(Overlay);
        _currentPoint = _startPoint;
        _dragging = true;
        _selection = new Rect(_startPoint.Value, _startPoint.Value);
        Overlay.CaptureMouse();
        UpdateAdorners();
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _startPoint == null)
            return;

        _currentPoint = e.GetPosition(Overlay);
        _selection = MakeRect(_startPoint.Value, _currentPoint.Value);
        UpdateAdorners();
    }

    private void Overlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;

        _dragging = false;
        Overlay.ReleaseMouseCapture();

        if (_selection.Width < 3 || _selection.Height < 3)
        {
            _selection = Rect.Empty;
            _startPoint = null;
            _currentPoint = null;
        }

        UpdateAdorners();

        // И скриншот, и запись стартуют сразу после отпускания мыши.
        if (!_selection.IsEmpty)
            Confirm();
    }

    private Rect MakeRect(Point a, Point b)
    {
        var x = Math.Min(a.X, b.X);
        var y = Math.Min(a.Y, b.Y);
        var w = Math.Abs(a.X - b.X);
        var h = Math.Abs(a.Y - b.Y);
        x = Math.Clamp(x, 0, Math.Max(0, Overlay.ActualWidth));
        y = Math.Clamp(y, 0, Math.Max(0, Overlay.ActualHeight));
        w = Math.Clamp(w, 0, Math.Max(0, Overlay.ActualWidth - x));
        h = Math.Clamp(h, 0, Math.Max(0, Overlay.ActualHeight - y));
        return new Rect(x, y, w, h);
    }

    private void UpdateAdorners()
    {
        if (_background == null)
            return;

        var width = Overlay.ActualWidth;
        var height = Overlay.ActualHeight;

        if (_selection.IsEmpty || width < 1 || height < 1)
        {
            foreach (var dim in new[] { _dimTop, _dimBottom, _dimLeft, _dimRight })
                dim.Visibility = Visibility.Collapsed;
            _selectionBorder.Visibility = Visibility.Collapsed;
            _sizeLabel.Visibility = Visibility.Collapsed;
            return;
        }

        var left = _selection.Left;
        var top = _selection.Top;
        var right = _selection.Right;
        var bottom = _selection.Bottom;

        SetRect(_dimTop, 0, 0, width, top);
        SetRect(_dimBottom, 0, bottom, width, height - bottom);
        SetRect(_dimLeft, 0, top, left, bottom - top);
        SetRect(_dimRight, right, top, width - right, bottom - top);

        foreach (var dim in new[] { _dimTop, _dimBottom, _dimLeft, _dimRight })
            dim.Visibility = Visibility.Visible;

        Canvas.SetLeft(_selectionBorder, left);
        Canvas.SetTop(_selectionBorder, top);
        _selectionBorder.Width = Math.Max(0, right - left);
        _selectionBorder.Height = Math.Max(0, bottom - top);
        _selectionBorder.Visibility = Visibility.Visible;

        var scaleX = _background.PixelWidth / Math.Max(1, width);
        var scaleY = _background.PixelHeight / Math.Max(1, height);
        var pxWidth = Math.Max(1, (int)Math.Round((right - left) * scaleX));
        var pxHeight = Math.Max(1, (int)Math.Round((bottom - top) * scaleY));
        _sizeText.Text = $"{pxWidth} × {pxHeight}";

        var labelTop = bottom + 8;
        if (labelTop + 26 > height)
            labelTop = Math.Max(0, bottom - 30);
        Canvas.SetLeft(_sizeLabel, Math.Min(left, Math.Max(0, width - 110)));
        Canvas.SetTop(_sizeLabel, labelTop);
        _sizeLabel.Visibility = Visibility.Visible;
    }

    private static void SetRect(FrameworkElement element, double left, double top, double width, double height)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        element.Width = Math.Max(0, width);
        element.Height = Math.Max(0, height);
    }

    private void OkButton_Click(object sender, RoutedEventArgs e) => Confirm();

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            Confirm();
            e.Handled = true;
        }
    }

    private void Confirm()
    {
        if (_selection.IsEmpty || _selection.Width < 3 || _selection.Height < 3)
            return;

        var scaleX = _background.PixelWidth / Math.Max(1, Overlay.ActualWidth);
        var scaleY = _background.PixelHeight / Math.Max(1, Overlay.ActualHeight);

        var x = (int)Math.Round(_selection.X * scaleX);
        var y = (int)Math.Round(_selection.Y * scaleY);
        var w = (int)Math.Round(_selection.Width * scaleX);
        var h = (int)Math.Round(_selection.Height * scaleY);

        x = Math.Clamp(x, 0, Math.Max(0, _background.PixelWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, _background.PixelHeight - 1));
        w = Math.Clamp(w, 1, _background.PixelWidth - x);
        h = Math.Clamp(h, 1, _background.PixelHeight - y);

        if (w < 2 || h < 2)
            return;

        SelectedRegionPixels = new Int32Rect(x, y, w, h);
        DialogResult = true;
        Close();
    }
}
