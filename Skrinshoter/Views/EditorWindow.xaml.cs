using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using SkrinshoterClone.Models;
using SkrinshoterClone.Services;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;

namespace SkrinshoterClone.Views;

public enum EditorTool
{
    Select,
    Pen,
    Line,
    Arrow,
    Rectangle,
    Ellipse,
    Text,
    Marker,
    Blur,
    Number
}

/// <summary>
/// Редактор скриншота: карандаш, линия, стрелка, фигуры, текст, маркер,
/// размытие и нумерация. Результат отдаётся в буфер обмена или файл.
/// </summary>
public partial class EditorWindow : Window
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0xFF, 0x3B, 0x30),
        Colors.White,
        Color.FromRgb(0xFF, 0xCC, 0x00),
        Color.FromRgb(0x34, 0xC7, 0x59),
        Color.FromRgb(0x00, 0x7A, 0xFF),
        Color.FromRgb(0xAF, 0x52, 0xDE),
        Color.FromRgb(0xFF, 0x95, 0x00),
        Color.FromRgb(0x32, 0xAD, 0xE6),
        Color.FromRgb(0x1C, 0x1C, 0x1E)
    };

    private enum ElementKind
    {
        Pen,
        Marker,
        Line,
        Arrow,
        Rectangle,
        Ellipse,
        Text,
        Number,
        Blur,
        PastedImage
    }

    private sealed class ElementInfo
    {
        public ElementKind Kind { get; init; }
        public Color Color { get; set; }
        public double Thickness { get; set; }
        public double FontSize { get; set; }
        public double ArrowSize { get; set; } = 1.0;
        public Point Start { get; set; }
        public Point End { get; set; }
    }

    private sealed record ElementState(
        Color Color, double Thickness, double FontSize, double ArrowSize, Point Start, Point End);

    private Brush SwatchOutline => (Brush)FindResource("SwatchOutlineBrush");

    private BitmapSource _image;
    private readonly AppSettings _settings;
    private Drawing.Bitmap _sourceBitmap;
    private EditableFrameLayer? _frameLayer;
    private readonly Stack<IEditorAction> _undo = new();
    private readonly Stack<IEditorAction> _redo = new();
    private readonly List<ToggleButton> _toolButtons = new();
    private readonly List<Border> _swatches = new();
    private readonly Dictionary<UIElement, ElementInfo> _elementInfo = new();

    private EditorTool _tool = EditorTool.Pen;
    private Color _color = Palette[0];
    private double _thickness = 2;
    private double _fontSize = 32;
    private double _arrowSize = 1.0;
    private bool _syncingToolbar;
    private bool _isDrawing;
    private Point _dragStart;
    private Shape? _draftShape;
    private Polyline? _draftPolyline;
    private TextBox? _activeTextBox;
    private int _numberCounter = 1;

    private Rectangle _selectionBorder = null!;
    private Border? _customSwatch;
    private UIElement? _selectedElement;
    private bool _isMovingElement;
    private Point _moveStart;
    private TranslateTransform? _moveTransform;
    private double _moveStartX;
    private double _moveStartY;

    private readonly List<Border> _resizeHandles = new();
    private Border? _rotateHandle;
    private Line? _rotateLine;
    private Border? _deleteHandle;
    private Border? _startPointHandle;
    private Border? _endPointHandle;
    private bool _isEndpointDragging;
    private string? _endpointHandleTag;
    private UIElement? _endpointElement;
    private ElementState? _endpointOldState;
    private bool _thicknessDragActive;
    private UIElement? _thicknessDragElement;
    private ElementState? _thicknessDragOldState;
    private bool _arrowSizeDragActive;
    private UIElement? _arrowSizeDragElement;
    private ElementState? _arrowSizeDragOldState;
    private TransformGroup? _activeTransform;
    private ScaleTransform? _activeScale;
    private RotateTransform? _activeRotate;
    private TranslateTransform? _activeTranslate;
    private string? _resizeHandleTag;
    private bool _isResizing;
    private bool _isRotating;
    private Point _transformStartPoint;
    private Rect _transformStartBounds;
    private Rect _resizeLocalBounds;
    private Point _resizeLocalAnchor;
    private Point _resizeCanvasAnchor;
    private Point _rotateCenter;
    private double _rotateStartPointerAngle;
    private double _startScaleX = 1;
    private double _startScaleY = 1;
    private double _startRotation;
    private double _startTranslateX;
    private double _startTranslateY;

    public EditorWindow(BitmapSource image, AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        var restoredObjects = new List<EditableObjectData>();
        var decoded = EditableFrameCodec.Decode(image);
        if (decoded != null && decoded.Objects.Count > 0)
        {
            restoredObjects.AddRange(decoded.Objects);
            _image = decoded.BaseImage;
        }
        else
        {
            _image = image;
        }

        _sourceBitmap = ToDrawingBitmap(_image);

        BaseImage.Source = _image;
        CanvasHost.Width = _image.PixelWidth;
        CanvasHost.Height = _image.PixelHeight;
        DrawCanvas.Width = _image.PixelWidth;
        DrawCanvas.Height = _image.PixelHeight;
        SelectionLayer.Width = _image.PixelWidth;
        SelectionLayer.Height = _image.PixelHeight;
        TextLayer.Width = _image.PixelWidth;
        TextLayer.Height = _image.PixelHeight;

        _frameLayer = new EditableFrameLayer
        {
            Width = _image.PixelWidth,
            Height = _image.PixelHeight,
            IsHitTestVisible = false
        };
        CanvasHost.Children.Insert(1, _frameLayer);

        _selectionBorder = new Rectangle
        {
            Stroke = (Brush)FindResource("AccentBrush"),
            StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        SelectionLayer.Children.Add(_selectionBorder);
        BuildSelectionOverlay();
        SelectionLayer.MouseMove += SelectionLayer_MouseMove;
        SelectionLayer.MouseLeftButtonUp += SelectionLayer_MouseLeftButtonUp;

        if (FontSizeCombo.SelectedItem is ComboBoxItem { Content: not null } fontSizeItem &&
            double.TryParse(fontSizeItem.Content.ToString(), out var initialFontSize))
        {
            _fontSize = initialFontSize;
        }

        Loaded += (_, _) => PlaceWithinScreen();

        ThicknessSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(ThicknessSlider_DragStarted));
        ThicknessSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(ThicknessSlider_DragCompleted));
        ArrowSizeSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(ArrowSizeSlider_DragStarted));
        ArrowSizeSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(ArrowSizeSlider_DragCompleted));

        _toolButtons.AddRange(new[]
        {
            SelectToolButton, PenToolButton, LineToolButton, ArrowToolButton, RectToolButton, EllipseToolButton,
            TextToolButton, MarkerToolButton, BlurToolButton, NumberToolButton
        });

        BuildPalette();
        SetTool(EditorTool.Pen);
        UpdateUndoButtons();
        UpdateStatus();

        if (restoredObjects.Count > 0)
        {
            RestoreObjects(restoredObjects);
            RefreshEditableFrames();
        }

        Closing += (_, _) =>
        {
            try
            {
                BaseImage.Source = null;
                DrawCanvas.Children.Clear();
                SelectionLayer.Children.Clear();
                TextLayer.Children.Clear();
                _undo.Clear();
                _redo.Clear();
                _image = null!;
                _sourceBitmap.Dispose();
            }
            catch
            {
                // Освобождение ресурсов не должно мешать закрытию окна.
            }
        };
    }

    private void BuildSelectionOverlay()
    {
        var accent = (Brush)FindResource("AccentBrush");
        var danger = (Brush)FindResource("DangerBrush");

        _rotateLine = new Line
        {
            Stroke = accent,
            StrokeThickness = 1,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        SelectionLayer.Children.Add(_rotateLine);

        foreach (var tag in new[] { "nw", "n", "ne", "e", "se", "s", "sw", "w" })
        {
            var handle = new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.White,
                BorderBrush = accent,
                BorderThickness = new Thickness(1.5),
                Visibility = Visibility.Collapsed,
                Cursor = HandleCursor(tag),
                Tag = tag,
                ToolTip = "Изменить размер"
            };
            handle.MouseLeftButtonDown += SelectionHandle_MouseLeftButtonDown;
            SelectionLayer.Children.Add(handle);
            _resizeHandles.Add(handle);
        }

        _rotateHandle = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Brushes.White,
            BorderBrush = accent,
            BorderThickness = new Thickness(1.5),
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Hand,
            ToolTip = "Повернуть"
        };
        _rotateHandle.Child = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 5,4 A 5,5 0 1 1 4,10 M 5,4 V 1 M 5,4 H 8"),
            Stroke = accent,
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.Uniform,
            Width = 11,
            Height = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _rotateHandle.MouseLeftButtonDown += RotateHandle_MouseLeftButtonDown;
        SelectionLayer.Children.Add(_rotateHandle);

        _deleteHandle = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = danger,
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Hand,
            ToolTip = "Удалить (Delete)"
        };
        _deleteHandle.Child = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 4,4 L 12,12 M 12,4 L 4,12"),
            Stroke = Brushes.White,
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _deleteHandle.MouseLeftButtonDown += (_, e) =>
        {
            DeleteSelectedElement();
            e.Handled = true;
        };
        SelectionLayer.Children.Add(_deleteHandle);

        _startPointHandle = CreateEndpointHandle("start", "Потянуть начало", accent);
        _endPointHandle = CreateEndpointHandle("end", "Потянуть конец", accent);
    }

    private Border CreateEndpointHandle(string tag, string tooltip, Brush accent)
    {
        var handle = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = Brushes.White,
            BorderBrush = accent,
            BorderThickness = new Thickness(2),
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Cross,
            Tag = tag,
            ToolTip = tooltip
        };
        handle.MouseLeftButtonDown += EndpointHandle_MouseLeftButtonDown;
        SelectionLayer.Children.Add(handle);
        return handle;
    }

    private static Cursor HandleCursor(string tag) => tag switch
    {
        "nw" or "se" => Cursors.SizeNWSE,
        "ne" or "sw" => Cursors.SizeNESW,
        "n" or "s" => Cursors.SizeNS,
        _ => Cursors.SizeWE
    };

    private double SelectionHandleSize =>
        Math.Clamp(Math.Max(_image.PixelWidth, _image.PixelHeight) / 90.0, 10, 32);

    private void UpdateSelectionOverlay(Rect rect)
    {
        var size = SelectionHandleSize;

        void Place(Border? handle, double x, double y, double handleSize)
        {
            if (handle == null)
                return;

            Canvas.SetLeft(handle, Math.Clamp(x, handleSize / 2, Math.Max(handleSize / 2, DrawCanvas.Width - handleSize / 2)) - handleSize / 2);
            Canvas.SetTop(handle, Math.Clamp(y, handleSize / 2, Math.Max(handleSize / 2, DrawCanvas.Height - handleSize / 2)) - handleSize / 2);
            handle.Width = handleSize;
            handle.Height = handleSize;
            handle.CornerRadius = new CornerRadius(handleSize / 2);
            handle.Visibility = Visibility.Visible;
        }

        var left = rect.Left;
        var right = rect.Right;
        var top = rect.Top;
        var bottom = rect.Bottom;
        var centerX = rect.Left + rect.Width / 2;
        var centerY = rect.Top + rect.Height / 2;

        _selectionBorder.Visibility = Visibility.Collapsed;

        var info = GetSelectedInfo();
        var isLinear = info != null && info.Kind is ElementKind.Line or ElementKind.Arrow;

        if (isLinear)
        {
            foreach (var handle in _resizeHandles)
                handle.Visibility = Visibility.Collapsed;
            if (_rotateHandle != null)
                _rotateHandle.Visibility = Visibility.Collapsed;
            if (_rotateLine != null)
                _rotateLine.Visibility = Visibility.Collapsed;
            if (_deleteHandle != null)
                _deleteHandle.Visibility = Visibility.Collapsed;

            if (_selectedElement != null && info != null)
            {
                try
                {
                    var transform = _selectedElement.TransformToAncestor(DrawCanvas);
                    var start = transform.Transform(info.Start);
                    var end = transform.Transform(info.End);
                    var endpointSize = Math.Max(14, Math.Min(24, size + 2));
                    Place(_startPointHandle, start.X, start.Y, endpointSize);
                    Place(_endPointHandle, end.X, end.Y, endpointSize);
                }
                catch (InvalidOperationException)
                {
                    // Элемент мог быть удалён во время обновления.
                }
            }
        }
        else
        {
            if (_startPointHandle != null)
                _startPointHandle.Visibility = Visibility.Collapsed;
            if (_endPointHandle != null)
                _endPointHandle.Visibility = Visibility.Collapsed;

            Place(_resizeHandles[0], left, top, size);
            Place(_resizeHandles[1], centerX, top, size);
            Place(_resizeHandles[2], right, top, size);
            Place(_resizeHandles[3], right, centerY, size);
            Place(_resizeHandles[4], right, bottom, size);
            Place(_resizeHandles[5], centerX, bottom, size);
            Place(_resizeHandles[6], left, bottom, size);
            Place(_resizeHandles[7], left, centerY, size);

            var rotateSize = Math.Max(16, size * 1.45);
            var rotateY = top - size * 2;
            if (rotateY < rotateSize / 2)
                rotateY = top + rotateSize / 2;
            Place(_rotateHandle, centerX, rotateY, rotateSize);
            if (_rotateHandle != null)
            {
                _rotateHandle.Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 5,4 A 5,5 0 1 1 4,10 M 5,4 V 1 M 5,4 H 8"),
                    Stroke = (Brush)FindResource("AccentBrush"),
                    StrokeThickness = 1.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Stretch = Stretch.Uniform,
                    Width = Math.Max(9, rotateSize * 0.62),
                    Height = Math.Max(9, rotateSize * 0.62),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            if (_rotateLine != null)
            {
                _rotateLine.X1 = centerX;
                _rotateLine.Y1 = top;
                _rotateLine.X2 = centerX;
                _rotateLine.Y2 = rotateY - rotateSize / 2;
                _rotateLine.Stroke = (Brush)FindResource("AccentBrush");
                _rotateLine.Visibility = Visibility.Visible;
            }
        }

        if (!isLinear)
        {
            var deleteSize = Math.Max(20, size * 1.7);
            var deleteX = Math.Clamp(right - deleteSize / 2, deleteSize / 2,
                Math.Max(deleteSize / 2, DrawCanvas.Width - deleteSize / 2));
            var deleteY = top - size * 2;
            if (deleteY < deleteSize / 2)
                deleteY = top + deleteSize / 2;
            Place(_deleteHandle, deleteX, deleteY, deleteSize);
        }
    }

    private static Rect GetLocalContentBounds(UIElement element)
    {
        var bounds = VisualTreeHelper.GetDescendantBounds(element);
        if (bounds.IsEmpty)
            bounds = new Rect(0, 0, Math.Max(1, element.RenderSize.Width),
                Math.Max(1, element.RenderSize.Height));
        return bounds;
    }

    private TransformGroup EnsureElementTransform(UIElement element)
    {
        var local = GetLocalContentBounds(element);
        var center = new Point(local.Left + local.Width / 2, local.Top + local.Height / 2);
        element.RenderTransformOrigin = new Point(0, 0);

        if (element.RenderTransform is TransformGroup existing &&
            existing.Children.OfType<ScaleTransform>().Any() &&
            existing.Children.OfType<RotateTransform>().Any() &&
            existing.Children.OfType<TranslateTransform>().Any())
        {
            var scale = existing.Children.OfType<ScaleTransform>().First();
            var rotate = existing.Children.OfType<RotateTransform>().First();
            scale.CenterX = center.X;
            scale.CenterY = center.Y;
            rotate.CenterX = center.X;
            rotate.CenterY = center.Y;
            return existing;
        }

        var translate = element.RenderTransform as TranslateTransform ?? new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(1, 1, center.X, center.Y));
        group.Children.Add(new RotateTransform(0, center.X, center.Y));
        group.Children.Add(translate);
        element.RenderTransform = group;
        return group;
    }

    private static T? FindTransform<T>(TransformGroup group) where T : Transform =>
        group.Children.OfType<T>().FirstOrDefault();

    private Rect GetElementBounds(UIElement element)
    {
        var bounds = VisualTreeHelper.GetDescendantBounds(element);
        if (bounds.IsEmpty)
            bounds = new Rect(0, 0, element.RenderSize.Width, element.RenderSize.Height);
        return element.TransformToAncestor(DrawCanvas).TransformBounds(bounds);
    }

    private void BeginTransformGesture(Point point)
    {
        if (_selectedElement == null)
            return;

        _activeTransform = EnsureElementTransform(_selectedElement);
        _activeScale = FindTransform<ScaleTransform>(_activeTransform) ?? new ScaleTransform(1, 1);
        _activeRotate = FindTransform<RotateTransform>(_activeTransform) ?? new RotateTransform(0);
        _activeTranslate = FindTransform<TranslateTransform>(_activeTransform) ?? new TranslateTransform();
        _transformStartPoint = point;
        _transformStartBounds = GetElementBounds(_selectedElement);
        _startScaleX = _activeScale.ScaleX;
        _startScaleY = _activeScale.ScaleY;
        _startRotation = _activeRotate.Angle;
        _startTranslateX = _activeTranslate.X;
        _startTranslateY = _activeTranslate.Y;
    }

    private void SelectionHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_selectedElement == null || sender is not Border { Tag: string tag })
            return;

        _resizeHandleTag = tag;
        BeginTransformGesture(ClampPoint(e.GetPosition(DrawCanvas)));

        _resizeLocalBounds = GetLocalContentBounds(_selectedElement);
        var anchorX = tag.Contains('w')
            ? _resizeLocalBounds.Right
            : tag.Contains('e')
                ? _resizeLocalBounds.Left
                : _resizeLocalBounds.Left + _resizeLocalBounds.Width / 2;
        var anchorY = tag.Contains('n')
            ? _resizeLocalBounds.Bottom
            : tag.Contains('s')
                ? _resizeLocalBounds.Top
                : _resizeLocalBounds.Top + _resizeLocalBounds.Height / 2;
        _resizeLocalAnchor = new Point(anchorX, anchorY);
        _resizeCanvasAnchor = _selectedElement.TransformToAncestor(DrawCanvas)
            .Transform(_resizeLocalAnchor);

        _isResizing = true;
        _isMovingElement = false;
        SelectionLayer.CaptureMouse();
        e.Handled = true;
    }

    private void RotateHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_selectedElement == null)
            return;

        var point = ClampPoint(e.GetPosition(DrawCanvas));
        BeginTransformGesture(point);
        var local = GetLocalContentBounds(_selectedElement);
        _rotateCenter = _selectedElement.TransformToAncestor(DrawCanvas)
            .Transform(new Point(local.Left + local.Width / 2, local.Top + local.Height / 2));
        _rotateStartPointerAngle = Math.Atan2(point.Y - _rotateCenter.Y, point.X - _rotateCenter.X);
        _isRotating = true;
        _isMovingElement = false;
        SelectionLayer.CaptureMouse();
        e.Handled = true;
    }

    private void EndpointHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_selectedElement == null || sender is not Border { Tag: string tag })
            return;

        if (GetSelectedInfo() is not { Kind: ElementKind.Line or ElementKind.Arrow } info)
            return;

        _isEndpointDragging = true;
        _endpointHandleTag = tag;
        _endpointElement = _selectedElement;
        _endpointOldState = CaptureElementState(info);
        _isResizing = false;
        _isRotating = false;
        _isMovingElement = false;
        SelectionLayer.CaptureMouse();
        e.Handled = true;
    }

    private void SelectionLayer_MouseMove(object sender, MouseEventArgs e)
    {
        if (!SelectionLayer.IsMouseCaptured || _selectedElement == null)
            return;

        var point = ClampPoint(e.GetPosition(DrawCanvas));
        if (_isEndpointDragging)
            UpdateEndpointDrag(point);
        else if (_isResizing)
            ResizeSelectedElement(point);
        else if (_isRotating)
            RotateSelectedElement(point);
    }

    private void UpdateEndpointDrag(Point point)
    {
        if (_endpointElement == null || !_elementInfo.TryGetValue(_endpointElement, out var info))
            return;

        Point local;
        try
        {
            local = _endpointElement.TransformToAncestor(DrawCanvas).Inverse.Transform(point);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        local = new Point(
            Math.Clamp(local.X, 0, DrawCanvas.Width),
            Math.Clamp(local.Y, 0, DrawCanvas.Height));

        var other = _endpointHandleTag == "start" ? info.End : info.Start;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            local = ConstrainLinePoint(other, local);

        if (_endpointHandleTag == "start")
            info.Start = local;
        else
            info.End = local;

        ApplyInfo(_endpointElement, info);
        UpdateSelectionBorder();
    }

    private void ResizeSelectedElement(Point point)
    {
        if (_selectedElement == null || _activeScale == null || _activeTranslate == null ||
            _resizeHandleTag == null || _resizeLocalBounds.IsEmpty)
            return;

        var dx = point.X - _transformStartPoint.X;
        var dy = point.Y - _transformStartPoint.Y;
        var tag = _resizeHandleTag;

        // Движение мыши переводим в оси самого объекта, чтобы размер менялся
        // правильно и после поворота.
        var angle = _startRotation * Math.PI / 180.0;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var localDx = dx * cos + dy * sin;
        var localDy = -dx * sin + dy * cos;

        var localWidth = Math.Max(1, _resizeLocalBounds.Width);
        var localHeight = Math.Max(1, _resizeLocalBounds.Height);
        var startWidth = Math.Max(1, localWidth * _startScaleX);
        var startHeight = Math.Max(1, localHeight * _startScaleY);

        var scaleX = _startScaleX;
        var scaleY = _startScaleY;
        if (tag.Contains('e'))
            scaleX = _startScaleX * Math.Max(0.05, (startWidth + localDx) / startWidth);
        if (tag.Contains('w'))
            scaleX = _startScaleX * Math.Max(0.05, (startWidth - localDx) / startWidth);
        if (tag.Contains('s'))
            scaleY = _startScaleY * Math.Max(0.05, (startHeight + localDy) / startHeight);
        if (tag.Contains('n'))
            scaleY = _startScaleY * Math.Max(0.05, (startHeight - localDy) / startHeight);

        _activeScale.ScaleX = Math.Clamp(scaleX, 0.05, 20);
        _activeScale.ScaleY = Math.Clamp(scaleY, 0.05, 20);

        // Возвращаем точку, противоположную ручке, туда, где она была в начале
        // жеста. Так край под курсором двигается, а противоположный остаётся
        // на месте — объект больше не «улетает».
        _activeTranslate.X = _startTranslateX;
        _activeTranslate.Y = _startTranslateY;
        var movedAnchor = _selectedElement.TransformToAncestor(DrawCanvas)
            .Transform(_resizeLocalAnchor);
        _activeTranslate.X = _startTranslateX + (_resizeCanvasAnchor.X - movedAnchor.X);
        _activeTranslate.Y = _startTranslateY + (_resizeCanvasAnchor.Y - movedAnchor.Y);

        UpdateSelectionBorder();
    }

    private void RotateSelectedElement(Point point)
    {
        if (_activeRotate == null)
            return;

        var angle = Math.Atan2(point.Y - _rotateCenter.Y, point.X - _rotateCenter.X) * 180 / Math.PI;
        var next = _startRotation + angle - _rotateStartPointerAngle * 180 / Math.PI;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            next = Math.Round(next / 15) * 15;
        _activeRotate.Angle = next;
        UpdateSelectionBorder();
    }

    private void SelectionLayer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!SelectionLayer.IsMouseCaptured)
            return;

        if (_isEndpointDragging)
        {
            if (_endpointElement != null && _endpointOldState != null &&
                _elementInfo.TryGetValue(_endpointElement, out var info))
            {
                var newState = CaptureElementState(info);
                if (newState != _endpointOldState)
                    PushElementAction(_endpointElement, _endpointOldState, newState);
            }

            _isEndpointDragging = false;
            _endpointHandleTag = null;
            _endpointElement = null;
            _endpointOldState = null;
            SelectionLayer.ReleaseMouseCapture();
            UpdateSelectionBorder();
            e.Handled = true;
            return;
        }

        if ((_isResizing || _isRotating) && _activeTransform != null)
        {
            var end = CaptureTransformState(_activeTransform);
            var start = new TransformState(_startScaleX, _startScaleY, _startRotation,
                _startTranslateX, _startTranslateY);
            if (!start.Equals(end))
            {
                _undo.Push(new TransformElementAction(_activeTransform, start, end));
                _redo.Clear();
                UpdateUndoButtons();
            }
        }

        _isResizing = false;
        _isRotating = false;
        _resizeHandleTag = null;
        SelectionLayer.ReleaseMouseCapture();
        UpdateSelectionBorder();
        e.Handled = true;
    }

    private static TransformState CaptureTransformState(TransformGroup group)
    {
        var scale = FindTransform<ScaleTransform>(group);
        var rotate = FindTransform<RotateTransform>(group);
        var translate = FindTransform<TranslateTransform>(group);
        return new TransformState(scale?.ScaleX ?? 1, scale?.ScaleY ?? 1, rotate?.Angle ?? 0,
            translate?.X ?? 0, translate?.Y ?? 0);
    }

    private void DeleteSelectedElement()
    {
        if (_selectedElement == null)
            return;

        if (VisualTreeHelper.GetParent(_selectedElement) is not Canvas parent)
            return;

        var index = parent.Children.IndexOf(_selectedElement);
        if (index < 0)
            return;

        parent.Children.RemoveAt(index);
        _undo.Push(new RemoveElementAction(parent, _selectedElement, index));
        _redo.Clear();
        ClearSelection();
        UpdateUndoButtons();
        RefreshEditableFrames();
    }

    private void PlaceWithinScreen()
    {
        try
        {
            // Меряем панели без ограничения по ширине: тулбар должен остаться
            // в одну строку, а не переноситься поверх изображения.
            RootGrid.UpdateLayout();
            Toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            ActionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var toolbarSize = Toolbar.DesiredSize;
            var actionSize = ActionBar.DesiredSize;
            Toolbar.InvalidateMeasure();
            ActionBar.InvalidateMeasure();
            RootGrid.UpdateLayout();

            var screen = ScreenInfo.GetCursorWorkArea();
            var dpi = VisualTreeHelper.GetDpi(this);

            // Отступы и рамки вокруг изображения (в DIP, как в XAML).
            // DesiredSize панелей уже включает их Margin.
            const double imageFrameWidth = 8 + 6 + 3;
            const double imageFrameHeight = 4 + 4 + 3;
            const double topBar = 28;

            var chromeWidthDip = imageFrameWidth + actionSize.Width;
            var chromeHeightDip = topBar + imageFrameHeight + toolbarSize.Height;
            var chromeWidth = chromeWidthDip * dpi.DpiScaleX;
            var chromeHeight = chromeHeightDip * dpi.DpiScaleY;

            var maxImageWidth = Math.Max(1, screen.Width - chromeWidth);
            var maxImageHeight = Math.Max(1, screen.Height - chromeHeight);
            var scale = Math.Min(1.0, Math.Min(maxImageWidth / _image.PixelWidth,
                maxImageHeight / _image.PixelHeight));

            var widthPx = _image.PixelWidth * scale + chromeWidth;
            var heightPx = _image.PixelHeight * scale + chromeHeight;

            // Тулбар размещается в колонке изображения: окно не должно быть уже него.
            var minWidthPx = (toolbarSize.Width + actionSize.Width) * dpi.DpiScaleX;
            widthPx = Math.Max(widthPx, minWidthPx);
            widthPx = Math.Min(widthPx, screen.Width);
            heightPx = Math.Min(heightPx, screen.Height);

            var left = screen.Left + (screen.Width - widthPx) / 2;
            var top = screen.Top + (screen.Height - heightPx) / 2;
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, new IntPtr(-1), (int)Math.Round(left), (int)Math.Round(top),
                (int)Math.Round(widthPx), (int)Math.Round(heightPx), 0x0010 | 0x0040);
            Activate();
        }
        catch
        {
            // Если позиционирование не удалось, окно останется там, куда его поставил WPF.
        }
        finally
        {
            Opacity = 1;
        }
    }

    private void BuildPalette()
    {
        foreach (var color in Palette)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var swatch = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = brush,
                Margin = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                BorderBrush = SwatchOutline,
                BorderThickness = new Thickness(2),
                ToolTip = "Цвет"
            };
            swatch.MouseLeftButtonDown += (_, _) => SetColor(color);
            _swatches.Add(swatch);
            ColorPanel.Children.Add(swatch);
        }

        _customSwatch = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("Panel2Brush"),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand,
            BorderBrush = SwatchOutline,
            BorderThickness = new Thickness(2),
            ToolTip = "Свой цвет",
            Child = new TextBlock
            {
                Text = "+",
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            }
        };
        _customSwatch.MouseLeftButtonDown += (_, _) => PickCustomColor();
        ColorPanel.Children.Add(_customSwatch);

        UpdateSwatchSelection();
    }

    private void ColorButton_Click(object sender, RoutedEventArgs e)
    {
        ColorPopup.IsOpen = !ColorPopup.IsOpen;
    }

    private void OptionsButton_Click(object sender, RoutedEventArgs e)
    {
        OptionsPopup.IsOpen = !OptionsPopup.IsOpen;
    }

    private void PickCustomColor()
    {
        var chosen = ColorPicker.Show(new WindowInteropHelper(this).Handle, _color);
        if (chosen is null || _customSwatch == null)
            return;

        _customSwatch.Background = new SolidColorBrush(chosen.Value);
        ApplyColor(chosen.Value);
    }

    private void SetColor(Color color) => ApplyColor(color);

    private void ApplyColor(Color color)
    {
        _color = color;
        UpdateSwatchSelection();
        UpdateStatus();

        if (GetSelectedInfo() is { } info && SupportsColor(info.Kind))
            ApplyToSelected(i => i.Color = color);
    }

    private void UpdateSwatchSelection()
    {
        var paletteMatch = false;
        for (var i = 0; i < _swatches.Count; i++)
        {
            var selected = Palette[i] == _color;
            if (selected)
                paletteMatch = true;
            _swatches[i].BorderBrush = selected ? (Brush)FindResource("TextBrush") : SwatchOutline;
        }

        if (_customSwatch != null)
            _customSwatch.BorderBrush = paletteMatch ? SwatchOutline : (Brush)FindResource("TextBrush");

        UpdateColorIndicator();
    }

    /// <summary>
    /// Кнопка «Цвет» показывает текущий выбранный цвет, чтобы он был виден без
    /// открытия палитры.
    /// </summary>
    private void UpdateColorIndicator()
    {
        var fill = new SolidColorBrush(_color);
        fill.Freeze();
        ColorIndicator.Fill = fill;

        var stroke = new SolidColorBrush(GetContrastColor(_color));
        stroke.Freeze();
        ColorIndicator.Stroke = stroke;
    }

    private static Color GetContrastColor(Color color)
    {
        var luminance = (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
        return luminance > 0.6 ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White;
    }

    private ElementInfo? GetSelectedInfo() =>
        _selectedElement != null && _elementInfo.TryGetValue(_selectedElement, out var info) ? info : null;

    private ElementInfo NewElementInfo(ElementKind kind) => new()
    {
        Kind = kind,
        Color = _color,
        Thickness = _thickness,
        FontSize = _fontSize,
        ArrowSize = _arrowSize
    };

    private static ElementState CaptureElementState(ElementInfo info) =>
        new(info.Color, info.Thickness, info.FontSize, info.ArrowSize, info.Start, info.End);

    private static bool SupportsColor(ElementKind kind) =>
        kind is not (ElementKind.Blur or ElementKind.PastedImage);

    private static bool SupportsThickness(ElementKind kind) =>
        kind is ElementKind.Pen or ElementKind.Marker or ElementKind.Line or ElementKind.Arrow
            or ElementKind.Rectangle or ElementKind.Ellipse;

    private static bool SupportsFontSize(ElementKind kind) => kind == ElementKind.Text;

    private static bool SupportsArrowSize(ElementKind kind) => kind == ElementKind.Arrow;

    private bool ApplyToSelected(Action<ElementInfo> mutate, bool pushUndo = true)
    {
        if (_selectedElement == null || !_elementInfo.TryGetValue(_selectedElement, out var info))
            return false;

        var oldState = CaptureElementState(info);
        mutate(info);
        var newState = CaptureElementState(info);
        if (newState == oldState)
            return false;

        ApplyInfo(_selectedElement, info);
        if (pushUndo)
            PushElementAction(_selectedElement, oldState, newState);
        UpdateSelectionBorder();
        return true;
    }

    private void PushElementAction(UIElement element, ElementState oldState, ElementState newState)
    {
        if (oldState == newState)
            return;

        _undo.Push(new ElementPropertyAction(this, element, oldState, newState));
        _redo.Clear();
        UpdateUndoButtons();
    }

    private void ApplyElementState(UIElement element, ElementState state)
    {
        if (!_elementInfo.TryGetValue(element, out var info))
            return;

        info.Color = state.Color;
        info.Thickness = state.Thickness;
        info.FontSize = state.FontSize;
        info.ArrowSize = state.ArrowSize;
        info.Start = state.Start;
        info.End = state.End;
        ApplyInfo(element, info);

        if (ReferenceEquals(_selectedElement, element))
        {
            SyncToolbarFromElement(element);
            UpdateSelectionBorder();
        }

        RefreshEditableFrames();
    }

    private void ApplyInfo(UIElement element, ElementInfo info)
    {
        var brush = new SolidColorBrush(info.Color);
        brush.Freeze();

        switch (info.Kind)
        {
            case ElementKind.Pen when element is Polyline pen:
                pen.Stroke = brush;
                pen.StrokeThickness = info.Thickness;
                break;
            case ElementKind.Marker when element is Polyline marker:
                marker.Stroke = brush;
                marker.StrokeThickness = Math.Max(8, info.Thickness * 5);
                break;
            case ElementKind.Line when element is Line line:
                line.Stroke = brush;
                line.StrokeThickness = info.Thickness;
                line.X1 = info.Start.X;
                line.Y1 = info.Start.Y;
                line.X2 = info.End.X;
                line.Y2 = info.End.Y;
                break;
            case ElementKind.Arrow when element is Canvas arrow:
                UpdateArrowVisual(arrow, info);
                break;
            case ElementKind.Rectangle or ElementKind.Ellipse when element is Shape shape:
                shape.Stroke = brush;
                shape.StrokeThickness = info.Thickness;
                break;
            case ElementKind.Text when element is TextBlock text:
                text.Foreground = brush;
                text.FontSize = info.FontSize;
                break;
            case ElementKind.Number when element is Grid number && number.Children.Count > 0 &&
                                          number.Children[0] is Ellipse circle:
                circle.Fill = brush;
                break;
        }
    }

    private static double ArrowHeadSize(ElementInfo info) =>
        Math.Max(11, info.Thickness * 4.5) * Math.Max(0.5, info.ArrowSize);

    private static void UpdateArrowVisual(Canvas group, ElementInfo info)
    {
        var start = info.Start;
        var end = info.End;
        var vector = end - start;
        var length = vector.Length;
        if (length < 0.01)
            return;

        var direction = vector / length;
        var perpendicular = new Vector(-direction.Y, direction.X);
        var head = Math.Min(ArrowHeadSize(info), Math.Max(2, length * 0.9));
        var lineEnd = end - direction * (head * 0.55);
        var brush = new SolidColorBrush(info.Color);
        brush.Freeze();

        Line line;
        Polygon polygon;
        if (group.Children.Count >= 2 && group.Children[0] is Line existingLine &&
            group.Children[1] is Polygon existingPolygon)
        {
            line = existingLine;
            polygon = existingPolygon;
        }
        else
        {
            group.Children.Clear();
            line = new Line
            {
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            polygon = new Polygon();
            group.Children.Add(line);
            group.Children.Add(polygon);
        }

        line.X1 = start.X;
        line.Y1 = start.Y;
        line.X2 = lineEnd.X;
        line.Y2 = lineEnd.Y;
        line.Stroke = brush;
        line.StrokeThickness = info.Thickness;

        polygon.Fill = brush;
        polygon.Points = new PointCollection
        {
            end,
            end - direction * head + perpendicular * (head * 0.45),
            end - direction * head - perpendicular * (head * 0.45)
        };
    }

    private static Canvas CreateArrow(ElementInfo info)
    {
        var canvas = new Canvas();
        UpdateArrowVisual(canvas, info);
        return canvas;
    }

    private void SyncToolbarFromElement(UIElement element)
    {
        if (!_elementInfo.TryGetValue(element, out var info))
            return;
        if (info.Kind is ElementKind.Blur or ElementKind.PastedImage)
            return;

        _syncingToolbar = true;
        try
        {
            _color = info.Color;
            _thickness = info.Thickness;
            _fontSize = info.FontSize;
            _arrowSize = info.ArrowSize;
            UpdateSwatchSelection();

            if (ThicknessSlider != null && Math.Abs(ThicknessSlider.Value - _thickness) > 0.001)
                ThicknessSlider.Value = _thickness;
            if (ThicknessText != null)
                ThicknessText.Text = ((int)Math.Round(_thickness)).ToString();

            if (ArrowSizeSlider != null && Math.Abs(ArrowSizeSlider.Value - _arrowSize) > 0.001)
                ArrowSizeSlider.Value = _arrowSize;
            if (ArrowSizeText != null)
            {
                ArrowSizeText.Text = _arrowSize.ToString("0.0",
                    System.Globalization.CultureInfo.InvariantCulture) + "×";
            }

            if (FontSizeCombo != null)
            {
                foreach (var item in FontSizeCombo.Items.OfType<ComboBoxItem>())
                {
                    if (item.Content != null &&
                        double.TryParse(item.Content.ToString(), out var size) &&
                        Math.Abs(size - _fontSize) < 0.01)
                    {
                        if (!ReferenceEquals(FontSizeCombo.SelectedItem, item))
                            FontSizeCombo.SelectedItem = item;
                        break;
                    }
                }
            }
        }
        finally
        {
            _syncingToolbar = false;
        }

        UpdateStatus();
    }

    private void RestoreObjects(IReadOnlyList<EditableObjectData> objects)
    {
        foreach (var data in objects)
        {
            var brush = new SolidColorBrush(data.Color);
            brush.Freeze();

            UIElement? element = null;
            ElementInfo? info = null;

            switch (data.Kind)
            {
                case EditableObjectKind.Line:
                    element = new Line
                    {
                        X1 = data.Start.X,
                        Y1 = data.Start.Y,
                        X2 = data.End.X,
                        Y2 = data.End.Y,
                        Stroke = brush,
                        StrokeThickness = data.Thickness,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    info = new ElementInfo
                    {
                        Kind = ElementKind.Line,
                        Color = data.Color,
                        Thickness = data.Thickness,
                        FontSize = data.FontSize,
                        ArrowSize = data.ArrowSize,
                        Start = data.Start,
                        End = data.End
                    };
                    break;

                case EditableObjectKind.Arrow:
                    info = new ElementInfo
                    {
                        Kind = ElementKind.Arrow,
                        Color = data.Color,
                        Thickness = data.Thickness,
                        FontSize = data.FontSize,
                        ArrowSize = data.ArrowSize,
                        Start = data.Start,
                        End = data.End
                    };
                    element = CreateArrow(info);
                    break;

                case EditableObjectKind.Rectangle:
                case EditableObjectKind.Ellipse:
                {
                    var inset = Math.Max(0, data.Thickness / 2.0);
                    Shape shape = data.Kind == EditableObjectKind.Rectangle
                        ? new Rectangle()
                        : new Ellipse();
                    shape.Stroke = brush;
                    shape.StrokeThickness = data.Thickness;
                    shape.Fill = Brushes.Transparent;
                    shape.Width = Math.Max(1, data.Bounds.Width - inset * 2);
                    shape.Height = Math.Max(1, data.Bounds.Height - inset * 2);
                    Canvas.SetLeft(shape, data.Bounds.X + inset);
                    Canvas.SetTop(shape, data.Bounds.Y + inset);
                    info = new ElementInfo
                    {
                        Kind = data.Kind == EditableObjectKind.Rectangle
                            ? ElementKind.Rectangle
                            : ElementKind.Ellipse,
                        Color = data.Color,
                        Thickness = data.Thickness,
                        FontSize = data.FontSize,
                        ArrowSize = data.ArrowSize
                    };
                    element = shape;
                    break;
                }

                case EditableObjectKind.Text:
                {
                    var text = new TextBlock
                    {
                        Text = data.Text,
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = data.FontSize,
                        Foreground = brush,
                        TextWrapping = TextWrapping.Wrap,
                        Width = Math.Max(1, data.Bounds.Width)
                    };
                    Canvas.SetLeft(text, data.Bounds.X);
                    Canvas.SetTop(text, data.Bounds.Y);
                    info = new ElementInfo
                    {
                        Kind = ElementKind.Text,
                        Color = data.Color,
                        Thickness = data.Thickness,
                        FontSize = data.FontSize,
                        ArrowSize = data.ArrowSize
                    };
                    element = text;
                    break;
                }

                case EditableObjectKind.Number:
                {
                    var width = Math.Max(1, data.Bounds.Width);
                    var height = Math.Max(1, data.Bounds.Height);
                    var diameter = Math.Min(width, height);
                    var grid = new Grid { Width = width, Height = height };
                    grid.Children.Add(new Ellipse
                    {
                        Fill = brush,
                        Stroke = Brushes.White,
                        StrokeThickness = Math.Max(1.5, diameter * 0.05)
                    });
                    grid.Children.Add(new TextBlock
                    {
                        Text = data.Text,
                        Foreground = Brushes.White,
                        FontSize = Math.Max(8, diameter * 0.46),
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    Canvas.SetLeft(grid, data.Bounds.X);
                    Canvas.SetTop(grid, data.Bounds.Y);
                    info = new ElementInfo
                    {
                        Kind = ElementKind.Number,
                        Color = data.Color,
                        Thickness = data.Thickness,
                        FontSize = data.FontSize,
                        ArrowSize = data.ArrowSize
                    };
                    element = grid;
                    break;
                }
            }

            if (element != null && info != null)
            {
                DrawCanvas.Children.Add(element);
                _elementInfo[element] = info;
            }
        }

        _undo.Clear();
        _redo.Clear();
        UpdateUndoButtons();
        DrawCanvas.UpdateLayout();
    }

    private EditableObjectData? CreateEditableObjectData(UIElement element, ElementInfo info)
    {
        EditableObjectKind kind;
        switch (info.Kind)
        {
            case ElementKind.Line:
                kind = EditableObjectKind.Line;
                break;
            case ElementKind.Arrow:
                kind = EditableObjectKind.Arrow;
                break;
            case ElementKind.Rectangle:
                kind = EditableObjectKind.Rectangle;
                break;
            case ElementKind.Ellipse:
                kind = EditableObjectKind.Ellipse;
                break;
            case ElementKind.Text:
                kind = EditableObjectKind.Text;
                break;
            case ElementKind.Number:
                kind = EditableObjectKind.Number;
                break;
            default:
                return null;
        }

        var bounds = GetElementBounds(element);
        if (bounds.IsEmpty || bounds.Width < 0.5 || bounds.Height < 0.5)
            return null;

        var data = new EditableObjectData
        {
            Kind = kind,
            Color = info.Color,
            Thickness = info.Thickness,
            ArrowSize = info.ArrowSize,
            FontSize = info.FontSize,
            Bounds = bounds
        };

        if (info.Kind is ElementKind.Line or ElementKind.Arrow)
        {
            var transform = element.TransformToAncestor(DrawCanvas);
            data.Start = transform.Transform(info.Start);
            data.End = transform.Transform(info.End);
        }
        else if (info.Kind == ElementKind.Text && element is TextBlock textBlock)
        {
            data.Text = textBlock.Text;
        }
        else if (info.Kind == ElementKind.Number && element is Grid grid)
        {
            data.Text = grid.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? string.Empty;
        }

        return data;
    }

    private IReadOnlyList<EditableFrameVisual> BuildCurrentFrames()
    {
        if (!_settings.EmbedEditableFrames)
            return Array.Empty<EditableFrameVisual>();

        var list = new List<EditableObjectData>();
        foreach (var child in DrawCanvas.Children)
        {
            if (child is UIElement element && _elementInfo.TryGetValue(element, out var info))
            {
                var data = CreateEditableObjectData(element, info);
                if (data != null)
                    list.Add(data);
            }
        }

        return EditableFrameCodec.BuildFrames(list);
    }

    private void RefreshEditableFrames()
    {
        if (_frameLayer == null)
            return;

        DrawCanvas.UpdateLayout();
        _frameLayer.SetFrames(BuildCurrentFrames());
    }

    private void ToolButton_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ToggleButton { Tag: string tag } &&
            Enum.TryParse<EditorTool>(tag, out var tool))
        {
            SetTool(tool);
        }
    }

    private void SetTool(EditorTool tool)
    {
        if (_activeTextBox != null)
            CommitText();

        if (tool != EditorTool.Select)
            ClearSelection();

        _tool = tool;
        foreach (var button in _toolButtons)
            button.IsChecked = string.Equals(button.Tag as string, tool.ToString(), StringComparison.Ordinal);

        DrawCanvas.Cursor = tool == EditorTool.Text
            ? Cursors.IBeam
            : tool == EditorTool.Select ? Cursors.Arrow : Cursors.Cross;
        DrawCanvas.IsHitTestVisible = tool != EditorTool.Text;
        TextLayer.IsHitTestVisible = tool == EditorTool.Text;
        TextLayer.Background = tool == EditorTool.Text
            ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            : null;
        if (tool == EditorTool.Text)
            TextLayer.Cursor = Cursors.IBeam;

        UpdateStatus();
    }

    private void ThicknessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _thickness = Math.Max(1, e.NewValue);
        if (ThicknessText != null)
            ThicknessText.Text = ((int)Math.Round(_thickness)).ToString();
        if (_syncingToolbar)
            return;

        if (GetSelectedInfo() is { } info && SupportsThickness(info.Kind))
        {
            if (_thicknessDragActive && ReferenceEquals(_thicknessDragElement, _selectedElement))
                ApplyToSelected(i => i.Thickness = _thickness, pushUndo: false);
            else
                ApplyToSelected(i => i.Thickness = _thickness);
        }
        UpdateStatus();
    }

    private void ArrowSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _arrowSize = Math.Max(0.5, e.NewValue);
        if (ArrowSizeText != null)
        {
            ArrowSizeText.Text = _arrowSize.ToString("0.0",
                System.Globalization.CultureInfo.InvariantCulture) + "×";
        }
        if (_syncingToolbar)
            return;

        if (GetSelectedInfo() is { } info && SupportsArrowSize(info.Kind))
        {
            if (_arrowSizeDragActive && ReferenceEquals(_arrowSizeDragElement, _selectedElement))
                ApplyToSelected(i => i.ArrowSize = _arrowSize, pushUndo: false);
            else
                ApplyToSelected(i => i.ArrowSize = _arrowSize);
        }
        UpdateStatus();
    }

    private void ThicknessSlider_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (GetSelectedInfo() is { } info && SupportsThickness(info.Kind))
        {
            _thicknessDragActive = true;
            _thicknessDragElement = _selectedElement;
            _thicknessDragOldState = CaptureElementState(info);
        }
    }

    private void ThicknessSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_thicknessDragActive && _thicknessDragElement != null &&
            _thicknessDragOldState != null &&
            _elementInfo.TryGetValue(_thicknessDragElement, out var info))
        {
            PushElementAction(_thicknessDragElement, _thicknessDragOldState, CaptureElementState(info));
        }

        _thicknessDragActive = false;
        _thicknessDragElement = null;
        _thicknessDragOldState = null;
    }

    private void ArrowSizeSlider_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (GetSelectedInfo() is { } info && SupportsArrowSize(info.Kind))
        {
            _arrowSizeDragActive = true;
            _arrowSizeDragElement = _selectedElement;
            _arrowSizeDragOldState = CaptureElementState(info);
        }
    }

    private void ArrowSizeSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_arrowSizeDragActive && _arrowSizeDragElement != null &&
            _arrowSizeDragOldState != null &&
            _elementInfo.TryGetValue(_arrowSizeDragElement, out var info))
        {
            PushElementAction(_arrowSizeDragElement, _arrowSizeDragOldState, CaptureElementState(info));
        }

        _arrowSizeDragActive = false;
        _arrowSizeDragElement = null;
        _arrowSizeDragOldState = null;
    }

    private void FontSizeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FontSizeCombo?.SelectedItem is ComboBoxItem { Content: not null } item &&
            double.TryParse(item.Content.ToString(), out var size))
        {
            _fontSize = size;
            if (_syncingToolbar)
                return;

            if (GetSelectedInfo() is { } info && SupportsFontSize(info.Kind))
                ApplyToSelected(i => i.FontSize = size);
        }
    }

    private void UpdateStatus()
    {
        if (StatusText == null || _image == null)
            return;

        var toolName = _tool switch
        {
            EditorTool.Select => "Выделение",
            EditorTool.Pen => "Карандаш",
            EditorTool.Line => "Линия",
            EditorTool.Arrow => "Стрелка",
            EditorTool.Rectangle => "Прямоугольник",
            EditorTool.Ellipse => "Эллипс",
            EditorTool.Text => "Текст",
            EditorTool.Marker => "Маркер",
            EditorTool.Blur => "Размытие",
            EditorTool.Number => "Нумерация",
            _ => "Инструмент"
        };
        StatusText.Text = string.Empty;
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
    }

    private void DrawCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_tool == EditorTool.Select)
        {
            HandleSelectMouseDown(e);
            return;
        }

        if (_activeTextBox != null)
            CommitText();

        var point = ClampPoint(e.GetPosition(DrawCanvas));
        if (HitTestTopLevel(point) != null)
        {
            // Инструмент рисования остаётся выбранным, но клик по готовому
            // объекту выделяет его, чтобы можно было изменить размер,
            // повернуть или удалить.
            HandleSelectMouseDown(e);
            return;
        }

        ClearSelection();
        _dragStart = point;
        _isDrawing = true;
        DrawCanvas.CaptureMouse();
        var brush = new SolidColorBrush(_color);
        brush.Freeze();

        switch (_tool)
        {
            case EditorTool.Pen:
                _draftPolyline = new Polyline
                {
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                _draftPolyline.Points.Add(point);
                DrawCanvas.Children.Add(_draftPolyline);
                break;

            case EditorTool.Marker:
                _draftPolyline = new Polyline
                {
                    Stroke = brush,
                    Opacity = 0.35,
                    StrokeThickness = Math.Max(8, _thickness * 5),
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                _draftPolyline.Points.Add(point);
                DrawCanvas.Children.Add(_draftPolyline);
                break;

            case EditorTool.Line:
            case EditorTool.Arrow:
                _draftShape = new Line
                {
                    X1 = point.X,
                    Y1 = point.Y,
                    X2 = point.X,
                    Y2 = point.Y,
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                DrawCanvas.Children.Add(_draftShape);
                break;

            case EditorTool.Rectangle:
                _draftShape = new Rectangle
                {
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    Fill = Brushes.Transparent
                };
                Canvas.SetLeft(_draftShape, point.X);
                Canvas.SetTop(_draftShape, point.Y);
                DrawCanvas.Children.Add(_draftShape);
                break;

            case EditorTool.Ellipse:
                _draftShape = new Ellipse
                {
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    Fill = Brushes.Transparent
                };
                Canvas.SetLeft(_draftShape, point.X);
                Canvas.SetTop(_draftShape, point.Y);
                DrawCanvas.Children.Add(_draftShape);
                break;

            case EditorTool.Blur:
                _draftShape = new Rectangle
                {
                    Stroke = brush,
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(40, _color.R, _color.G, _color.B))
                };
                Canvas.SetLeft(_draftShape, point.X);
                Canvas.SetTop(_draftShape, point.Y);
                DrawCanvas.Children.Add(_draftShape);
                break;

            case EditorTool.Number:
                _isDrawing = false;
                DrawCanvas.ReleaseMouseCapture();
                AddNumber(point);
                break;

            case EditorTool.Text:
                _isDrawing = false;
                DrawCanvas.ReleaseMouseCapture();
                break;
        }
    }

    private void DrawCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isMovingElement)
        {
            HandleSelectMouseMove(e);
            return;
        }

        if (!_isDrawing)
            return;

        var point = ClampPoint(e.GetPosition(DrawCanvas));
        if (_draftPolyline != null)
        {
            _draftPolyline.Points.Add(point);
            return;
        }

        if (_draftShape == null)
            return;

        switch (_tool)
        {
            case EditorTool.Line:
            case EditorTool.Arrow:
                if (_draftShape is Line line)
                {
                    var end = ConstrainLinePoint(_dragStart, point);
                    line.X2 = end.X;
                    line.Y2 = end.Y;
                }
                break;

            case EditorTool.Rectangle:
            case EditorTool.Blur:
                UpdateBox(_draftShape, point);
                break;

            case EditorTool.Ellipse:
                UpdateBox(_draftShape, point);
                break;
        }
    }

    private void DrawCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isMovingElement)
        {
            HandleSelectMouseUp(e);
            return;
        }

        if (!_isDrawing)
            return;

        _isDrawing = false;
        DrawCanvas.ReleaseMouseCapture();
        var point = ClampPoint(e.GetPosition(DrawCanvas));

        if (_draftPolyline != null)
        {
            if (_draftPolyline.Points.Count < 2)
                DrawCanvas.Children.Remove(_draftPolyline);
            else
                Commit(_draftPolyline, NewElementInfo(
                    _tool == EditorTool.Marker ? ElementKind.Marker : ElementKind.Pen));
            _draftPolyline = null;
            return;
        }

        if (_draftShape == null)
            return;

        var shape = _draftShape;
        _draftShape = null;

        if (_tool is EditorTool.Line or EditorTool.Arrow)
        {
            var end = ConstrainLinePoint(_dragStart, point);
            if (_tool == EditorTool.Arrow)
            {
                DrawCanvas.Children.Remove(shape);
                if (Distance(_dragStart, end) < 5)
                    return;

                var arrowInfo = NewElementInfo(ElementKind.Arrow);
                arrowInfo.Start = _dragStart;
                arrowInfo.End = end;
                var arrow = CreateArrow(arrowInfo);
                DrawCanvas.Children.Add(arrow);
                Commit(arrow, arrowInfo);
                return;
            }

            if (shape is Line line)
            {
                line.X2 = end.X;
                line.Y2 = end.Y;
            }

            if (Distance(_dragStart, end) < 2)
            {
                DrawCanvas.Children.Remove(shape);
                return;
            }

            var lineInfo = NewElementInfo(ElementKind.Line);
            lineInfo.Start = _dragStart;
            lineInfo.End = end;
            Commit(shape, lineInfo);
            return;
        }

        if (_tool == EditorTool.Blur)
        {
            DrawCanvas.Children.Remove(shape);
            var blur = CreateBlur(_dragStart, point);
            if (blur != null)
                Commit(blur, NewElementInfo(ElementKind.Blur));
            return;
        }

        var width = Math.Abs(point.X - _dragStart.X);
        var height = Math.Abs(point.Y - _dragStart.Y);
        if (width < 3 || height < 3)
        {
            DrawCanvas.Children.Remove(shape);
            return;
        }

        Commit(shape, NewElementInfo(
            _tool == EditorTool.Rectangle ? ElementKind.Rectangle : ElementKind.Ellipse));
    }

    private void HandleSelectMouseDown(MouseButtonEventArgs e)
    {
        var point = ClampPoint(e.GetPosition(DrawCanvas));
        var element = HitTestTopLevel(point);
        if (element == null)
        {
            ClearSelection();
            return;
        }

        SelectElement(element);
        _isMovingElement = true;
        _moveStart = point;
        var group = EnsureElementTransform(element);
        _moveTransform = FindTransform<TranslateTransform>(group);
        if (_moveTransform == null)
        {
            _moveTransform = new TranslateTransform();
            group.Children.Add(_moveTransform);
        }

        _moveStartX = _moveTransform.X;
        _moveStartY = _moveTransform.Y;
        DrawCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void HandleSelectMouseMove(MouseEventArgs e)
    {
        if (!_isMovingElement || _moveTransform == null)
            return;

        var point = ClampPoint(e.GetPosition(DrawCanvas));
        _moveTransform.X = _moveStartX + (point.X - _moveStart.X);
        _moveTransform.Y = _moveStartY + (point.Y - _moveStart.Y);
        UpdateSelectionBorder();
    }

    private void HandleSelectMouseUp(MouseButtonEventArgs e)
    {
        if (_isMovingElement && _moveTransform != null)
        {
            var newX = _moveTransform.X;
            var newY = _moveTransform.Y;
            if (Math.Abs(newX - _moveStartX) > 0.5 || Math.Abs(newY - _moveStartY) > 0.5)
            {
                _undo.Push(new MoveElementAction(_moveTransform, _moveStartX, _moveStartY, newX, newY));
                _redo.Clear();
                UpdateUndoButtons();
            }
        }

        _isMovingElement = false;
        DrawCanvas.ReleaseMouseCapture();
        UpdateSelectionBorder();
    }

    private UIElement? HitTestTopLevel(Point point)
    {
        // Проверяем элементы сверху вниз и не зависим от IsHitTestVisible
        // слоя: это позволяет выделять объекты инструментом «Текст».
        for (var i = DrawCanvas.Children.Count - 1; i >= 0; i--)
        {
            if (DrawCanvas.Children[i] is not UIElement element)
                continue;

            try
            {
                var local = element.TransformToAncestor(DrawCanvas).Inverse.Transform(point);
                if (VisualTreeHelper.HitTest(element, local) != null)
                    return element;
            }
            catch (InvalidOperationException)
            {
                // Элемент мог быть удалён во время обхода.
            }
        }

        return null;
    }

    private void SelectElement(UIElement element)
    {
        _selectedElement = element;
        SyncToolbarFromElement(element);
        UpdateSelectionBorder();
        _selectionBorder.Visibility = Visibility.Visible;
    }

    private void UpdateSelectionBorder()
    {
        if (_selectedElement == null || _selectionBorder == null)
            return;

        try
        {
            var rect = GetElementBounds(_selectedElement);
            Canvas.SetLeft(_selectionBorder, rect.X - 2);
            Canvas.SetTop(_selectionBorder, rect.Y - 2);
            _selectionBorder.Width = Math.Max(2, rect.Width + 4);
            _selectionBorder.Height = Math.Max(2, rect.Height + 4);
            _selectionBorder.Visibility = Visibility.Visible;
            UpdateSelectionOverlay(rect);
            RefreshEditableFrames();
        }
        catch (Exception ex)
        {
            AppLog.Write("Selection overlay update failed: " + ex);
            ClearSelection();
        }
    }

    private void ClearSelection()
    {
        _selectedElement = null;
        _isMovingElement = false;
        _moveTransform = null;
        _isResizing = false;
        _isRotating = false;
        _resizeHandleTag = null;
        _activeTransform = null;
        _activeScale = null;
        _activeRotate = null;
        _activeTranslate = null;

        if (_selectionBorder != null)
            _selectionBorder.Visibility = Visibility.Collapsed;
        foreach (var handle in _resizeHandles)
            handle.Visibility = Visibility.Collapsed;
        if (_rotateHandle != null)
            _rotateHandle.Visibility = Visibility.Collapsed;
        if (_rotateLine != null)
            _rotateLine.Visibility = Visibility.Collapsed;
        if (_deleteHandle != null)
            _deleteHandle.Visibility = Visibility.Collapsed;
        if (_startPointHandle != null)
            _startPointHandle.Visibility = Visibility.Collapsed;
        if (_endPointHandle != null)
            _endPointHandle.Visibility = Visibility.Collapsed;
        _isEndpointDragging = false;
        _endpointHandleTag = null;
        _endpointElement = null;
        _endpointOldState = null;
    }

    private void UpdateBox(Shape shape, Point point)
    {
        var left = Math.Min(_dragStart.X, point.X);
        var top = Math.Min(_dragStart.Y, point.Y);
        Canvas.SetLeft(shape, left);
        Canvas.SetTop(shape, top);
        shape.Width = Math.Abs(point.X - _dragStart.X);
        shape.Height = Math.Abs(point.Y - _dragStart.Y);
    }

    private System.Windows.Controls.Image? CreateBlur(Point start, Point end)
    {
        var x = (int)Math.Round(Math.Min(start.X, end.X));
        var y = (int)Math.Round(Math.Min(start.Y, end.Y));
        var w = (int)Math.Round(Math.Abs(end.X - start.X));
        var h = (int)Math.Round(Math.Abs(end.Y - start.Y));
        if (w < 6 || h < 6)
            return null;

        x = Math.Clamp(x, 0, _sourceBitmap.Width - 1);
        y = Math.Clamp(y, 0, _sourceBitmap.Height - 1);
        w = Math.Clamp(w, 1, _sourceBitmap.Width - x);
        h = Math.Clamp(h, 1, _sourceBitmap.Height - y);

        var block = Math.Max(4, Math.Min(w, h) / 12);
        var smallWidth = Math.Max(1, w / block);
        var smallHeight = Math.Max(1, h / block);

        using var small = new Drawing.Bitmap(smallWidth, smallHeight);
        using (var graphics = Drawing.Graphics.FromImage(small))
        {
            graphics.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(
                _sourceBitmap,
                new Drawing.Rectangle(0, 0, smallWidth, smallHeight),
                new Drawing.Rectangle(x, y, w, h),
                Drawing.GraphicsUnit.Pixel);
        }

        using var big = new Drawing.Bitmap(w, h);
        using (var graphics = Drawing.Graphics.FromImage(big))
        {
            graphics.InterpolationMode = Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half;
            graphics.DrawImage(small, 0, 0, w, h);
        }

        var image = new System.Windows.Controls.Image
        {
            Source = ToBitmapSource(big),
            Width = w,
            Height = h,
            Stretch = Stretch.Fill
        };
        Canvas.SetLeft(image, x);
        Canvas.SetTop(image, y);
        DrawCanvas.Children.Add(image);
        return image;
    }

    private void AddNumber(Point point)
    {
        var size = Math.Clamp(_image.PixelHeight * 0.035, 26, 72);
        var brush = new SolidColorBrush(_color);
        brush.Freeze();

        var grid = new Grid { Width = size, Height = size };
        var ellipse = new Ellipse
        {
            Fill = brush,
            Stroke = Brushes.White,
            StrokeThickness = Math.Max(1.5, size * 0.05)
        };
        var text = new TextBlock
        {
            Text = (_numberCounter++).ToString(),
            Foreground = Brushes.White,
            FontSize = size * 0.46,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(ellipse);
        grid.Children.Add(text);
        Canvas.SetLeft(grid, point.X - size / 2);
        Canvas.SetTop(grid, point.Y - size / 2);
        DrawCanvas.Children.Add(grid);
        Commit(grid, NewElementInfo(ElementKind.Number));
    }

    private void Commit(UIElement element, ElementInfo info)
    {
        _elementInfo[element] = info;
        _undo.Push(new AddElementAction(this, element));
        _redo.Clear();
        UpdateUndoButtons();
        RefreshEditableFrames();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        if (_undo.Count == 0)
            return;
        if (_activeTextBox != null)
            CommitText();
        ClearSelection();
        var action = _undo.Pop();
        action.Undo();
        _redo.Push(action);
        UpdateUndoButtons();
        RefreshEditableFrames();
    }

    private void Redo()
    {
        if (_redo.Count == 0)
            return;
        ClearSelection();
        var action = _redo.Pop();
        action.Redo();
        _undo.Push(action);
        UpdateUndoButtons();
        RefreshEditableFrames();
    }

    private void TextLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_activeTextBox != null)
            CommitText();

        var point = ClampPoint(e.GetPosition(TextLayer));
        if (HitTestTopLevel(point) != null)
        {
            HandleSelectMouseDown(e);
            e.Handled = true;
            return;
        }

        ClearSelection();
        var fontSize = Math.Clamp(_fontSize, 10, 200);
        var box = new TextBox
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = fontSize,
            Foreground = new SolidColorBrush(_color),
            Background = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
            BorderBrush = (Brush)FindResource("AccentBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            MinWidth = 140,
            MaxWidth = Math.Max(140, _image.PixelWidth - point.X - 8),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap
        };
        Canvas.SetLeft(box, point.X);
        Canvas.SetTop(box, point.Y);
        box.PreviewKeyDown += ActiveTextBox_PreviewKeyDown;
        box.LostKeyboardFocus += (_, _) =>
        {
            if (_activeTextBox == box)
                CommitText();
        };
        TextLayer.Children.Add(box);
        _activeTextBox = box;
        box.Focus();
        Keyboard.Focus(box);
        e.Handled = true;
    }

    private void ActiveTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelText();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            CommitText();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            return;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            CommitText();
            e.Handled = true;
        }
    }

    private void CommitText()
    {
        var box = _activeTextBox;
        if (box == null)
            return;
        _activeTextBox = null;

        var text = box.Text;
        var left = Canvas.GetLeft(box);
        var top = Canvas.GetTop(box);
        var fontSize = box.FontSize;
        var foreground = box.Foreground;
        TextLayer.Children.Remove(box);

        if (string.IsNullOrWhiteSpace(text))
            return;

        var block = new TextBlock
        {
            Text = text,
            FontFamily = box.FontFamily,
            FontSize = fontSize,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = Math.Max(140, _image.PixelWidth - left - 8)
        };
        Canvas.SetLeft(block, left);
        Canvas.SetTop(block, top);
        DrawCanvas.Children.Add(block);
        var info = NewElementInfo(ElementKind.Text);
        info.FontSize = fontSize;
        if (foreground is SolidColorBrush foregroundBrush)
            info.Color = foregroundBrush.Color;
        Commit(block, info);
    }

    private void CancelText()
    {
        if (_activeTextBox == null)
            return;
        TextLayer.Children.Remove(_activeTextBox);
        _activeTextBox = null;
    }

    private Point ConstrainLinePoint(Point start, Point end)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            return end;

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01)
            return end;

        const double step = Math.PI / 4;
        var angle = Math.Round(Math.Atan2(dy, dx) / step) * step;
        var length = Math.Sqrt(dx * dx + dy * dy);
        return ClampPoint(new Point(
            start.X + Math.Cos(angle) * length,
            start.Y + Math.Sin(angle) * length));
    }

    private static double Distance(Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private Point ClampPoint(Point point) => new(
        Math.Clamp(point.X, 0, DrawCanvas.Width),
        Math.Clamp(point.Y, 0, DrawCanvas.Height));

    private BitmapSource RenderFlattened()
    {
        if (_activeTextBox != null)
            CommitText();

        var width = _image.PixelWidth;
        var height = _image.PixelHeight;
        var background = DrawCanvas.Background;
        DrawCanvas.Background = null;
        var frames = BuildCurrentFrames();
        var visual = new DrawingVisual();
        try
        {
            using var dc = visual.RenderOpen();
            dc.DrawImage(_image, new Rect(0, 0, width, height));
            if (frames.Count > 0)
                EditableFrameCodec.DrawFrames(dc, frames);
            var brush = new VisualBrush(DrawCanvas)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, width, height),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, width, height)
            };
            dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        }
        finally
        {
            DrawCanvas.Background = background;
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => Copy();

    private void Copy()
    {
        try
        {
            var bitmap = RenderFlattened();
            if (ScreenshotSaver.TryCopyToClipboard(bitmap))
            {
                StatusText.Text = "Скриншот скопирован в буфер обмена";
                Close();
            }
            else
            {
                StatusText.Text = "Не удалось скопировать: буфер обмена занят";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка копирования: " + ex.Message;
        }
    }

    /// <summary>
    /// Вставляет изображение из буфера обмена объектом поверх снимка.
    /// </summary>
    private void PasteImage()
    {
        var source = ScreenshotSaver.TryGetClipboardImage();
        if (source == null)
        {
            StatusText.Text = "В буфере обмена нет изображения";
            return;
        }

        var maxWidth = Math.Max(32, _image.PixelWidth - 16);
        var maxHeight = Math.Max(32, _image.PixelHeight - 16);
        var scale = Math.Min(1.0, Math.Min(maxWidth / (double)source.PixelWidth,
            maxHeight / (double)source.PixelHeight));
        var width = Math.Max(1, source.PixelWidth * scale);
        var height = Math.Max(1, source.PixelHeight * scale);

        var image = new System.Windows.Controls.Image
        {
            Source = source,
            Width = width,
            Height = height,
            Stretch = Stretch.Fill
        };
        Canvas.SetLeft(image, (_image.PixelWidth - width) / 2);
        Canvas.SetTop(image, (_image.PixelHeight - height) / 2);
        DrawCanvas.Children.Add(image);
        DrawCanvas.UpdateLayout();
        Commit(image, NewElementInfo(ElementKind.PastedImage));
        SetTool(EditorTool.Select);
        SelectElement(image);
        UpdateSelectionBorder();
        StatusText.Text = "Изображение вставлено из буфера";
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();

    private void Save()
    {
        try
        {
            var bitmap = RenderFlattened();
            var path = ScreenshotSaver.Save(bitmap, _settings);
            StatusText.Text = "Сохранено: " + path;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка сохранения: " + ex.Message;
        }
    }

    private void SaveAs()
    {
        try
        {
            var bitmap = RenderFlattened();
            var extension = _settings.ScreenshotFormat == "jpg" ? ".jpg" : ".png";
            var baseName = FileNameTemplate.Resolve(_settings.ScreenshotFileNameTemplate, DateTime.Now);
            var dialog = new SaveFileDialog
            {
                Title = "Сохранить скриншот",
                InitialDirectory = _settings.ScreenshotsPath,
                FileName = baseName + extension,
                DefaultExt = extension,
                Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg",
                AddExtension = true
            };

            if (dialog.ShowDialog(this) != true)
                return;

            var quality = System.IO.Path.GetExtension(dialog.FileName).Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                ? _settings.JpegQuality
                : 100;
            ScreenshotSaver.Encode(bitmap, dialog.FileName, quality);
            StatusText.Text = "Сохранено: " + dialog.FileName;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка сохранения: " + ex.Message;
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true)
                return;

            var bitmap = RenderFlattened();
            var image = new System.Windows.Controls.Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                Width = dialog.PrintableAreaWidth,
                Height = dialog.PrintableAreaHeight
            };
            image.Measure(new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight));
            image.Arrange(new Rect(0, 0, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight));
            dialog.PrintVisual(image, "Скриншот");
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка печати: " + ex.Message;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || e.ClickCount != 1)
            return;

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена — перетаскивание не начинаем.
        }
    }

    private void WindowDragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        TitleBar_MouseLeftButtonDown(sender, e);
        e.Handled = true;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape)
            {
                CancelText();
                e.Handled = true;
            }
            return;
        }

        if (_selectedElement != null && e.Key is Key.Delete or Key.Back)
        {
            DeleteSelectedElement();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _selectedElement != null)
        {
            ClearSelection();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            EditorTool? shortcut = e.Key switch
            {
                Key.V => EditorTool.Select,
                Key.P => EditorTool.Pen,
                Key.L => EditorTool.Line,
                Key.A => EditorTool.Arrow,
                Key.R => EditorTool.Rectangle,
                Key.E => EditorTool.Ellipse,
                Key.T => EditorTool.Text,
                Key.M => EditorTool.Marker,
                Key.B => EditorTool.Blur,
                Key.N => EditorTool.Number,
                _ => null
            };

            if (shortcut is { } tool)
            {
                SetTool(tool);
                e.Handled = true;
                return;
            }
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z:
                    Undo();
                    e.Handled = true;
                    return;
                case Key.Y:
                    Redo();
                    e.Handled = true;
                    return;
                case Key.C:
                    Copy();
                    e.Handled = true;
                    return;
                case Key.V:
                    PasteImage();
                    e.Handled = true;
                    return;
                case Key.S:
                    Save();
                    e.Handled = true;
                    return;
            }
        }

        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private static Drawing.Bitmap ToDrawingBitmap(BitmapSource source)
    {
        BitmapSource converted = source;
        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
            converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);

        var bitmap = new Drawing.Bitmap(width, height, DrawingImaging.PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new Drawing.Rectangle(0, 0, width, height),
            DrawingImaging.ImageLockMode.WriteOnly,
            DrawingImaging.PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(pixels, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    private static BitmapSource ToBitmapSource(Drawing.Bitmap bitmap)
    {
        var handle = bitmap.GetHbitmap(Drawing.Color.FromArgb(0));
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

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy,
        int uFlags);

    private interface IEditorAction
    {
        void Undo();
        void Redo();
    }

    private sealed class AddElementAction : IEditorAction
    {
        private readonly EditorWindow _owner;
        private readonly UIElement _element;

        public AddElementAction(EditorWindow owner, UIElement element)
        {
            _owner = owner;
            _element = element;
        }

        public void Undo() => _owner.DrawCanvas.Children.Remove(_element);

        public void Redo()
        {
            if (!_owner.DrawCanvas.Children.Contains(_element))
                _owner.DrawCanvas.Children.Add(_element);
        }
    }

    private sealed class ElementPropertyAction : IEditorAction
    {
        private readonly EditorWindow _owner;
        private readonly UIElement _element;
        private readonly ElementState _oldState;
        private readonly ElementState _newState;

        public ElementPropertyAction(EditorWindow owner, UIElement element,
            ElementState oldState, ElementState newState)
        {
            _owner = owner;
            _element = element;
            _oldState = oldState;
            _newState = newState;
        }

        public void Undo() => _owner.ApplyElementState(_element, _oldState);

        public void Redo() => _owner.ApplyElementState(_element, _newState);
    }

    private sealed record TransformState(double ScaleX, double ScaleY, double Angle, double X, double Y);

    private sealed class TransformElementAction : IEditorAction
    {
        private readonly TransformGroup _group;
        private readonly TransformState _oldState;
        private readonly TransformState _newState;

        public TransformElementAction(TransformGroup group, TransformState oldState, TransformState newState)
        {
            _group = group;
            _oldState = oldState;
            _newState = newState;
        }

        public void Undo() => Apply(_oldState);

        public void Redo() => Apply(_newState);

        private void Apply(TransformState state)
        {
            if (FindTransform<ScaleTransform>(_group) is { } scale)
            {
                scale.ScaleX = state.ScaleX;
                scale.ScaleY = state.ScaleY;
            }

            if (FindTransform<RotateTransform>(_group) is { } rotate)
                rotate.Angle = state.Angle;

            if (FindTransform<TranslateTransform>(_group) is { } translate)
            {
                translate.X = state.X;
                translate.Y = state.Y;
            }
        }
    }

    private sealed class RemoveElementAction : IEditorAction
    {
        private readonly Canvas _parent;
        private readonly UIElement _element;
        private readonly int _index;

        public RemoveElementAction(Canvas parent, UIElement element, int index)
        {
            _parent = parent;
            _element = element;
            _index = index;
        }

        public void Undo()
        {
            if (!_parent.Children.Contains(_element))
                _parent.Children.Insert(Math.Min(_index, _parent.Children.Count), _element);
        }

        public void Redo() => _parent.Children.Remove(_element);
    }

    private sealed class MoveElementAction : IEditorAction
    {
        private readonly TranslateTransform _transform;
        private readonly double _oldX;
        private readonly double _oldY;
        private readonly double _newX;
        private readonly double _newY;

        public MoveElementAction(TranslateTransform transform, double oldX, double oldY, double newX, double newY)
        {
            _transform = transform;
            _oldX = oldX;
            _oldY = oldY;
            _newX = newX;
            _newY = newY;
        }

        public void Undo()
        {
            _transform.X = _oldX;
            _transform.Y = _oldY;
        }

        public void Redo()
        {
            _transform.X = _newX;
            _transform.Y = _newY;
        }
    }
}
