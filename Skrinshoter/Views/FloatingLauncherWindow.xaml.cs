using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SkrinshoterClone.Views;

/// <summary>Маленькая плавающая панель поверх окон для быстрого доступа к функциям.</summary>
public partial class FloatingLauncherWindow : Window
{
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const double ExpandedWidth = 334;
    private const double ExpandedHeight = 54;
    private const double CollapsedSize = 50;

    private bool _collapsed;
    private bool _placed;

    public FloatingLauncherWindow()
    {
        InitializeComponent();
        Width = ExpandedWidth;
        Height = ExpandedHeight;
        Loaded += (_, _) => PlaceAtDefaultPosition();
    }

    public event EventHandler? RegionScreenshotRequested;
    public event EventHandler? WindowScreenshotRequested;
    public event EventHandler? ScreenScreenshotRequested;
    public event EventHandler? EditorRequested;
    public event EventHandler? RecordAreaRequested;
    public event EventHandler? RecordScreenRequested;
    public event EventHandler? SettingsRequested;

    public bool IsCollapsed => _collapsed;

    public void Expand()
    {
        if (_collapsed)
            SetCollapsed(false);
    }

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

    private void SetCollapsed(bool collapsed)
    {
        _collapsed = collapsed;
        var visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        FunctionsSeparator.Visibility = visibility;
        FunctionsPanel.Visibility = visibility;
        ControlsSeparator.Visibility = visibility;
        WindowControls.Visibility = visibility;
        Width = collapsed ? CollapsedSize : ExpandedWidth;
        Height = collapsed ? CollapsedSize : ExpandedHeight;
        AppIcon.ToolTip = collapsed ? "Развернуть панель" : "Свернуть панель или перетащить";
    }

    private void AppIcon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        e.Handled = true;
        var startLeft = Left;
        var startTop = Top;

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена — обработаем нажатие как клик.
        }

        var moved = Math.Abs(Left - startLeft) > 3 || Math.Abs(Top - startTop) > 3;
        if (!moved)
            SetCollapsed(!_collapsed);
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (FindButton(e.OriginalSource as DependencyObject) != null)
            return;

        if (_collapsed)
        {
            SetCollapsed(false);
            e.Handled = true;
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена.
        }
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

    private void Minimize_Click(object sender, RoutedEventArgs e) => SetCollapsed(true);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
