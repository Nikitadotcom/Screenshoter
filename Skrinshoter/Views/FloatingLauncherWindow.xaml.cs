using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>
/// Маленькая плавающая панель поверх окон для быстрого доступа к функциям.
/// Умеет прилипать к краям экрана и сворачиваться в полусферу.
/// </summary>
public partial class FloatingLauncherWindow : Window
{
    private enum PanelState
    {
        Floating,
        DockedCollapsed,
        DockedExpanded
    }

    private enum DockEdge
    {
        None,
        Left,
        Right,
        Top,
        Bottom
    }

    private const uint WdaExcludeFromCapture = 0x00000011;
    private const double ExpandedWidth = 368;
    private const double ExpandedHeight = 54;
    private const double CollapsedSize = 50;
    private const double DockThreshold = 30;
    private const double TabRadius = 28;
    private const double IdleFadeSeconds = 10;
    private const double HoverFadeSeconds = 0.5;
    private const double AutoCollapseSeconds = 5;

    private readonly DispatcherTimer _autoCollapseTimer;

    private bool _collapsed;
    private bool _placed;
    private bool _dragArmed;
    private Point _dragStart;
    private POINT _dragStartScreen;

    private PanelState _state = PanelState.Floating;
    private DockEdge _dockEdge = DockEdge.None;
    private ScreenArea _dockWorkArea;
    private double _dockCenter;
    private int _idleOpacityPercent = 20;

    public FloatingLauncherWindow()
    {
        InitializeComponent();
        Width = ExpandedWidth;
        Height = ExpandedHeight;

        _autoCollapseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(AutoCollapseSeconds)
        };
        _autoCollapseTimer.Tick += (_, _) =>
        {
            _autoCollapseTimer.Stop();
            if (_state == PanelState.DockedExpanded && !IsMouseOver)
                CollapseToTab();
        };

        MouseEnter += (_, _) => OnMouseEnter();
        MouseLeave += (_, _) => OnMouseLeave();
        MouseMove += Window_MouseMove;
        MouseLeftButtonUp += Window_MouseLeftButtonUp;
        LostMouseCapture += (_, _) => _dragArmed = false;

