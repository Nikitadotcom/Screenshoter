using System.Windows;
using System.Windows.Media;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>
/// Номер в закрашенном круге; цифры рисуются пиксельным шрифтом.
/// </summary>
public sealed class PixelNumberElement : FrameworkElement
{
    private string _text = "1";
    private Color _color = Colors.Red;
    private double _diameter = 40;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value ?? string.Empty;
            InvalidateVisual();
        }
    }

    public Color Color
    {
        get => _color;
        set
        {
            if (_color == value)
                return;
            _color = value;
            InvalidateVisual();
        }
    }

    public double Diameter
    {
        get => _diameter;
        set
        {
            var next = Math.Max(8, value);
            if (Math.Abs(_diameter - next) < 0.001)
                return;
            _diameter = next;
            Width = next;
            Height = next;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(_diameter, _diameter);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var size = Math.Max(8, Math.Min(RenderSize.Width, RenderSize.Height));
        var rect = new Rect(0, 0, size, size);
        var brush = new SolidColorBrush(_color);
        brush.Freeze();
        var borderWidth = Math.Max(1.5, size * 0.05);
        var pen = new Pen(Brushes.White, borderWidth);
        pen.Freeze();
        var radius = Math.Max(1, size / 2.0 - borderWidth / 2.0);
        dc.DrawEllipse(brush, pen, new Point(size / 2.0, size / 2.0), radius, radius);
        PixelFont.DrawNumberText(dc, _text, rect, Colors.White);
    }
}
