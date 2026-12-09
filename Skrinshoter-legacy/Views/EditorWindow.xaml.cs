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
        Color.FromRgb(0xFF, 0x5A, 0x66),
        Colors.White,
        Color.FromRgb(0xFF, 0xD4, 0x00),
        Color.FromRgb(0x00, 0xC8, 0x53),
        Color.FromRgb(0x29, 0x79, 0xFF),
        Color.FromRgb(0xAA, 0x00, 0xFF),
        Color.FromRgb(0xFF, 0x6D, 0x00),
        Color.FromRgb(0x00, 0xBC, 0xD4),
        Color.FromRgb(0x10, 0x12, 0x18)
    };

    private static readonly Brush SwatchOutline = CreateSwatchOutline();

    private static Brush CreateSwatchOutline()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    private BitmapSource _image;
    private readonly AppSettings _settings;
    private readonly Drawing.Bitmap _sourceBitmap;
    private readonly Stack<IEditorAction> _undo = new();
    private readonly Stack<IEditorAction> _redo = new();
    private readonly List<ToggleButton> _toolButtons = new();
    private readonly List<Border> _swatches = new();

    private EditorTool _tool = EditorTool.Pen;
    private Color _color = Palette[0];
    private double _thickness = 2;
    private double _fontSize = 32;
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

    public EditorWindow(BitmapSource image, AppSettings settings)
    {
        InitializeComponent();
        _image = image;
        _settings = settings;
        _sourceBitmap = ToDrawingBitmap(image);

        BaseImage.Source = image;
        CanvasHost.Width = image.PixelWidth;
        CanvasHost.Height = image.PixelHeight;
        DrawCanvas.Width = image.PixelWidth;
        DrawCanvas.Height = image.PixelHeight;
        SelectionLayer.Width = image.PixelWidth;
        SelectionLayer.Height = image.PixelHeight;
        TextLayer.Width = image.PixelWidth;
        TextLayer.Height = image.PixelHeight;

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

        if (FontSizeCombo.SelectedItem is ComboBoxItem { Content: not null } fontSizeItem &&
            double.TryParse(fontSizeItem.Content.ToString(), out var initialFontSize))
        {
            _fontSize = initialFontSize;
        }

        Loaded += (_, _) => PlaceWithinScreen();

        _toolButtons.AddRange(new[]
        {
            SelectToolButton, PenToolButton, LineToolButton, ArrowToolButton, RectToolButton, EllipseToolButton,
            TextToolButton, MarkerToolButton, BlurToolButton, NumberToolButton
        });

        BuildPalette();
        SetTool(EditorTool.Pen);
        UpdateUndoButtons();
        UpdateStatus();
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

    private void PlaceWithinScreen()
    {
        try
        {
            var screen = ScreenInfo.GetCursorWorkArea();
            const int margin = 16;
            var width = Math.Max(640, screen.Width - margin * 2);
            var height = Math.Max(480, screen.Height - margin * 2);
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, new IntPtr(-1), screen.Left + margin, screen.Top + margin, width, height,
                0x0010 | 0x0040);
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
            Background = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x3D)),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand,
            BorderBrush = SwatchOutline,
            BorderThickness = new Thickness(2),
            ToolTip = "Свой цвет",
            Child = new TextBlock
            {
                Text = "+",
                Foreground = Brushes.White,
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

    private void PickCustomColor()
    {
        var chosen = ColorPicker.Show(new WindowInteropHelper(this).Handle, _color);
        if (chosen is null || _customSwatch == null)
            return;

        _color = chosen.Value;
        _customSwatch.Background = new SolidColorBrush(_color);
        UpdateSwatchSelection();
        UpdateStatus();
    }

    private void SetColor(Color color)
    {
        _color = color;
        UpdateSwatchSelection();
        UpdateStatus();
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
        UpdateStatus();
    }

    private void FontSizeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FontSizeCombo?.SelectedItem is ComboBoxItem { Content: not null } item &&
            double.TryParse(item.Content.ToString(), out var size))
        {
            _fontSize = size;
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
        StatusText.Text = $"{_image.PixelWidth} × {_image.PixelHeight} · {toolName} · толщина {Math.Round(_thickness)}";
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
                    line.X2 = point.X;
                    line.Y2 = point.Y;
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
                Commit(_draftPolyline);
            _draftPolyline = null;
            return;
        }

        if (_draftShape == null)
            return;

        var shape = _draftShape;
        _draftShape = null;

        if (_tool == EditorTool.Arrow)
        {
            DrawCanvas.Children.Remove(shape);
            var arrow = CreateArrow(_dragStart, point);
            if (arrow != null)
            {
                DrawCanvas.Children.Add(arrow);
                Commit(arrow);
            }
            return;
        }

        if (_tool == EditorTool.Blur)
        {
            DrawCanvas.Children.Remove(shape);
            var blur = CreateBlur(_dragStart, point);
            if (blur != null)
                Commit(blur);
            return;
        }

        var width = Math.Abs(point.X - _dragStart.X);
        var height = Math.Abs(point.Y - _dragStart.Y);
        if (width < 3 || height < 3)
        {
            DrawCanvas.Children.Remove(shape);
            return;
        }

        Commit(shape);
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
        _moveTransform = element.RenderTransform as TranslateTransform;
        if (_moveTransform == null)
        {
            _moveTransform = new TranslateTransform();
            element.RenderTransform = _moveTransform;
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
        var hit = DrawCanvas.InputHitTest(point) as DependencyObject;
        while (hit != null)
        {
            var parent = VisualTreeHelper.GetParent(hit);
            if (ReferenceEquals(parent, DrawCanvas))
                return hit as UIElement;
            hit = parent;
        }

        return null;
    }

    private void SelectElement(UIElement element)
    {
        _selectedElement = element;
        UpdateSelectionBorder();
        _selectionBorder.Visibility = Visibility.Visible;
    }

    private void UpdateSelectionBorder()
    {
        if (_selectedElement == null || _selectionBorder == null)
            return;

        try
        {
            var bounds = VisualTreeHelper.GetDescendantBounds(_selectedElement);
            if (bounds.IsEmpty)
                bounds = new Rect(0, 0, _selectedElement.RenderSize.Width, _selectedElement.RenderSize.Height);

            var transform = _selectedElement.TransformToAncestor(DrawCanvas);
            var rect = transform.TransformBounds(bounds);
            Canvas.SetLeft(_selectionBorder, rect.X - 2);
            Canvas.SetTop(_selectionBorder, rect.Y - 2);
            _selectionBorder.Width = Math.Max(2, rect.Width + 4);
            _selectionBorder.Height = Math.Max(2, rect.Height + 4);
            _selectionBorder.Visibility = Visibility.Visible;
        }
        catch
        {
            ClearSelection();
        }
    }

    private void ClearSelection()
    {
        _selectedElement = null;
        _isMovingElement = false;
        _moveTransform = null;
        if (_selectionBorder != null)
            _selectionBorder.Visibility = Visibility.Collapsed;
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

    private Canvas? CreateArrow(Point start, Point end)
    {
        var vector = end - start;
        var length = vector.Length;
        if (length < 5)
            return null;

        var direction = vector / length;
        var perpendicular = new Vector(-direction.Y, direction.X);
        var head = Math.Max(11, _thickness * 4.5);
        var lineEnd = end - direction * (head * 0.55);
        var brush = new SolidColorBrush(_color);
        brush.Freeze();

        var line = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = lineEnd.X,
            Y2 = lineEnd.Y,
            Stroke = brush,
            StrokeThickness = _thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        var polygon = new Polygon
        {
            Fill = brush,
            Points = new PointCollection
            {
                end,
                end - direction * head + perpendicular * (head * 0.45),
                end - direction * head - perpendicular * (head * 0.45)
            }
        };

        var group = new Canvas();
        group.Children.Add(line);
        group.Children.Add(polygon);
        return group;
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
        Commit(grid);
    }

    private void Commit(UIElement element)
    {
        _undo.Push(new AddElementAction(this, element));
        _redo.Clear();
        UpdateUndoButtons();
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
    }

    private void TextLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_activeTextBox != null)
            CommitText();

        var point = ClampPoint(e.GetPosition(TextLayer));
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
        Commit(block);
    }

    private void CancelText()
    {
        if (_activeTextBox == null)
            return;
        TextLayer.Children.Remove(_activeTextBox);
        _activeTextBox = null;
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
        var visual = new DrawingVisual();
        try
        {
            using var dc = visual.RenderOpen();
            dc.DrawImage(_image, new Rect(0, 0, width, height));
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
        if (e.ButtonState == MouseButtonState.Pressed && e.ClickCount == 1)
            DragMove();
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
