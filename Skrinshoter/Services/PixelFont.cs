using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfColor = System.Windows.Media.Color;

namespace SkrinshoterClone.Services;

/// <summary>
/// Пиксельный шрифт для текста и нумерации, создаваемых Скриншотером.
/// Глифы растрируются из системного моноширинного шрифта в сетку 5×8 ячеек
/// и рисуются квадратными блоками. Декодер распознаёт их по шаблонам.
/// </summary>
public static class PixelFont
{
    public const int GlyphCols = 7;
    public const int GlyphRows = 10;
    public const int AdvanceCols = 8;
    public const int LineRows = 11;
    public const int SampleSize = 8;

    private const string Charset =
        "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ" +
        "абвгдеёжзийклмнопрстуфхцчшщъыьэюя" +
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ" +
        "abcdefghijklmnopqrstuvwxyz" +
        "0123456789" +
        ".,!?;:-–—()[]{}\"'«»/\\|_+=*%#@&<>^~`$№";

    private static readonly ConcurrentDictionary<char, bool[]> Cache = new();
    private static readonly Lazy<Dictionary<UInt128, char>> TemplateMap = new(BuildTemplateMap);
    private static readonly Lazy<List<(UInt128 Pattern, char Char)>> TemplateList = new(BuildTemplateList);
    private static readonly Lazy<Dictionary<char, UInt128>> PatternMap = new(BuildPatternMap);
    private static readonly Lazy<HashSet<char>> KnownChars = new(() => new HashSet<char>(Charset));

    public static int CellSize(double fontSize)
    {
        if (fontSize <= 18) return 2;
        if (fontSize <= 26) return 3;
        if (fontSize <= 38) return 4;
        if (fontSize <= 52) return 6;
        return 8;
    }

    public static double FontSizeForCell(int cell)
    {
        if (cell <= 2) return 16;
        if (cell <= 3) return 24;
        if (cell <= 4) return 32;
        if (cell <= 6) return 48;
        return 64;
    }

    public static int NumberCellSize(double diameter) =>
        Math.Max(1, (int)Math.Round(diameter / 16.0));

    public static bool IsSupported(char c) => c == ' ' || c == '\t' || KnownChars.Value.Contains(c);

    public static IReadOnlyDictionary<UInt128, char> Templates => TemplateMap.Value;

    public static bool TryGetChar(UInt128 pattern, out char c) =>
        TemplateMap.Value.TryGetValue(pattern, out c);

    public static bool TryFindNearest(UInt128 pattern, int maxDistance, out char c)
    {
        c = '\0';
        var bestDistance = int.MaxValue;
        foreach (var (candidate, candidateChar) in TemplateList.Value)
        {
            var diff = pattern ^ candidate;
            var dist = System.Numerics.BitOperations.PopCount((ulong)diff) + System.Numerics.BitOperations.PopCount((ulong)(diff >> 64));
            if (dist < bestDistance)
            {
                bestDistance = dist;
                c = candidateChar;
            }
        }

        return bestDistance <= maxDistance;
    }

    public static bool TryGetPattern(char c, out UInt128 pattern) =>
        PatternMap.Value.TryGetValue(c, out pattern);

    public static Size Measure(string? text, double fontSize)
    {
        var cell = CellSize(fontSize);
        var lines = SplitLines(text);
        var maxCols = 0;
        foreach (var line in lines)
            maxCols = Math.Max(maxCols, line.Length);
        return new Size(
            Math.Max(cell * AdvanceCols, maxCols * AdvanceCols * cell),
            Math.Max(cell * LineRows, lines.Length * LineRows * cell));
    }

    public static Size MeasureNumber(string? text, double diameter)
    {
        var cell = NumberCellSize(diameter);
        var len = Math.Max(1, (text ?? string.Empty).Length);
        var width = ((len * AdvanceCols) - 1) * cell;
        return new Size(width, GlyphRows * cell);
    }