        Loaded += (_, _) =>
        {
            PlaceAtDefaultPosition();
            if (!IsMouseOver)
                StartIdleFade();
            else
                AnimateOpacity(1, HoverFadeSeconds);
        };
    }

    public event EventHandler? RegionScreenshotRequested;
    public event EventHandler? WindowScreenshotRequested;
    public event EventHandler? WindowPickerRequested;
    public event EventHandler? ScreenScreenshotRequested;
    public event EventHandler? EditorRequested;
    public event EventHandler? RecordAreaRequested;
    public event EventHandler? RecordScreenRequested;
    public event EventHandler? SettingsRequested;

    public bool IsCollapsed => _collapsed || _state == PanelState.DockedCollapsed;

    public void Expand()
    {
        if (_state == PanelState.DockedCollapsed)
        {
            ExpandAttached();
            return;
        }

        if (_collapsed)
            SetCollapsed(false);
    }

    public void SetIdleOpacity(int percent)
    {
        _idleOpacityPercent = Math.Clamp(percent, 10, 100);

        if (_state == PanelState.DockedExpanded)
            return;

        if (IsMouseOver)
            AnimateOpacity(1, HoverFadeSeconds);
        else
            AnimateOpacity(IdleOpacity, HoverFadeSeconds);
    }

    private double IdleOpacity => _idleOpacityPercent / 100.0;

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture);
        }
        catch
        {
            // На старых версиях Windows панель может попасть в снимок.
        }
    }

    private void PlaceAtDefaultPosition()
    {
        if (_placed)
            return;
        _placed = true;
        try
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - Width - 20;
            Top = work.Top + 20;
        }
        catch
        {
            // Позиция по умолчанию.
        }
    }

    private void OnMouseEnter()
    {
        _autoCollapseTimer.Stop();
        if (_state != PanelState.DockedExpanded)
            AnimateOpacity(1, HoverFadeSeconds);
    }

    private void OnMouseLeave()
    {
        if (_state == PanelState.DockedExpanded)
        {
            _autoCollapseTimer.Stop();
            _autoCollapseTimer.Start();
            return;
        }

        StartIdleFade();
    }

    private void StartIdleFade() =>
        AnimateOpacity(IdleOpacity, IdleFadeSeconds);

    private void AnimateOpacity(double target, double seconds)
    {
        var animation = new DoubleAnimation
        {
            To = Math.Clamp(target, 0, 1),
            Duration = TimeSpan.FromSeconds(Math.Max(0.05, seconds)),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void SetCollapsed(bool collapsed)
    {
        if (_state == PanelState.DockedExpanded && collapsed)
        {
            CollapseToTab();
            return;
        }

        if (_state == PanelState.DockedCollapsed && !collapsed)
        {
            ExpandAttached();
            return;
        }

        if (_state != PanelState.Floating)
            return;

        _collapsed = collapsed;
        UpdateContentVisibility();

        Width = collapsed ? CollapsedSize : ExpandedWidth;
        Height = collapsed ? CollapsedSize : ExpandedHeight;
        AppIcon.ToolTip = collapsed ? "Развернуть панель" : "Свернуть панель или перетащить";
        UpdateOrientation(Orientation.Horizontal);
    }

    private void UpdateContentVisibility()
    {
        var visible = _state == PanelState.DockedCollapsed || _collapsed
            ? Visibility.Collapsed
            : Visibility.Visible;

        FunctionsSeparator.Visibility = visible;
        FunctionsPanel.Visibility = visible;
        ControlsSeparator.Visibility = visible;
        WindowControls.Visibility = visible;
        LayoutPanel.Visibility = Visibility.Visible;
    }

    private void UpdateOrientation(Orientation orientation)
    {
        LayoutPanel.Orientation = orientation;
        FunctionsPanel.Orientation = orientation;

        if (orientation == Orientation.Horizontal)
        {
            FunctionsSeparator.Width = 1;
            FunctionsSeparator.Height = 26;
            FunctionsSeparator.Margin = new Thickness(6, 0, 6, 0);
            ControlsSeparator.Width = 1;
            ControlsSeparator.Height = 26;
            ControlsSeparator.Margin = new Thickness(5, 0, 5, 0);
            WindowControls.Orientation = Orientation.Vertical;
        }
        else
        {
            FunctionsSeparator.Width = 26;
            FunctionsSeparator.Height = 1;
            FunctionsSeparator.Margin = new Thickness(0, 6, 0, 6);
            ControlsSeparator.Width = 26;
            ControlsSeparator.Height = 1;
            ControlsSeparator.Margin = new Thickness(0, 5, 0, 5);
            WindowControls.Orientation = Orientation.Horizontal;
        }
    }

    private void AppIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        e.Handled = true;
        GetCursorPos(out _dragStartScreen);

        if (_state != PanelState.Floating)
        {
            ArmDockDrag(e);
            return;
        }

        var startLeft = Left;
        var startTop = Top;

        try
        {
            Activate();
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена — обработаем нажатие как клик.
        }

        var moved = Math.Abs(Left - startLeft) > 3 || Math.Abs(Top - startTop) > 3;
        if (!moved)
            SetCollapsed(!_collapsed);
        else
            TryDock();
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (FindButton(e.OriginalSource as DependencyObject) != null)
            return;

        GetCursorPos(out _dragStartScreen);

        if (_state != PanelState.Floating)
        {
            ArmDockDrag(e);
            return;
        }

        if (_collapsed)
        {
            SetCollapsed(false);
            e.Handled = true;
            return;
        }

        var startLeft = Left;
        var startTop = Top;

        try
        {
            Activate();
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена.
        }

        var moved = Math.Abs(Left - startLeft) > 3 || Math.Abs(Top - startTop) > 3;
        if (moved)
            TryDock();
    }

    private void ArmDockDrag(MouseButtonEventArgs e)
    {
        _dragArmed = true;
        _dragStart = e.GetPosition(this);
        GetCursorPos(out _dragStartScreen);
        Activate();
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragArmed)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragArmed = false;
            ReleaseMouseCapture();
            return;
        }

        var point = e.GetPosition(this);
        if (Math.Abs(point.X - _dragStart.X) < 4 && Math.Abs(point.Y - _dragStart.Y) < 4)
            return;

        _dragArmed = false;
        ReleaseMouseCapture();
        DetachFromDock();

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена.
        }

        TryDock();
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragArmed)
            return;

        _dragArmed = false;
        ReleaseMouseCapture();

        if (_state == PanelState.DockedCollapsed)
            ExpandAttached();
        else if (_state == PanelState.DockedExpanded)
            CollapseToTab();
    }

    private bool TryDock()
    {
        if (_state != PanelState.Floating)
            return false;

        if (!GetCursorPos(out var cursor))
            return false;

        var dx = cursor.X - _dragStartScreen.X;
        var dy = cursor.Y - _dragStartScreen.Y;

        bool Preferred(DockEdge edge)
        {
            if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6)
                return true;

            if (Math.Abs(dx) >= Math.Abs(dy))
                return dx >= 0 ? edge == DockEdge.Right : edge == DockEdge.Left;

            return dy >= 0 ? edge == DockEdge.Bottom : edge == DockEdge.Top;
        }

        var areas = ScreenInfo.GetWorkAreas();
        (ScreenArea Work, DockEdge Edge, int Distance)? nearest = null;

        void Consider(ScreenArea area, DockEdge edge, int distance, bool onlyPreferred)
        {
            if (distance > DockThreshold || (onlyPreferred && !Preferred(edge)))
                return;

            if (nearest == null || distance < nearest.Value.Distance)
                nearest = (area, edge, distance);
        }

        foreach (var area in areas)
        {
            Consider(area, DockEdge.Left, Math.Abs(cursor.X - area.Left), onlyPreferred: true);
            Consider(area, DockEdge.Right, Math.Abs(area.Right - cursor.X), onlyPreferred: true);
            Consider(area, DockEdge.Top, Math.Abs(cursor.Y - area.Top), onlyPreferred: true);
            Consider(area, DockEdge.Bottom, Math.Abs(area.Bottom - cursor.Y), onlyPreferred: true);
        }

        // Если направление не помогло (например, панель уже стояла у края),
        // допускаем любой ближайший край.
        if (nearest == null)
        {
            foreach (var area in areas)
            {
                Consider(area, DockEdge.Left, Math.Abs(cursor.X - area.Left), onlyPreferred: false);
                Consider(area, DockEdge.Right, Math.Abs(area.Right - cursor.X), onlyPreferred: false);
                Consider(area, DockEdge.Top, Math.Abs(cursor.Y - area.Top), onlyPreferred: false);
                Consider(area, DockEdge.Bottom, Math.Abs(area.Bottom - cursor.Y), onlyPreferred: false);
            }
        }

        if (nearest == null)
            return false;

        _dockEdge = nearest.Value.Edge;
        _dockWorkArea = nearest.Value.Work;

        var dpi = VisualTreeHelper.GetDpi(this);
        _dockCenter = _dockEdge is DockEdge.Left or DockEdge.Right
            ? cursor.Y / dpi.DpiScaleY
            : cursor.X / dpi.DpiScaleX;

        CollapseToTab();
        return true;
    }

    private void CollapseToTab()
    {
        _autoCollapseTimer.Stop();
        _state = PanelState.DockedCollapsed;
        _collapsed = false;
        UpdateContentVisibility();
        SetCollapsedChrome(true);

        Width = TabRadius;
        Height = TabRadius * 2;
        if (_dockEdge is DockEdge.Top or DockEdge.Bottom)
        {
            Width = TabRadius * 2;
            Height = TabRadius;
        }

        UpdateOrientation(Orientation.Horizontal);
        ClampDockCenter(TabRadius);
        PositionCollapsed();
        AppIcon.ToolTip = "Развернуть панель или перетащить";

        if (IsMouseOver)
            AnimateOpacity(1, HoverFadeSeconds);
        else
            StartIdleFade();
    }

    private void ExpandAttached()
    {
        _autoCollapseTimer.Stop();
        _state = PanelState.DockedExpanded;
        _collapsed = false;

        var horizontal = _dockEdge is DockEdge.Left or DockEdge.Right;
        UpdateOrientation(horizontal ? Orientation.Horizontal : Orientation.Vertical);
        UpdateContentVisibility();
        SetCollapsedChrome(false);

        Width = horizontal ? ExpandedWidth : ExpandedHeight;
        Height = horizontal ? ExpandedHeight : ExpandedWidth;

        ClampDockCenter(horizontal ? Height / 2 : Width / 2);
        PositionExpanded(horizontal);

        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        AppIcon.ToolTip = "Свернуть панель или перетащить";
    }

    private void DetachFromDock()
    {
        if (_state == PanelState.Floating)
            return;

        _state = PanelState.Floating;
        _dockEdge = DockEdge.None;
        _collapsed = false;
        _autoCollapseTimer.Stop();

        UpdateOrientation(Orientation.Horizontal);
        UpdateContentVisibility();
        SetCollapsedChrome(false);

        Width = ExpandedWidth;
        Height = ExpandedHeight;
        AppIcon.ToolTip = "Свернуть панель или перетащить";

        BeginAnimation(OpacityProperty, null);
        Opacity = 1;

        if (GetCursorPos(out var cursor))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = cursor.X / dpi.DpiScaleX - 20;
            Top = cursor.Y / dpi.DpiScaleY - ExpandedHeight / 2;
        }
    }

    private void SetCollapsedChrome(bool collapsed)
    {
        if (collapsed)
        {
            Root.Background = Brushes.Transparent;
            Root.BorderThickness = new Thickness(0);
            Root.Padding = new Thickness(0);
            Root.CornerRadius = new CornerRadius(0);
            DockShape.Visibility = Visibility.Visible;
            DockShape.Data = Geometry.Parse(GetDockShapeData());

            AppIcon.Width = 22;
            AppIcon.Height = 22;
            AppIcon.CornerRadius = new CornerRadius(11);
            AppIconGlyph.Margin = new Thickness(4);
            return;
        }

        Root.SetResourceReference(Border.BackgroundProperty, "GlassBrush");
        Root.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
        Root.BorderThickness = new Thickness(1);
        Root.Padding = new Thickness(6);
        Root.CornerRadius = new CornerRadius(16);
        DockShape.Visibility = Visibility.Collapsed;

        AppIcon.Width = 36;
        AppIcon.Height = 36;
        AppIcon.CornerRadius = new CornerRadius(10);
        AppIconGlyph.Margin = new Thickness(8);
    }

    private string GetDockShapeData() => _dockEdge switch
    {
        DockEdge.Left => "M 0,0 A 28,28 0 0 1 0,56 Z",
        DockEdge.Right => "M 28,0 A 28,28 0 0 0 28,56 Z",
        DockEdge.Top => "M 0,0 A 28,28 0 0 0 56,0 Z",
        DockEdge.Bottom => "M 0,28 A 28,28 0 0 1 56,28 Z",
        _ => "M 0,0 A 28,28 0 0 1 0,56 Z"
    };

    private void PositionCollapsed()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var workLeft = _dockWorkArea.Left / dpi.DpiScaleX;
        var workTop = _dockWorkArea.Top / dpi.DpiScaleY;
        var workRight = (_dockWorkArea.Left + _dockWorkArea.Width) / dpi.DpiScaleX;
        var workBottom = (_dockWorkArea.Top + _dockWorkArea.Height) / dpi.DpiScaleY;

        switch (_dockEdge)
        {
            case DockEdge.Left:
                Left = workLeft;
                Top = _dockCenter - TabRadius;
                break;
            case DockEdge.Right:
                Left = workRight - TabRadius;
                Top = _dockCenter - TabRadius;
                break;
            case DockEdge.Top:
                Left = _dockCenter - TabRadius;
                Top = workTop;
                break;
            case DockEdge.Bottom:
                Left = _dockCenter - TabRadius;
                Top = workBottom - TabRadius;
                break;
        }
    }

    private void PositionExpanded(bool horizontal)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var workLeft = _dockWorkArea.Left / dpi.DpiScaleX;
        var workTop = _dockWorkArea.Top / dpi.DpiScaleY;
        var workRight = (_dockWorkArea.Left + _dockWorkArea.Width) / dpi.DpiScaleX;
        var workBottom = (_dockWorkArea.Top + _dockWorkArea.Height) / dpi.DpiScaleY;

        switch (_dockEdge)
        {
            case DockEdge.Left:
                Left = workLeft;
                Top = _dockCenter - ExpandedHeight / 2;
                break;
            case DockEdge.Right:
                Left = workRight - ExpandedWidth;
                Top = _dockCenter - ExpandedHeight / 2;
                break;
            case DockEdge.Top:
                Left = _dockCenter - ExpandedHeight / 2;
                Top = workTop;
                break;
            case DockEdge.Bottom:
                Left = _dockCenter - ExpandedHeight / 2;
                Top = workBottom - ExpandedWidth;
                break;
        }
    }

    private void ClampDockCenter(double halfLength)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var workLeft = _dockWorkArea.Left / dpi.DpiScaleX;
        var workTop = _dockWorkArea.Top / dpi.DpiScaleY;
        var workRight = (_dockWorkArea.Left + _dockWorkArea.Width) / dpi.DpiScaleX;
        var workBottom = (_dockWorkArea.Top + _dockWorkArea.Height) / dpi.DpiScaleY;

        _dockCenter = _dockEdge is DockEdge.Left or DockEdge.Right
            ? Math.Clamp(_dockCenter, workTop + halfLength, workBottom - halfLength)
            : Math.Clamp(_dockCenter, workLeft + halfLength, workRight - halfLength);
    }

    private static System.Windows.Controls.Button? FindButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is System.Windows.Controls.Button button)
                return button;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void Region_Click(object sender, RoutedEventArgs e) =>
        RegionScreenshotRequested?.Invoke(this, EventArgs.Empty);

    private void Window_Click(object sender, RoutedEventArgs e) =>
        WindowScreenshotRequested?.Invoke(this, EventArgs.Empty);

    private void WindowPicker_Click(object sender, RoutedEventArgs e) =>
        WindowPickerRequested?.Invoke(this, EventArgs.Empty);

    private void Screen_Click(object sender, RoutedEventArgs e) =>
        ScreenScreenshotRequested?.Invoke(this, EventArgs.Empty);

    private void Editor_Click(object sender, RoutedEventArgs e) =>
        EditorRequested?.Invoke(this, EventArgs.Empty);

    private void RecordArea_Click(object sender, RoutedEventArgs e) =>
        RecordAreaRequested?.Invoke(this, EventArgs.Empty);

    private void RecordScreen_Click(object sender, RoutedEventArgs e) =>
        RecordScreenRequested?.Invoke(this, EventArgs.Empty);

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (_state == PanelState.DockedExpanded)
            CollapseToTab();
        else
            SetCollapsed(true);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);
}
