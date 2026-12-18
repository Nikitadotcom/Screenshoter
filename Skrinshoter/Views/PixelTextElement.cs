using System.Windows;
using System.Windows.Media;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>
/// Текст, нарисованный пиксельным шрифтом Скриншотера.
/// </summary>
public sealed class PixelTextElement : FrameworkElement
{
    private string _text = string.Empty;
    private Color _color = Colors.White;
    private double _fontSize = 32;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value ?? string.Empty;
            InvalidateMeasure();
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

    public double FontSize
    {
        get => _fontSize;
        set
        {
            if (Math.Abs(_fontSize - value) < 0.001)
                return;
            _fontSize = Math.Max(8, value);
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public void UpdateSize()
    {
        var size = PixelFont.Measure(_text, _fontSize);
        Width = size.Width;
        Height = size.Height;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = PixelFont.Measure(_text, _fontSize);
        if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
            return size;
        return new Size(Math.Min(size.Width, availableSize.Width), Math.Min(size.Height, availableSize.Height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var rect = new Rect(0, 0, Math.Max(1, RenderSize.Width), Math.Max(1, RenderSize.Height));
        dc.DrawRectangle(Brushes.Transparent, null, rect);
        PixelFont.DrawText(dc, _text, 0, 0, _fontSize, _color);
    }
}