    public static void DrawText(DrawingContext dc, string? text, double x, double y,
        double fontSize, WpfColor color)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var cell = CellSize(fontSize);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var geometry = BuildTextGeometry(text, x, y, cell);
        if (geometry != null)
            dc.DrawGeometry(brush, null, geometry);
    }

    public static Geometry? BuildTextGeometry(string? text, double x, double y, int cell)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var lines = SplitLines(text);
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                var line = lines[lineIndex];
                var lineY = y + lineIndex * LineRows * cell;
                for (var i = 0; i < line.Length; i++)
                {
                    var glyph = GetGlyph(line[i]);
                    var glyphX = x + i * AdvanceCols * cell;
                    for (var r = 0; r < GlyphRows; r++)
                    for (var c = 0; c < GlyphCols; c++)
                    {
                        if (!glyph[r * GlyphCols + c])
                            continue;
                        var rx = glyphX + c * cell;
                        var ry = lineY + r * cell;
                        ctx.BeginFigure(new Point(rx, ry), true, true);
                        ctx.LineTo(new Point(rx + cell, ry), true, false);
                        ctx.LineTo(new Point(rx + cell, ry + cell), true, false);
                        ctx.LineTo(new Point(rx, ry + cell), true, false);
                    }
                }
            }
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>
    /// Рисует цифры/текст по центру круга номера.
    /// </summary>
    public static void DrawNumberText(DrawingContext dc, string? text, Rect bounds, WpfColor color)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var cell = NumberCellSize(bounds.Width);
        var inkWidth = ((text.Length * AdvanceCols) - 1) * cell;
        var inkHeight = GlyphRows * cell;
        var left = bounds.X + (bounds.Width - inkWidth) / 2.0;
        var top = bounds.Y + (bounds.Height - inkHeight) / 2.0;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            for (var i = 0; i < text.Length; i++)
            {
                var glyph = GetGlyph(text[i]);
                var glyphX = left + i * AdvanceCols * cell;
                for (var r = 0; r < GlyphRows; r++)
                for (var c = 0; c < GlyphCols; c++)
                {
                    if (!glyph[r * GlyphCols + c])
                        continue;
                    var rx = glyphX + c * cell;
                    var ry = top + r * cell;
                    ctx.BeginFigure(new Point(rx, ry), true, true);
                    ctx.LineTo(new Point(rx + cell, ry), true, false);
                    ctx.LineTo(new Point(rx + cell, ry + cell), true, false);
                    ctx.LineTo(new Point(rx, ry + cell), true, false);
                }
            }
        }

        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    public static bool[] GetGlyph(char c)
    {
        return Cache.GetOrAdd(c, BuildGlyph);
    }

    private static string[] SplitLines(string? text) =>
        (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');

    private static UInt128 GlyphBits(bool[] glyph)
    {
        UInt128 bits = 0;
        for (var i = 0; i < glyph.Length && i < 64; i++)
        {
            if (glyph[i])
                bits |= (UInt128)1 << i;
        }

        return bits;
    }

    private static Dictionary<UInt128, char> BuildTemplateMap()
    {
        var map = new Dictionary<UInt128, char>();
        // Приоритет: кириллица (русский интерфейс), затем латиница, цифры, знаки.
        foreach (var c in Charset)
        {
            if (char.IsWhiteSpace(c))
                continue;
            var bits = GlyphBits(GetGlyph(c));
            if (bits == 0)
                continue;
            map.TryAdd(bits, c);
        }

        return map;
    }

    private static List<(UInt128 Pattern, char Char)> BuildTemplateList()
    {
        var list = new List<(UInt128, char)>();
        foreach (var pair in TemplateMap.Value)
            list.Add((pair.Key, pair.Value));
        return list;
    }

    private static Dictionary<char, UInt128> BuildPatternMap()
    {
        var map = new Dictionary<char, UInt128>();
        foreach (var c in Charset)
        {
            if (char.IsWhiteSpace(c))
                continue;
            var bits = GlyphBits(GetGlyph(c));
            if (bits != 0)
                map[c] = bits;
        }

        return map;
    }

    private static bool[] BuildGlyph(char c)
    {
        var result = new bool[GlyphCols * GlyphRows];
        if (char.IsWhiteSpace(c) || c == '\r' || c == '\n')
            return result;

        try
        {
            var width = GlyphCols * SampleSize;
            var height = GlyphRows * SampleSize;
            var typeface = new Typeface(new FontFamily("Consolas"), FontStyles.Normal,
                FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(c.ToString(), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 80, Brushes.White, 1.0);

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
                // Базовая линия на 7-м ряду сетки, чтобы сверху и снизу оставались поля.
                var baseline = 7.8 * SampleSize;
                dc.DrawText(formatted, new Point(2, baseline - formatted.Baseline));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var stride = width * 4;
            var pixels = new byte[stride * height];
            bitmap.CopyPixels(pixels, stride, 0);

            for (var r = 0; r < GlyphRows; r++)
            for (var col = 0; col < GlyphCols; col++)
            {
                var count = 0;
                for (var py = 0; py < SampleSize; py++)
                for (var px = 0; px < SampleSize; px++)
                {
                    var x = col * SampleSize + px;
                    var y = r * SampleSize + py;
                    var idx = y * stride + x * 4;
                    var alpha = pixels[idx + 3];
                    if (alpha > 80)
                        count++;
                }

                if (count >= (SampleSize * SampleSize) * 0.30)
                    result[r * GlyphCols + col] = true;
            }
        }
        catch
        {
            // Если шрифт недоступен, остаётся пустой глиф.
        }

        return result;
    }
}
