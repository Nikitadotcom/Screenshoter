using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;
using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace SkrinshoterClone.Services;

public enum EditableObjectKind
{
    Line = 0,
    Arrow = 1,
    Rectangle = 2,
    Ellipse = 3,
    Text = 4,
    Number = 5
}

public sealed class EditableObjectData
{
    public EditableObjectKind Kind { get; set; }
    public WpfColor Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 2;
    public double ArrowSize { get; set; } = 1;
    public double FontSize { get; set; } = 32;
    public WpfPoint Start { get; set; }
    public WpfPoint End { get; set; }
    public WpfRect Bounds { get; set; }
    public string Text { get; set; } = string.Empty;
}

public sealed class EditableFrameVisual
{
    public Geometry RingGeometry { get; init; } = null!;
    public WpfRect RingBounds { get; init; }
    public WpfRect ElementBounds { get; init; }
}

public sealed class EditableDecodeResult
{
    public BitmapSource BaseImage { get; init; } = null!;
    public IReadOnlyList<EditableObjectData> Objects { get; init; } = Array.Empty<EditableObjectData>();
    public int FrameCount { get; init; }
}

/// <summary>
/// Тонкая (3 px) шахматная рамка снаружи контура элемента + пиксельный шрифт.
/// Геометрия, цвет, толщина и размер стрелки считываются из пикселей самого
/// элемента; рамка служит маркером «это редактируемый объект».
/// </summary>
public static class EditableFrameCodec
{
    public const double FrameWidth = 3.0;
    public const double CheckerModule = 3.0;

    // Редкие оттенки, визуально близкие к привычной палитре. Используются как
    // маркер для восстановления фигур без рамок.
    public static readonly WpfColor[] Palette =
    {
        WpfColor.FromRgb(0xFF, 0x24, 0x50), // красно-розовый
        WpfColor.FromRgb(0xF3, 0xE6, 0xFF), // светлый лавандовый
        WpfColor.FromRgb(0xF0, 0xD9, 0x5A), // жёлтый
        WpfColor.FromRgb(0x1F, 0xD1, 0x7C), // мятно-зелёный
        WpfColor.FromRgb(0x0A, 0x5B, 0xD6), // синий
        WpfColor.FromRgb(0xC1, 0x3B, 0xE8), // фиолетовый
        WpfColor.FromRgb(0xFF, 0x8A, 0x5C), // оранжево-коралловый
        WpfColor.FromRgb(0x00, 0xC4, 0xB3), // бирюзовый
        WpfColor.FromRgb(0x15, 0x14, 0x2B)  // тёмный индиго
    };

    private static readonly byte[][] PaletteBgr =
        Palette.Select(c => new[] { c.B, c.G, c.R }).ToArray();

    private static readonly Lazy<Brush> CheckerBrush = new(BuildCheckerBrush);
    private static readonly int[] ColorOrder = { 0, 2, 3, 4, 5, 6, 7, 8, 1 };

    public static bool IsCoreKind(EditableObjectKind kind) =>
        kind is EditableObjectKind.Line or EditableObjectKind.Arrow or EditableObjectKind.Rectangle
            or EditableObjectKind.Ellipse or EditableObjectKind.Text or EditableObjectKind.Number;

    private static Brush BuildCheckerBrush()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new WpfRect(0, 0, 6, 6));
            dc.DrawRectangle(Brushes.Black, null, new WpfRect(0, 0, 3, 3));
            dc.DrawRectangle(Brushes.Black, null, new WpfRect(3, 3, 3, 3));
        }

        group.Freeze();
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new WpfRect(0, 0, 6, 6),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new WpfRect(0, 0, 6, 6),
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top
        };
        brush.Freeze();
        return brush;
    }

    public static double ArrowHeadSize(EditableObjectData data) =>
        Math.Max(11, data.Thickness * 4.5) * Math.Max(0.5, data.ArrowSize);

    private static bool IsPointFinite(WpfPoint p) =>
        !double.IsNaN(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.X) && !double.IsInfinity(p.Y);

    private static bool IsRectFinite(WpfRect r) =>
        !r.IsEmpty && !double.IsNaN(r.X) && !double.IsNaN(r.Y) && !double.IsNaN(r.Width) &&
        !double.IsNaN(r.Height) && !double.IsInfinity(r.X) && !double.IsInfinity(r.Y) &&
        !double.IsInfinity(r.Width) && !double.IsInfinity(r.Height) &&
        r.Width >= 0.5 && r.Height >= 0.5;

    public static IReadOnlyList<EditableFrameVisual> BuildFrames(IEnumerable<EditableObjectData> objects) =>
        Array.Empty<EditableFrameVisual>();

    public static void DrawFrames(DrawingContext dc, IEnumerable<EditableFrameVisual> frames)
    {
    }

    public static EditableFrameVisual? BuildFrame(EditableObjectData data)
    {
        // Рамки отключены: объекты ищутся по цвету и форме.
        return null;
    }

    private static EditableFrameVisual? BuildFrameLegacy(EditableObjectData data)
    {
        if (!IsCoreKind(data.Kind))
            return null;

        if (data.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow)
        {
            if (!IsPointFinite(data.Start) || !IsPointFinite(data.End))
                return null;
            if ((data.End - data.Start).Length < 0.5)
                return null;
        }
        else if (!IsRectFinite(data.Bounds))
        {
            return null;
        }

        var thickness = Math.Max(1.0, data.Thickness);
        Geometry? visible;
        Geometry? expanded;
        try
        {
            (visible, expanded) = BuildContourGeometries(data, thickness, FrameWidth);
            if (visible == null || expanded == null)
                return null;

            var ring = Geometry.Combine(expanded, visible, GeometryCombineMode.Exclude, null, 0.1,
                ToleranceType.Absolute);
            if (ring == null || ring.IsEmpty())
                return null;
            ring.Freeze();

            var elemBounds = data.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow
                ? visible.Bounds
                : ElementRect(data);
            var ringBounds = expanded.Bounds;
            return new EditableFrameVisual
            {
                RingGeometry = ring,
                RingBounds = ringBounds,
                ElementBounds = elemBounds
            };
        }
        catch
        {
            return null;
        }
    }

    private static WpfRect ElementRect(EditableObjectData data) =>
        data.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow
            ? new WpfRect(Math.Min(data.Start.X, data.End.X), Math.Min(data.Start.Y, data.End.Y),
                Math.Max(1, Math.Abs(data.End.X - data.Start.X)), Math.Max(1, Math.Abs(data.End.Y - data.Start.Y)))
            : data.Bounds;

    private static WpfRect Inflate(WpfRect r, double d) =>
        new(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

    private static Geometry Widen(Geometry path, double thickness)
    {
        var pen = new Pen(Brushes.Black, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        return path.GetWidenedPathGeometry(pen, 0.1, ToleranceType.Absolute);
    }

    private static Geometry LinePath(WpfPoint a, WpfPoint b)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(a, false, false);
            ctx.LineTo(b, true, false);
        }

        return geometry;
    }

    private static Geometry TrianglePath(WpfPoint p1, WpfPoint p2, WpfPoint p3)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(p1, true, true);
            ctx.LineTo(p2, true, false);
            ctx.LineTo(p3, true, false);
        }

        return geometry;
    }

    private static (WpfPoint LineEnd, WpfPoint P2, WpfPoint P3, double Head) ArrowGeometryPoints(
        EditableObjectData data)
    {
        var vector = data.End - data.Start;
        var length = vector.Length;
        if (length < 0.01)
            return (data.End, data.End, data.End, 0);
        var dir = vector / length;
        var perp = new Vector(-dir.Y, dir.X);
        var head = Math.Min(ArrowHeadSize(data), Math.Max(2, length * 0.9));
        var lineEnd = data.End - dir * (head * 0.55);
        var p2 = data.End - dir * head + perp * (head * 0.45);
        var p3 = data.End - dir * head - perp * (head * 0.45);
        return (lineEnd, p2, p3, head);
    }

    private static (Geometry? Visible, Geometry? Expanded) BuildContourGeometries(
        EditableObjectData data, double thickness, double frameWidth)
    {
        switch (data.Kind)
        {
            case EditableObjectKind.Line:
            {
                var path = LinePath(data.Start, data.End);
                return (Widen(path, thickness), Widen(path, thickness + 2 * frameWidth));
            }
            case EditableObjectKind.Arrow:
            {
                var pts = ArrowGeometryPoints(data);
                if (pts.Head <= 0)
                    return (null, null);
                var shaft = LinePath(data.Start, pts.LineEnd);
                var triangle = TrianglePath(data.End, pts.P2, pts.P3);
                var visibleShaft = Widen(shaft, thickness);
                var visible = Geometry.Combine(visibleShaft, triangle, GeometryCombineMode.Union, null, 0.1,
                    ToleranceType.Absolute);
                var expandedShaft = Widen(shaft, thickness + 2 * frameWidth);
                var expandedTriangle = Geometry.Combine(triangle, Widen(triangle, 2 * frameWidth),
                    GeometryCombineMode.Union, null, 0.1, ToleranceType.Absolute);
                var expanded = Geometry.Combine(expandedShaft, expandedTriangle, GeometryCombineMode.Union,
                    null, 0.1, ToleranceType.Absolute);
                return (visible, expanded);
            }
            case EditableObjectKind.Rectangle:
            case EditableObjectKind.Text:
            {
                var r = data.Bounds;
                return (new RectangleGeometry(r), new RectangleGeometry(Inflate(r, frameWidth)));
            }
            case EditableObjectKind.Ellipse:
            case EditableObjectKind.Number:
            {
                var r = data.Bounds;
                var center = new WpfPoint(r.X + r.Width / 2, r.Y + r.Height / 2);
                var rx = r.Width / 2;
                var ry = r.Height / 2;
                var visible = new EllipseGeometry(center, rx, ry);
                var expanded = new EllipseGeometry(center, rx + frameWidth, ry + frameWidth);
                return (visible, expanded);
            }
            default:
                return (null, null);
        }
    }

    /// <summary>
    /// Рисует объект так же, как редактор (для самопроверки кодека).
    /// </summary>
    public static void DrawObject(DrawingContext dc, EditableObjectData data)
    {
        var brush = new SolidColorBrush(data.Color);
        brush.Freeze();
        var thickness = Math.Max(1, data.Thickness);

        switch (data.Kind)
        {
            case EditableObjectKind.Line:
            {
                var pen = new Pen(brush, thickness)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                dc.DrawLine(pen, data.Start, data.End);
                break;
            }
            case EditableObjectKind.Arrow:
            {
                var pts = ArrowGeometryPoints(data);
                if (pts.Head <= 0)
                    break;
                var pen = new Pen(brush, thickness)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                dc.DrawLine(pen, data.Start, pts.LineEnd);
                var triangle = TrianglePath(data.End, pts.P2, pts.P3);
                dc.DrawGeometry(brush, null, triangle);
                break;
            }
            case EditableObjectKind.Rectangle:
            {
                var inset = thickness / 2.0;
                var centerline = Inflate(data.Bounds, -inset);
                if (centerline.Width < 1 || centerline.Height < 1)
                    break;
                var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Miter };
                dc.DrawRectangle(null, pen, centerline);
                break;
            }
            case EditableObjectKind.Ellipse:
            {
                var r = data.Bounds;
                var center = new WpfPoint(r.X + r.Width / 2, r.Y + r.Height / 2);
                var rx = Math.Max(0.5, r.Width / 2 - thickness / 2);
                var ry = Math.Max(0.5, r.Height / 2 - thickness / 2);
                var pen = new Pen(brush, thickness);
                dc.DrawEllipse(null, pen, center, rx, ry);
                break;
            }
            case EditableObjectKind.Text:
            {
                PixelFont.DrawText(dc, data.Text, data.Bounds.X, data.Bounds.Y, data.FontSize, data.Color);
                break;
            }
            case EditableObjectKind.Number:
            {
                var r = data.Bounds;
                var size = Math.Min(r.Width, r.Height);
                var rect = new WpfRect(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
                var border = Math.Max(1.5, size * 0.05);
                var pen = new Pen(Brushes.White, border);
                pen.Freeze();
                var rx = Math.Max(1, size / 2 - border / 2);
                var center = new WpfPoint(rect.X + size / 2, rect.Y + size / 2);
                dc.DrawEllipse(brush, pen, center, rx, rx);
                PixelFont.DrawNumberText(dc, data.Text, rect, Colors.White);
                break;
            }
        }
    }

    // ================================================================ decoding

    public static string Diagnose(BitmapSource source)
    {
        try
        {
            using var bgr = ToBgrMat(source);
            using var gray = new Mat();
            Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
            var ctx = Analyze(gray, bgr, source.PixelWidth, source.PixelHeight, diagnose: true);
            return ctx.Diagnostic;
        }
        catch (Exception ex)
        {
            return "diagnose error: " + ex.Message;
        }
    }

    public static EditableDecodeResult? Decode(BitmapSource source)
    {
        try
        {
            using var bgr = ToBgrMat(source);
            using var gray = new Mat();
            Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);

            var ctx = Analyze(gray, bgr, source.PixelWidth, source.PixelHeight, diagnose: false);
            if (ctx.Objects.Count == 0)
                return null;

            using var mask = new Mat(gray.Rows, gray.Cols, MatType.CV_8UC1, Scalar.All(0));
            foreach (var obj in ctx.Objects)
            {
                DrawObjectMask(mask, obj);
            }

            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new CvSize(5, 5));
            Cv2.Dilate(mask, mask, kernel, iterations: 1);

            using var inpainted = new Mat();
            Cv2.Inpaint(bgr, mask, inpainted, 4, InpaintTypes.Telea);
            var baseImage = MatToBitmapSource(inpainted);

            return new EditableDecodeResult
            {
                BaseImage = baseImage,
                Objects = ctx.Objects,
                FrameCount = ctx.Objects.Count
            };
        }
        catch (Exception ex)
        {
            AppLog.Write("EditableFrame decode failed: " + ex);
            return null;
        }
    }

    private static Mat RenderRingMask(EditableObjectData data, int width, int height)
    {
        var mask = new Mat(height, width, MatType.CV_8UC1, Scalar.All(0));
        var frame = BuildFrame(data);
        if (frame?.RingGeometry == null)
            return mask;
        try
        {
            var bounds = frame.RingBounds;
            var x0 = Math.Max(0, (int)Math.Floor(bounds.X));
            var y0 = Math.Max(0, (int)Math.Floor(bounds.Y));
            var x1 = Math.Min(width, (int)Math.Ceiling(bounds.Right));
            var y1 = Math.Min(height, (int)Math.Ceiling(bounds.Bottom));
            var w = x1 - x0;
            var h = y1 - y0;
            if (w <= 0 || h <= 0)
                return mask;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new WpfRect(0, 0, w, h));
                dc.PushTransform(new TranslateTransform(-x0, -y0));
                dc.DrawGeometry(Brushes.White, null, frame.RingGeometry);
                dc.Pop();
            }

            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var stride = w * 4;
            var pixels = new byte[stride * h];
            bitmap.CopyPixels(pixels, stride, 0);
            var dataPtr = mask.Data;
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var idx = y * stride + x * 4;
                var lum = (pixels[idx] + pixels[idx + 1] + pixels[idx + 2]) / 3;
                if (lum > 30)
                    mask.Set<byte>(y0 + y, x0 + x, 255);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("RenderRingMask failed: " + ex.Message);
        }

        return mask;
    }

    private static void DrawObjectMask(Mat mask, EditableObjectData data)
    {
        var thickness = Math.Max(2, (int)Math.Ceiling(data.Thickness + 2));
        switch (data.Kind)
        {
            case EditableObjectKind.Line:
                Cv2.Line(mask, ToCvPoint(data.Start), ToCvPoint(data.End), Scalar.All(255), thickness + 1);
                break;
            case EditableObjectKind.Arrow:
            {
                var pts = ArrowGeometryPoints(data);
                if (pts.Head > 0)
                {
                    var lineThickness = (int)Math.Ceiling(data.Thickness) + 4;
                    Cv2.Line(mask, ToCvPoint(data.Start), ToCvPoint(pts.LineEnd), Scalar.All(255), lineThickness);
                    var poly = new[] { ToCvPoint(data.End), ToCvPoint(pts.P2), ToCvPoint(pts.P3) };
                    Cv2.FillPoly(mask, new[] { poly }, Scalar.All(255));
                    Cv2.Polylines(mask, new[] { poly }, true, Scalar.All(255), 3);
                }
                break;
            }
            case EditableObjectKind.Rectangle:
            {
                var r = ToCvRect(data.Bounds, mask.Cols, mask.Rows);
                Cv2.Rectangle(mask, r, Scalar.All(255), thickness + 1);
                break;
            }
            case EditableObjectKind.Ellipse:
            {
                var center = new CvPoint((int)Math.Round(data.Bounds.X + data.Bounds.Width / 2.0),
                    (int)Math.Round(data.Bounds.Y + data.Bounds.Height / 2.0));
                var axes = new CvSize(Math.Max(1, (int)Math.Round(data.Bounds.Width / 2.0)),
                    Math.Max(1, (int)Math.Round(data.Bounds.Height / 2.0)));
                Cv2.Ellipse(mask, center, axes, 0, 0, 360, Scalar.All(255), thickness + 1);
                break;
            }
            case EditableObjectKind.Number:
            {
                var center = new CvPoint((int)Math.Round(data.Bounds.X + data.Bounds.Width / 2.0),
                    (int)Math.Round(data.Bounds.Y + data.Bounds.Height / 2.0));
                var axes = new CvSize(Math.Max(1, (int)Math.Round(data.Bounds.Width / 2.0)),
                    Math.Max(1, (int)Math.Round(data.Bounds.Height / 2.0)));
                Cv2.Ellipse(mask, center, axes, 0, 0, 360, Scalar.All(255), -1);
                break;
            }
            case EditableObjectKind.Text:
            {
                var r = ToCvRect(data.Bounds, mask.Cols, mask.Rows);
                Cv2.Rectangle(mask, r, Scalar.All(255), -1);
                break;
            }
        }
    }

    private static CvRect ToCvRect(WpfRect rect, int width, int height)
    {
        var x = Math.Clamp((int)Math.Floor(rect.X), 0, Math.Max(0, width - 1));
        var y = Math.Clamp((int)Math.Floor(rect.Y), 0, Math.Max(0, height - 1));
        var r = Math.Clamp((int)Math.Ceiling(rect.Right), x + 1, width);
        var b = Math.Clamp((int)Math.Ceiling(rect.Bottom), y + 1, height);
        return new CvRect(x, y, r - x, b - y);
    }

    private static CvPoint ToCvPoint(WpfPoint point) =>
        new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    // ---------------------------------------------------------------- analyze

    private sealed class AnalysisContext
    {
        public List<EditableObjectData> Objects { get; } = new();
        public List<WpfRect> Occupied { get; } = new();
        public double? Scale { get; set; }
        public string Diagnostic { get; set; } = string.Empty;
    }

    private sealed class ColorMasks : IDisposable
    {
        public Mat[] Masks { get; }
        public byte[][] MaskBytes { get; }

        public ColorMasks(Mat[] masks, byte[][] maskBytes)
        {
            Masks = masks;
            MaskBytes = maskBytes;
        }

        public void Dispose()
        {
            foreach (var mask in Masks)
                mask.Dispose();
        }
    }

    private static byte[] ExtractBytes(Mat mat)
    {
        var rows = mat.Rows;
        var cols = mat.Cols;
        var channels = mat.Channels();
        var rowBytes = cols * channels;
        var result = new byte[rows * rowBytes];
        var step = (int)mat.Step();
        if (mat.IsContinuous())
        {
            Marshal.Copy(mat.Data, result, 0, result.Length);
            return result;
        }

        for (var y = 0; y < rows; y++)
            Marshal.Copy(IntPtr.Add(mat.Data, y * step), result, y * rowBytes, rowBytes);
        return result;
    }

    private static ColorMasks BuildColorMasks(byte[] bgrBytes, int width, int height)
    {
        var masks = new Mat[Palette.Length];
        var maskBytes = new byte[Palette.Length][];
        for (var i = 0; i < masks.Length; i++)
        {
            masks[i] = new Mat(height, width, MatType.CV_8UC1, Scalar.All(0));
            maskBytes[i] = new byte[width * height];
        }

        var thresholds = new int[Palette.Length];
        for (var i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = i == 1 ? 8 : i == 8 ? 30 : 70;
        }

        var total = width * height;
        for (var p = 0; p < total; p++)
        {
            int b = bgrBytes[p * 3];
            int g = bgrBytes[p * 3 + 1];
            int r = bgrBytes[p * 3 + 2];
            var best = -1;
            var bestDist = int.MaxValue;
            for (var c = 0; c < PaletteBgr.Length; c++)
            {
                int db = b - PaletteBgr[c][0];
                int dg = g - PaletteBgr[c][1];
                int dr = r - PaletteBgr[c][2];
                var dist = db * db + dg * dg + dr * dr;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = c;
                }
            }

            if (best < 0)
                continue;
            var threshold = thresholds[best];
            if (bestDist > threshold * threshold)
                continue;
            maskBytes[best][p] = 255;
            masks[best].Set<byte>(p / width, p % width, 255);
        }

        return new ColorMasks(masks, maskBytes);
    }

    private static Mat BuildLooseMask(byte[] bgrBytes, int width, int height, int colorIndex, int threshold)
    {
        var mask = new Mat(height, width, MatType.CV_8UC1, Scalar.All(0));
        var target = PaletteBgr[colorIndex];
        var thr2 = threshold * threshold;
        var total = width * height;
        for (var p = 0; p < total; p++)
        {
            int db = bgrBytes[p * 3] - target[0];
            int dg = bgrBytes[p * 3 + 1] - target[1];
            int dr = bgrBytes[p * 3 + 2] - target[2];
            if (db * db + dg * dg + dr * dr <= thr2)
                mask.Set<byte>(p / width, p % width, 255);
        }

        return mask;
    }

    private static WpfColor ResolveColor(byte[] bgrBytes, int width, ComponentData comp, int fallbackIndex)
    {
        if (comp.Pixels.Count == 0)
            return Palette[fallbackIndex];
        var counts = new int[Palette.Length];
        double sr = 0, sg = 0, sb = 0;
        foreach (var p in comp.Pixels)
        {
            var idx = (p.Y * width + p.X) * 3;
            int b = bgrBytes[idx];
            int g = bgrBytes[idx + 1];
            int r = bgrBytes[idx + 2];
            sb += b;
            sg += g;
            sr += r;

            var best = -1;
            var bestDist = int.MaxValue;
            for (var i = 0; i < Palette.Length; i++)
            {
                var c = Palette[i];
                var dr = r - c.R;
                var dg = g - c.G;
                var db = b - c.B;
                var dist = dr * dr + dg * dg + db * db;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = i;
                }
            }

            if (best >= 0 && bestDist <= 55 * 55)
                counts[best]++;
        }

        var bestIndex = -1;
        var bestCount = 0;
        for (var i = 0; i < counts.Length; i++)
        {
            if (counts[i] > bestCount)
            {
                bestCount = counts[i];
                bestIndex = i;
            }
        }

        if (bestIndex >= 0)
            return Palette[bestIndex];

        var n = comp.Pixels.Count;
        var pr = (int)Math.Round(sr / n);
        var pg = (int)Math.Round(sg / n);
        var pb = (int)Math.Round(sb / n);
        var index = fallbackIndex;
        var minDist = int.MaxValue;
        for (var i = 0; i < Palette.Length; i++)
        {
            var c = Palette[i];
            var dr = pr - c.R;
            var dg = pg - c.G;
            var db = pb - c.B;
            var dist = dr * dr + dg * dg + db * db;
            if (dist < minDist)
            {
                minDist = dist;
                index = i;
            }
        }

        return Palette[index];
    }

    private sealed class ShapeComponent
    {
        public EditableObjectKind? Kind { get; set; }
        public EditableObjectData? Data { get; set; }
        public double Module { get; set; }
    }

    private static AnalysisContext Analyze(Mat gray, Mat bgr, int width, int height, bool diagnose)
    {
        var ctx = new AnalysisContext();
        var diag = new System.Text.StringBuilder();
        using var bgrClone = bgr.Clone();
        var bgrBytes = ExtractBytes(bgrClone);
        var grayBytes = ExtractBytes(gray);
        using var colorMasks = BuildColorMasks(bgrBytes, width, height);

        bool InsideOccupied(int bx, int by, int bw, int bh)
        {
            var ccx = bx + bw / 2.0;
            var ccy = by + bh / 2.0;
            return ctx.Occupied.Any(r => r.Contains(ccx, ccy));
        }

        // Pass 1: номера (заполненный круг с пиксельной цифрой).
        foreach (var colorIndex in ColorOrder)
        {
            if (colorIndex is 1 or 8)
                continue;
            var strictMask = colorMasks.Masks[colorIndex];
            Mat? looseMask = null;
            Mat? dilated = null;
            var workMask = strictMask;
            var connectivity = colorIndex == 1 ? PixelConnectivity.Connectivity4 : PixelConnectivity.Connectivity8;
            if (colorIndex != 1 && colorIndex != 8)
            {
                looseMask = BuildLooseMask(bgrBytes, width, height, colorIndex,
                    colorIndex == 2 ? 95 : 125);
                dilated = new Mat();
                using var dilateKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new CvSize(3, 3));
                Cv2.Dilate(looseMask, dilated, dilateKernel, iterations: 1);
                workMask = dilated;
                connectivity = PixelConnectivity.Connectivity8;
            }

            var labels = new Mat();
            var stats = new Mat();
            var centroids = new Mat();
            var count = Cv2.ConnectedComponentsWithStats(workMask, labels, stats, centroids, connectivity);
            using (labels)
            using (stats)
            using (centroids)
            {
                for (var label = 1; label < count; label++)
                {
                    var bx = stats.At<int>(label, 0);
                    var by = stats.At<int>(label, 1);
                    var bw = stats.At<int>(label, 2);
                    var bh = stats.At<int>(label, 3);
                    var area = stats.At<int>(label, 4);
                    if (area < 20 || bw <= 3 || bh <= 3 || (long)area > (long)width * height * 0.45)
                        continue;
                    if (InsideOccupied(bx, by, bw, bh))
                        continue;

                    var numComp = BuildComponent(labels, looseMask ?? strictMask, label, bx, by, bw, bh);
                    if (numComp.Pixels.Count < 20)
                        continue;
                    var numStrict = looseMask != null
                        ? BuildComponent(labels, strictMask, label, bx, by, bw, bh)
                        : numComp;
                    if (numStrict.Pixels.Count < Math.Max(8, numComp.Pixels.Count * 0.12))
                        continue;
                    var numW = numComp.MaxX - numComp.MinX + 1;
                    var numH = numComp.MaxY - numComp.MinY + 1;
                    var aspect = numW / (double)Math.Max(1, numH);
                    var fill = numComp.Pixels.Count / (double)Math.Max(1, numW * numH);
                    if (aspect is <= 0.7 or >= 1.4 || fill <= 0.42 || numComp.MaxDist <= 5.5)
                        continue;
                    if (CountOccupiedCorners(numComp, numW, numH) > 1 || !IsRoundComponent(numComp))
                        continue;

                    var color = ResolveColor(bgrBytes, width, numStrict, colorIndex);
                    var number = DecodeNumber(numComp, color, numW, numH, 3.0, bgrBytes, grayBytes,
                        width, height);
                    if (number == null)
                        continue;
                    ctx.Objects.Add(number);
                    ctx.Occupied.Add(Inflate(number.Bounds, Math.Max(6, number.Bounds.Width * 0.12)));
                }
            }

            dilated?.Dispose();
            looseMask?.Dispose();
        }

        // Pass 2: текст пиксельным шрифтом.
        foreach (var colorIndex in ColorOrder)
        {
            var mask = colorMasks.Masks[colorIndex];
            var labels = new Mat();
            var stats = new Mat();
            var centroids = new Mat();
            var connectivity = colorIndex == 1 ? PixelConnectivity.Connectivity4 : PixelConnectivity.Connectivity8;
            var count = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids, connectivity);
            using (labels)
            using (stats)
            using (centroids)
            {
                var anchors = new List<(int Label, int X, int Y, int W, int H, int Area)>();
                for (var label = 1; label < count; label++)
                {
                    var bx = stats.At<int>(label, 0);
                    var by = stats.At<int>(label, 1);
                    var bw = stats.At<int>(label, 2);
                    var bh = stats.At<int>(label, 3);
                    var area = stats.At<int>(label, 4);
                    if (area < 2 || bw < 1 || bh < 1 || area > width * height * 0.1)
                        continue;
                    if (InsideOccupied(bx, by, bw, bh))
                        continue;
                    anchors.Add((label, bx, by, bw, bh, area));
                }

                anchors.Sort((a, b) => b.Area.CompareTo(a.Area));
                var tried = 0;
                foreach (var anchor in anchors)
                {
                    if (tried >= 80)
                        break;
                    if (InsideOccupied(anchor.X, anchor.Y, anchor.W, anchor.H))
                        continue;
                    tried++;
                    var text = TryDecodeText(colorMasks.MaskBytes[colorIndex], bgrBytes, width, height,
                        anchor.X, anchor.Y, anchor.W, anchor.H, colorIndex, null);
                    if (text == null || !IsPlausibleText(text))
                        continue;
                    ctx.Objects.Add(text);
                    ctx.Occupied.Add(Inflate(text.Bounds, 6));
                }
            }
        }

        // Pass 3: геометрические фигуры, линии и стрелки.
        foreach (var colorIndex in ColorOrder)
        {
            if (colorIndex is 1 or 8)
                continue;
            var strictMask = colorMasks.Masks[colorIndex];
            Mat? looseMask = null;
            Mat? dilated = null;
            var workMask = strictMask;
            var connectivity = colorIndex == 1 ? PixelConnectivity.Connectivity4 : PixelConnectivity.Connectivity8;
            if (colorIndex != 1 && colorIndex != 8)
            {
                looseMask = BuildLooseMask(bgrBytes, width, height, colorIndex,
                    colorIndex == 2 ? 95 : 125);
                dilated = new Mat();
                using var dilateKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new CvSize(3, 3));
                Cv2.Dilate(looseMask, dilated, dilateKernel, iterations: 1);
                workMask = dilated;
                connectivity = PixelConnectivity.Connectivity8;
            }

            var labels = new Mat();
            var stats = new Mat();
            var centroids = new Mat();
            var count = Cv2.ConnectedComponentsWithStats(workMask, labels, stats, centroids, connectivity);
            using (labels)
            using (stats)
            using (centroids)
            {
                for (var label = 1; label < count; label++)
                {
                    var bx = stats.At<int>(label, 0);
                    var by = stats.At<int>(label, 1);
                    var bw = stats.At<int>(label, 2);
                    var bh = stats.At<int>(label, 3);
                    var area = stats.At<int>(label, 4);
                    if (area < 6 || bw <= 2 || bh <= 2 || (long)area > (long)width * height * 0.45)
                        continue;
                    if ((bx <= 1 || by <= 1 || bx + bw >= width - 1 || by + bh >= height - 1) &&
                        area > 4000)
                        continue;
                    if (InsideOccupied(bx, by, bw, bh))
                        continue;

                    var comp = BuildComponent(labels, strictMask, label, bx, by, bw, bh);
                    if (comp.Pixels.Count < 6)
                        continue;
                    var compLoose = looseMask != null
                        ? BuildComponent(labels, looseMask, label, bx, by, bw, bh)
                        : null;
                    if (compLoose != null && compLoose.Pixels.Count > 20 &&
                        comp.Pixels.Count < compLoose.Pixels.Count * 0.03)
                        continue;
                    var dummyRing = new RingInfo { Scale = 3.0 };
                    var result = ReconstructShape(comp, compLoose, dummyRing, colorIndex, bgrBytes,
                        grayBytes, width, height, colorMasks.MaskBytes);
                    if (result?.Data == null)
                        continue;
                    if (!IsPlausibleShape(result.Data, 3.0))
                        continue;
                    var bounds = result.Data.Bounds;
                    if (ctx.Occupied.Any(r => r.Contains(bounds.X + bounds.Width / 2.0,
                            bounds.Y + bounds.Height / 2.0)))
                        continue;
                    ctx.Objects.Add(result.Data);
                    ctx.Occupied.Add(Inflate(bounds, 4));
                }
            }

            dilated?.Dispose();
            looseMask?.Dispose();
        }

        // Убираем дубли/фрагменты одного и того же текстового блока.
        var textObjects = ctx.Objects.Where(o => o.Kind == EditableObjectKind.Text)
            .OrderByDescending(o => o.Bounds.Width * o.Bounds.Height).ToList();
        for (var i = textObjects.Count - 1; i >= 0; i--)
        {
            var smaller = textObjects[i];
            var area = smaller.Bounds.Width * smaller.Bounds.Height;
            for (var j = 0; j < i; j++)
            {
                var bigger = textObjects[j];
                var inter = WpfRect.Intersect(smaller.Bounds, bigger.Bounds);
                var interArea = inter.IsEmpty ? 0 : inter.Width * inter.Height;
                if (interArea >= area * 0.55)
                {
                    ctx.Objects.Remove(smaller);
                    break;
                }
            }
        }

        var textBlocks = ctx.Objects.Where(o => o.Kind == EditableObjectKind.Text)
            .Select(o => o.Bounds).ToList();
        if (textBlocks.Count > 0)
        {
            ctx.Objects.RemoveAll(o => o.Kind == EditableObjectKind.Number &&
                                       textBlocks.Any(t =>
                                           t.Contains(o.Bounds.X + o.Bounds.Width / 2.0,
                                               o.Bounds.Y + o.Bounds.Height / 2.0) &&
                                           t.Width * t.Height > o.Bounds.Width * o.Bounds.Height * 1.5));
        }

        if (diagnose)
            diag.Append($"objects={ctx.Objects.Count}");
        ctx.Diagnostic = diag.ToString();
        return ctx;
    }

    // ---------------------------------------------------------------- ring verification

    private sealed class RingInfo
    {
        public double Scale { get; set; }
        public double PhaseX { get; set; }
        public double PhaseY { get; set; }
        public double Score { get; set; }
        public double Purity { get; set; }
    }

    private static sbyte FrameSign(byte[] bgr, int pixelIndex)
    {
        var idx = pixelIndex * 3;
        int b = bgr[idx];
        int g = bgr[idx + 1];
        int r = bgr[idx + 2];
        var avg = (b + g + r) / 3;
        var max = Math.Max(b, Math.Max(g, r));
        var min = Math.Min(b, Math.Min(g, r));
        var spread = max - min;
        if (avg < 95 && spread < 90)
            return -1;
        if (avg > 150 && spread < 45)
            return 1;
        return 0;
    }

    private static RingInfo? VerifyRing(byte[] bgrBytes, int width, int height, Mat labels, Mat groupMask,
        int label, int bx, int by, int bw, int bh)
    {
        const int pad = 12;
        var x0 = Math.Max(0, bx - pad);
        var y0 = Math.Max(0, by - pad);
        var x1 = Math.Min(width, bx + bw + pad);
        var y1 = Math.Min(height, by + bh + pad);
        var roiW = x1 - x0;
        var roiH = y1 - y0;
        if (roiW <= 0 || roiH <= 0)
            return null;

        using var compMask = new Mat(roiH, roiW, MatType.CV_8UC1, Scalar.All(0));
        using var roiLabels = new Mat(labels, new CvRect(x0, y0, roiW, roiH));
        var labelBytes = new byte[roiW * roiH * 4];
        var labelsContinuous = roiLabels.IsContinuous() ? roiLabels : roiLabels.Clone();
        Marshal.Copy(labelsContinuous.Data, labelBytes, 0, labelBytes.Length);
        if (!ReferenceEquals(labelsContinuous, roiLabels))
            labelsContinuous.Dispose();
        using var roiStrict = new Mat(groupMask, new CvRect(x0, y0, roiW, roiH));
        var strictBytesRoi = ExtractBytes(roiStrict);

        var compBytes = new byte[roiW * roiH];
        for (var y = 0; y < roiH; y++)
        for (var x = 0; x < roiW; x++)
        {
            var idx = y * roiW + x;
            var value = BitConverter.ToInt32(labelBytes, idx * 4);
            if (value == label && strictBytesRoi[idx] != 0)
            {
                compBytes[idx] = 255;
                compMask.Set<byte>(y, x, 255);
            }
        }

        using var normalFilled = new Mat(roiH, roiW, MatType.CV_8UC1, Scalar.All(0));
        using (var closedMask = new Mat())
        using (var closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new CvSize(3, 3)))
        {
            Cv2.MorphologyEx(compMask, closedMask, MorphTypes.Close, closeKernel);
            Cv2.FindContours(closedMask, out CvPoint[][] compContours, out _,
                RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            if (compContours.Length > 0)
                Cv2.DrawContours(normalFilled, compContours, -1, Scalar.All(255), -1);
        }

        using var hullFilled = new Mat(roiH, roiW, MatType.CV_8UC1, Scalar.All(0));
        var localPoints = new List<CvPoint>();
        for (var y = 0; y < roiH; y++)
        for (var x = 0; x < roiW; x++)
        {
            if (compBytes[y * roiW + x] != 0)
                localPoints.Add(new CvPoint(x, y));
        }

        if (localPoints.Count >= 3)
        {
            var pointsArr = localPoints.ToArray();
            var hull = Cv2.ConvexHull(pointsArr);
            if (hull.Length >= 3)
                Cv2.FillPoly(hullFilled, new[] { hull }, Scalar.All(255));
        }

        var normalArea = Cv2.CountNonZero(normalFilled);
        var hullArea = Cv2.CountNonZero(hullFilled);
        var compPixels = compBytes.Count(b => b != 0);
        var useHull = hullArea > 0 && normalArea < hullArea * 0.65 &&
                      hullArea - compPixels > 0.25 * roiW * roiH;
        using var filled = useHull ? hullFilled.Clone() : normalFilled.Clone();

        using var inv = new Mat();
        Cv2.BitwiseNot(filled, inv);
        using var dist = new Mat();
        Cv2.DistanceTransform(inv, dist, DistanceTypes.L2, DistanceTransformMasks.Mask3);

        var distBytes = ExtractFloatBytes(dist);

        var samples = new List<(double X, double Y, double Dist, sbyte Sign)>();
        var maxDist = 10.0;
        for (var y = 0; y < roiH; y++)
        for (var x = 0; x < roiW; x++)
        {
            var idx = y * roiW + x;
            if (compBytes[idx] != 0)
                continue;
            var d = distBytes[idx];
            if (d > maxDist || d <= 0.2)
                continue;
            var gx = x0 + x;
            var gy = y0 + y;
            var sign = FrameSign(bgrBytes, gy * width + gx);
            samples.Add((gx + 0.5, gy + 0.5, d, sign));
        }

        if (samples.Count < 30)
            return null;

        var coarseScales = new List<double>();
        for (var s = 1.5; s <= 5.61; s += 0.05)
            coarseScales.Add(Math.Round(s, 3));

        var centerX = bx + bw / 2.0;
        var centerY = by + bh / 2.0;

        RingInfo? TryWithOffset(double minOffset)
        {
            var best = EvaluateScales(samples, coarseScales, 8, null, minOffset);
            if (best == null)
                return null;
            var refined = new List<double>();
            for (var s = best.Scale - 0.16; s <= best.Scale + 0.161; s += 0.01)
                if (s >= 1.3)
                    refined.Add(s);
            var fine = EvaluateScales(samples, refined, 12, best, minOffset);
            if (fine == null)
                return null;
            var micro = new List<double>();
            for (var s = fine.Scale - 0.03; s <= fine.Scale + 0.031; s += 0.003)
                if (s >= 1.3)
                    micro.Add(s);
            var microResult = EvaluateScales(samples, micro, 12, fine, minOffset);
            if (microResult != null && microResult.Score > fine.Score)
                fine = microResult;
            return fine;
        }

        var result = TryWithOffset(0);
        var acceptScore = result == null ? 2.0 : result.Scale < 1.85 ? 0.42 : result.Scale < 2.1 ? 0.60 : 0.72;
        if (result == null || result.Score < acceptScore || result.Purity < 0.35 ||
            !HasDirectionalCoverage(samples, result, 0, centerX, centerY))
        {
            var compArea = compBytes.Count(b => b != 0);
            var fill = compArea / (double)Math.Max(1, bw * bh);
            var aspect = bw / (double)Math.Max(1, bh);
            if (fill > 0.45 && aspect is > 0.7 and < 1.4)
            {
                var borderOffset = Math.Max(0, 0.05 * Math.Max(bw, bh) + 0.2);
                var numberResult = TryWithOffset(borderOffset);
                if (numberResult != null)
                {
                    var numberAccept = numberResult.Scale < 1.85 ? 0.35 : 0.50;
                    if (numberResult.Score >= numberAccept && numberResult.Purity >= 0.35 &&
                        HasDirectionalCoverage(samples, numberResult, borderOffset, centerX, centerY))
                        return numberResult;
                }
            }

            return null;
        }

        return result;
    }

    private static bool HasDirectionalCoverage(List<(double X, double Y, double Dist, sbyte Sign)> samples,
        RingInfo info, double minOffset, double centerX, double centerY)
    {
        var s = info.Scale;
        var limit = minOffset + 1.12 * s + 0.25;
        var minLimit = minOffset + 0.2;
        var sums = new double[4];
        var counts = new int[4];
        foreach (var sample in samples)
        {
            if (sample.Dist <= minLimit || sample.Dist > limit || sample.Sign == 0)
                continue;
            var quadrant = (sample.X >= centerX ? 1 : 0) + (sample.Y >= centerY ? 2 : 0);
            var cx = (int)Math.Floor((sample.X + info.PhaseX) / s);
            var cy = (int)Math.Floor((sample.Y + info.PhaseY) / s);
            var pattern = ((cx + cy) & 1) == 0 ? -1 : 1;
            sums[quadrant] += sample.Sign * pattern;
            counts[quadrant]++;
        }

        var goodQuadrants = 0;
        for (var q = 0; q < 4; q++)
        {
            var score = counts[q] > 0 ? sums[q] / counts[q] : 0;
            if (counts[q] >= 2 && score >= 0.35)
                goodQuadrants++;
        }

        return goodQuadrants >= 3;
    }

    private static float[] ExtractFloatBytes(Mat mat)
    {
        var rows = mat.Rows;
        var cols = mat.Cols;
        var result = new float[rows * cols];
        var step = (int)mat.Step();
        for (var y = 0; y < rows; y++)
        {
            Marshal.Copy(IntPtr.Add(mat.Data, y * step), result, y * cols, cols);
        }

        return result;
    }

    private static RingInfo? EvaluateScales(List<(double X, double Y, double Dist, sbyte Sign)> allSamples,
        List<double> scales, int phaseSteps, RingInfo? near, double minOffset)
    {
        RingInfo? best = null;
        foreach (var s in scales)
        {
            var minLimit = minOffset + 0.2;
            var limit = minOffset + 1.12 * s + 0.25;
            var total = 0;
            var pure = 0;
            var dark = 0;
            var points = new List<(double X, double Y, sbyte Sign)>();
            foreach (var sample in allSamples)
            {
                if (sample.Dist > limit || sample.Dist <= minLimit)
                    continue;
                total++;
                if (sample.Sign == 0)
                    continue;
                pure++;
                if (sample.Sign < 0)
                    dark++;
                points.Add((sample.X, sample.Y, sample.Sign));
            }

            if (points.Count < 16 || total == 0)
                continue;
            var purity = pure / (double)total;
            var darkFraction = dark / (double)pure;
            if (purity < 0.40 || darkFraction < 0.10 || darkFraction > 0.90)
                continue;

            // Прореживаем точки для скорости.
            var step = Math.Max(1, points.Count / 90);
            var subset = new List<(double X, double Y, sbyte Sign)>();
            for (var i = 0; i < points.Count; i += step)
                subset.Add(points[i]);

            var period = 2 * s;
            double px0, px1, py0, py1;
            if (near == null)
            {
                px0 = 0;
                py0 = 0;
                px1 = 0;
                py1 = 0;
            }
            else
            {
                px0 = near.PhaseX - s * 0.35;
                px1 = near.PhaseX + s * 0.35;
                py0 = near.PhaseY - s * 0.35;
                py1 = near.PhaseY + s * 0.35;
            }

            double bestScore = -2;
            double bestPx = 0, bestPy = 0;
            if (near != null)
            {
                for (var ix = 0; ix <= 6; ix++)
                {
                    var px = px0 + (px1 - px0) * ix / 6.0;
                    for (var iy = 0; iy <= 6; iy++)
                    {
                        var py = py0 + (py1 - py0) * iy / 6.0;
                        var score = ScorePhase(subset, s, px, py);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestPx = px;
                            bestPy = py;
                        }
                    }
                }
            }
            else
            {
                for (var ix = 0; ix < phaseSteps; ix++)
                {
                    var px = period * ix / phaseSteps;
                    for (var iy = 0; iy < phaseSteps; iy++)
                    {
                        var py = period * iy / phaseSteps;
                        var score = ScorePhase(subset, s, px, py);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestPx = px;
                            bestPy = py;
                        }
                    }
                }
            }

            if (best == null || bestScore > best.Score)
            {
                best = new RingInfo
                {
                    Scale = s,
                    PhaseX = bestPx,
                    PhaseY = bestPy,
                    Score = bestScore,
                    Purity = purity
                };
            }
        }

        return best;
    }

    private static double ScorePhase(List<(double X, double Y, sbyte Sign)> points, double s, double px, double py)
    {
        var sum = 0.0;
        foreach (var p in points)
        {
            var cx = (int)Math.Floor((p.X + px) / s);
            var cy = (int)Math.Floor((p.Y + py) / s);
            var pattern = ((cx + cy) & 1) == 0 ? -1 : 1;
            sum += p.Sign * pattern;
        }

        return sum / points.Count;
    }

    // ---------------------------------------------------------------- shape reconstruction

    private sealed class ComponentData
    {
        public int X0 { get; init; }
        public int Y0 { get; init; }
        public int W { get; init; }
        public int H { get; init; }
        public List<(int X, int Y)> Pixels { get; init; } = new();
        public List<float> PixelDistances { get; init; } = new();
        public int MinX { get; set; }
        public int MinY { get; set; }
        public int MaxX { get; set; }
        public int MaxY { get; set; }
        public double MaxDist { get; set; }
        public bool HasHole { get; set; }
    }

    private static bool IsPlausibleShape(EditableObjectData data, double module)
    {
        switch (data.Kind)
        {
            case EditableObjectKind.Line:
            case EditableObjectKind.Arrow:
                return (data.End - data.Start).Length >= Math.Max(28, module * 7.0);
            case EditableObjectKind.Rectangle:
            case EditableObjectKind.Ellipse:
                return data.Bounds.Width >= Math.Max(16, module * 1.8) &&
                       data.Bounds.Height >= Math.Max(16, module * 1.8);
            case EditableObjectKind.Number:
                return data.Bounds.Width >= Math.Max(14, module * 3.0) &&
                       data.Bounds.Height >= Math.Max(14, module * 3.0);
            default:
                return true;
        }
    }

    private static ComponentData BuildComponent(Mat labels, Mat strictMask, int label,
        int bx, int by, int bw, int bh)
    {
        var x0 = bx;
        var y0 = by;
        var w = bw;
        var h = bh;
        using var roi = new Mat(labels, new CvRect(x0, y0, w, h));
        var continuous = roi.IsContinuous() ? roi : roi.Clone();
        var bytes = new byte[w * h * 4];
        Marshal.Copy(continuous.Data, bytes, 0, bytes.Length);
        if (!ReferenceEquals(continuous, roi))
            continuous.Dispose();
        using var strictRoi = new Mat(strictMask, new CvRect(x0, y0, w, h));
        var strictBytes = ExtractBytes(strictRoi);

        var comp = new ComponentData
        {
            X0 = x0,
            Y0 = y0,
            W = w,
            H = h,
            MinX = int.MaxValue,
            MinY = int.MaxValue,
            MaxX = int.MinValue,
            MaxY = int.MinValue
        };

        using var mask = new Mat(h, w, MatType.CV_8UC1, Scalar.All(0));
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var idx = y * w + x;
            var value = BitConverter.ToInt32(bytes, idx * 4);
            if (value != label || strictBytes[idx] == 0)
                continue;
            var gx = x0 + x;
            var gy = y0 + y;
            comp.Pixels.Add((gx, gy));
            if (gx < comp.MinX) comp.MinX = gx;
            if (gy < comp.MinY) comp.MinY = gy;
            if (gx > comp.MaxX) comp.MaxX = gx;
            if (gy > comp.MaxY) comp.MaxY = gy;
            mask.Set<byte>(y, x, 255);
        }

        if (comp.Pixels.Count == 0)
            return comp;

        using (var padded = new Mat(h + 4, w + 4, MatType.CV_8UC1, Scalar.All(0)))
        {
            foreach (var p in comp.Pixels)
                padded.Set<byte>(p.Y - y0 + 2, p.X - x0 + 2, 255);
            using var dist = new Mat();
            Cv2.DistanceTransform(padded, dist, DistanceTypes.L2, DistanceTransformMasks.Mask3);
            var pw = w + 4;
            var singles = ExtractFloatBytes(dist);
            var max = 0.0;
            foreach (var v in singles)
            {
                if (v > max)
                    max = v;
            }

            comp.MaxDist = max;
            foreach (var p in comp.Pixels)
            {
                var idx = (p.Y - y0 + 2) * pw + (p.X - x0 + 2);
                comp.PixelDistances.Add(idx >= 0 && idx < singles.Length ? singles[idx] : 0f);
            }
        }

        try
        {
            var local = comp.Pixels.Select(p => new CvPoint(p.X - x0, p.Y - y0)).ToArray();
            var hull = Cv2.ConvexHull(local);
            var hullArea = Math.Abs(Cv2.ContourArea(hull));
            var holeArea = Math.Max(0, hullArea - comp.Pixels.Count);
            comp.HasHole = holeArea > Math.Max(30, 0.15 * w * h);
        }
        catch
        {
            comp.HasHole = false;
        }

        return comp;
    }

    private static (double Cx, double Cy, double Ux, double Uy, double MinU, double MaxU, double MaxAbsV)
        Pca(ComponentData comp)
    {
        double sx = 0, sy = 0;
        foreach (var p in comp.Pixels)
        {
            sx += p.X + 0.5;
            sy += p.Y + 0.5;
        }

        var n = comp.Pixels.Count;
        var cx = sx / n;
        var cy = sy / n;
        double xx = 0, xy = 0, yy = 0;
        foreach (var p in comp.Pixels)
        {
            var dx = p.X + 0.5 - cx;
            var dy = p.Y + 0.5 - cy;
            xx += dx * dx;
            xy += dx * dy;
            yy += dy * dy;
        }

        var angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
        var ux = Math.Cos(angle);
        var uy = Math.Sin(angle);
        var vx = -uy;
        var vy = ux;
        double minU = double.MaxValue, maxU = double.MinValue, maxAbsV = 0;
        foreach (var p in comp.Pixels)
        {
            var dx = p.X + 0.5 - cx;
            var dy = p.Y + 0.5 - cy;
            var u = dx * ux + dy * uy;
            var v = dx * vx + dy * vy;
            if (u < minU) minU = u;
            if (u > maxU) maxU = u;
            if (Math.Abs(v) > maxAbsV) maxAbsV = Math.Abs(v);
        }

        return (cx, cy, ux, uy, minU, maxU, maxAbsV);
    }

    private static ShapeComponent? ReconstructShape(ComponentData comp, ComponentData? compLoose,
        RingInfo ring, int colorIndex, byte[] bgrBytes, byte[] grayBytes, int width, int height,
        byte[][] maskBytes)
    {
        if (comp.Pixels.Count == 0)
            return null;

        var colorSource = comp.Pixels.Count >= 12 || compLoose == null ? comp : compLoose;
        var color = ResolveColor(bgrBytes, width, colorSource, colorIndex);
        var s = ring.Scale;
        var area = comp.Pixels.Count;
        var bboxW = comp.MaxX - comp.MinX + 1;
        var bboxH = comp.MaxY - comp.MinY + 1;
        var fillRatio = area / (double)(bboxW * bboxH);
        var pca = Pca(comp);

        // Номер: заполненный круг (с выколотыми белыми цифрами).
        var numComp = compLoose != null && compLoose.Pixels.Count > comp.Pixels.Count ? compLoose : comp;
        var numW = numComp.MaxX - numComp.MinX + 1;
        var numH = numComp.MaxY - numComp.MinY + 1;
        var aspect = numW / (double)Math.Max(1, numH);
        var numFill = numComp.Pixels.Count / (double)Math.Max(1, numW * numH);
        if (aspect is > 0.7 and < 1.4 && numFill > 0.42 &&
            numComp.MaxDist > Math.Max(5.5, s * 2.2) &&
            CountOccupiedCorners(numComp, numW, numH) <= 1 && IsRoundComponent(numComp))
        {
            var number = DecodeNumber(numComp, color, numW, numH, s, bgrBytes, grayBytes, width, height);
            if (number != null)
                return new ShapeComponent { Kind = EditableObjectKind.Number, Data = number, Module = s };
        }

        if (comp.HasHole)
        {
            // Замкнутая фигура: прямоугольник или эллипс.
            var cornerOccupied = CountOccupiedCorners(comp, bboxW, bboxH);
            if (cornerOccupied >= 3)
            {
                var rectThickness = EstimateRectThickness(comp);
                var bounds = new WpfRect(comp.MinX, comp.MinY, bboxW, bboxH);
                var data = new EditableObjectData
                {
                    Kind = EditableObjectKind.Rectangle,
                    Color = color,
                    Thickness = rectThickness,
                    Bounds = bounds
                };
                return new ShapeComponent { Kind = EditableObjectKind.Rectangle, Data = data, Module = s };
            }
            else
            {
                var ellipseThickness = EstimateEllipseThickness(comp);
                var bounds = new WpfRect(comp.MinX, comp.MinY, bboxW, bboxH);
                var data = new EditableObjectData
                {
                    Kind = EditableObjectKind.Ellipse,
                    Color = color,
                    Thickness = ellipseThickness,
                    Bounds = bounds
                };
                return new ShapeComponent { Kind = EditableObjectKind.Ellipse, Data = data, Module = s };
            }
        }

        // Линия или стрелка: вытянутый объект.
        var geomComp = compLoose != null && compLoose.Pixels.Count > comp.Pixels.Count ? compLoose : comp;
        if (!ReferenceEquals(geomComp, comp))
            pca = Pca(geomComp);
        var length = pca.MaxU - pca.MinU;
        if (length < 4)
            return null;

        var vx = -pca.Uy;
        var vy = pca.Ux;
        var cx0 = pca.Cx;
        var cy0 = pca.Cy;

        var bins = Math.Max(4, (int)Math.Ceiling(length));
        var minBin = new double[bins];
        var maxBin = new double[bins];
        for (var i = 0; i < bins; i++)
        {
            minBin[i] = double.MaxValue;
            maxBin[i] = double.MinValue;
        }

        foreach (var p in geomComp.Pixels)
        {
            var dx = p.X + 0.5 - cx0;
            var dy = p.Y + 0.5 - cy0;
            var u = dx * pca.Ux + dy * pca.Uy;
            var v = dx * vx + dy * vy;
            var bin = Math.Clamp((int)Math.Floor((u - pca.MinU) / length * bins), 0, bins - 1);
            if (v < minBin[bin]) minBin[bin] = v;
            if (v > maxBin[bin]) maxBin[bin] = v;
        }

        var widths = new double[bins];
        for (var i = 0; i < bins; i++)
            widths[i] = maxBin[i] >= minBin[i] ? maxBin[i] - minBin[i] + 1 : 0;

        var half = bins / 2;
        double maxFirst = 0, maxSecond = 0;
        var firstWidths = new List<double>();
        var secondWidths = new List<double>();
        for (var i = 0; i < bins; i++)
        {
            if (widths[i] <= 0)
                continue;
            if (i < half)
            {
                maxFirst = Math.Max(maxFirst, widths[i]);
                firstWidths.Add(widths[i]);
            }
            else
            {
                maxSecond = Math.Max(maxSecond, widths[i]);
                secondWidths.Add(widths[i]);
            }
        }

        double Median(List<double> values)
        {
            if (values.Count == 0)
                return 1;
            values.Sort();
            return values[values.Count / 2];
        }

        var isArrow = Math.Max(maxFirst, maxSecond) > Math.Max(Median(firstWidths), Median(secondWidths)) * 1.9 + 1.5;
        var tailWidths = maxSecond > maxFirst ? firstWidths : secondWidths;
        var thickness = Math.Max(1, Math.Round(Median(tailWidths)));
        // Реальная толщина аннотации ограничена слайдером (1–12) с запасом на масштаб.
        if (thickness > 24)
            return null;
        var headEndPositive = maxSecond > maxFirst;

        if (!isArrow)
        {
            var cap = thickness / 2.0;
            var start = new WpfPoint(
                cx0 + pca.Ux * (pca.MinU + cap),
                cy0 + pca.Uy * (pca.MinU + cap));
            var end = new WpfPoint(
                cx0 + pca.Ux * (pca.MaxU - cap),
                cy0 + pca.Uy * (pca.MaxU - cap));
            var bounds = new WpfRect(
                Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                Math.Max(1, Math.Abs(end.X - start.X)), Math.Max(1, Math.Abs(end.Y - start.Y)));
            var data = new EditableObjectData
            {
                Kind = EditableObjectKind.Line,
                Color = color,
                Thickness = thickness,
                Start = start,
                End = end,
                Bounds = bounds
            };
            return new ShapeComponent { Kind = EditableObjectKind.Line, Data = data, Module = s };
        }

        // Стрелка: определяем, где наконечник.
        var dirX = headEndPositive ? pca.Ux : -pca.Ux;
        var dirY = headEndPositive ? pca.Uy : -pca.Uy;
        var minProj = headEndPositive ? pca.MinU : -pca.MaxU;
        var maxProj = headEndPositive ? pca.MaxU : -pca.MinU;

        var startPoint = new WpfPoint(
            cx0 + dirX * (minProj + thickness / 2.0),
            cy0 + dirY * (minProj + thickness / 2.0));
        var endPoint = new WpfPoint(
            cx0 + dirX * maxProj,
            cy0 + dirY * maxProj);

        // Длина наконечника: по пикселям, выходящим за половину толщины.
        var wideThreshold = Math.Max(thickness * 0.75, thickness / 2.0 + 1.0);
        var absVs = new List<double>();
        var wideProjs = new List<double>();
        foreach (var p in geomComp.Pixels)
        {
            var dx = p.X + 0.5 - cx0;
            var dy = p.Y + 0.5 - cy0;
            var v = Math.Abs(dx * vx + dy * vy);
            var proj = dx * dirX + dy * dirY;
            absVs.Add(v);
            if (v > wideThreshold)
                wideProjs.Add(proj);
        }

        double Percentile(List<double> values, double fraction)
        {
            if (values.Count == 0)
                return 0;
            values.Sort();
            var index = (int)Math.Round((values.Count - 1) * Math.Clamp(fraction, 0, 1));
            return values[index];
        }

        var maxAbsV = Percentile(absVs, 0.995);
        var headFromWidth = maxAbsV / 0.45;
        var headFromProj = wideProjs.Count > 0
            ? maxProj - Percentile(wideProjs, 0.08)
            : headFromWidth;
        var head = (headFromWidth + headFromProj) / 2.0 + 0.5;
        var baseHead = Math.Max(11, thickness * 4.5);
        var arrowSize = Math.Clamp(head / baseHead, 0.5, 2.5);
        arrowSize = Math.Round(arrowSize * 10) / 10.0;

        var arrowBounds = new WpfRect(
            Math.Min(startPoint.X, endPoint.X), Math.Min(startPoint.Y, endPoint.Y),
            Math.Max(1, Math.Abs(endPoint.X - startPoint.X)), Math.Max(1, Math.Abs(endPoint.Y - startPoint.Y)));
        var arrowData = new EditableObjectData
        {
            Kind = EditableObjectKind.Arrow,
            Color = color,
            Thickness = thickness,
            ArrowSize = arrowSize,
            Start = startPoint,
            End = endPoint,
            Bounds = arrowBounds
        };
        return new ShapeComponent { Kind = EditableObjectKind.Arrow, Data = arrowData, Module = s };
    }

    private static double EstimateRectThickness(ComponentData comp)
    {
        var w = comp.MaxX - comp.MinX + 1;
        var h = comp.MaxY - comp.MinY + 1;
        var area = comp.Pixels.Count;
        var sum = w + h;
        var disc = sum * sum - 4.0 * area;
        var t = disc > 0 ? (sum - Math.Sqrt(disc)) / 4.0 : 1;
        t = Math.Clamp(t, 1, Math.Min(w, h) / 2.0);
        return Math.Max(1, Math.Round(t));
    }

    private static double EstimateEllipseThickness(ComponentData comp)
    {
        var w = comp.MaxX - comp.MinX + 1;
        var h = comp.MaxY - comp.MinY + 1;
        var area = comp.Pixels.Count;
        var bestT = 1.0;
        var bestDiff = double.MaxValue;
        var maxT = Math.Max(1, Math.Min(w, h) / 2.0);
        for (var t = 0.5; t <= maxT; t += 0.05)
        {
            var a = Math.Max(0.5, (w - t) / 2.0);
            var b = Math.Max(0.5, (h - t) / 2.0);
            var perimeter = Math.PI * (3 * (a + b) - Math.Sqrt((3 * a + b) * (a + 3 * b)));
            var expected = t * perimeter;
            var diff = Math.Abs(expected - area);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestT = t;
            }
        }

        return Math.Max(1, Math.Round(bestT));
    }

    private static bool IsRoundComponent(ComponentData comp)
    {
        if (comp.Pixels.Count < 20)
            return false;
        var w = comp.MaxX - comp.MinX + 1;
        var h = comp.MaxY - comp.MinY + 1;
        var aspect = w / (double)Math.Max(1, h);
        if (aspect is <= 0.72 or >= 1.38)
            return false;
        try
        {
            var local = comp.Pixels.Select(p => new CvPoint(p.X - comp.MinX, p.Y - comp.MinY)).ToArray();
            var hull = Cv2.ConvexHull(local);
            var hullArea = Math.Abs(Cv2.ContourArea(hull));
            var circleArea = Math.PI * (w / 2.0) * (h / 2.0);
            if (circleArea <= 1)
                return false;
            var ratio = hullArea / circleArea;
            return ratio is >= 0.78 and <= 1.18;
        }
        catch
        {
            return false;
        }
    }

    private static int CountOccupiedCorners(ComponentData comp, int w, int h)
    {
        var size = Math.Max(3, Math.Min(10, (int)Math.Round(Math.Min(w, h) * 0.08)));
        var corners = new (int X, int Y, int SignX, int SignY)[]
        {
            (comp.MinX, comp.MinY, 1, 1),
            (comp.MaxX, comp.MinY, -1, 1),
            (comp.MinX, comp.MaxY, 1, -1),
            (comp.MaxX, comp.MaxY, -1, -1)
        };
        var occupied = 0;
        foreach (var (x, y, sx, sy) in corners)
        {
            var found = false;
            foreach (var p in comp.Pixels)
            {
                var dx = (p.X - x) * sx;
                var dy = (p.Y - y) * sy;
                if (dx >= 0 && dx < size && dy >= 0 && dy < size)
                {
                    found = true;
                    break;
                }
            }

            if (found)
                occupied++;
        }

        return occupied;
    }

    private static EditableObjectData? DecodeNumber(ComponentData comp, WpfColor color, int bboxW, int bboxH,
        double module, byte[] bgrBytes, byte[] grayBytes, int width, int height)
    {
        var coloredDiameter = (bboxW + bboxH) / 2.0;
        var diameter = coloredDiameter;
        for (var i = 0; i < 4; i++)
        {
            var border = Math.Max(1.5, diameter * 0.05);
            diameter = coloredDiameter + 2 * border;
        }

        var centerX = (comp.MinX + comp.MaxX + 1) / 2.0;
        var centerY = (comp.MinY + comp.MaxY + 1) / 2.0;
        var bounds = new WpfRect(centerX - diameter / 2.0, centerY - diameter / 2.0, diameter, diameter);

        var baseCell = PixelFont.NumberCellSize(diameter);
        var candidateCells = new List<double>();
        void AddNumberCell(double c)
        {
            c = Math.Round(c * 2) / 2.0;
            if (c >= 1 && c <= 12 && !candidateCells.Contains(c))
                candidateCells.Add(c);
        }

        AddNumberCell(baseCell);
        AddNumberCell(diameter / 16.0);
        AddNumberCell(baseCell - 0.5);
        AddNumberCell(baseCell + 0.5);
        AddNumberCell(diameter / 16.0 - 0.5);
        AddNumberCell(diameter / 16.0 + 0.5);

        var bestDigits = string.Empty;
        var bestScore = 0.0;
        var bestCell = (double)baseCell;
        foreach (var cell in candidateCells)
        {
            var maxLen = Math.Max(1, (int)Math.Floor((diameter * 0.86) / (PixelFont.AdvanceCols * cell)));
            for (var len = 1; len <= Math.Max(1, maxLen); len++)
            {
                var inkWidth = ((len * PixelFont.AdvanceCols) - 1) * cell;
                var inkHeight = PixelFont.GlyphRows * cell;
                var left = bounds.X + (bounds.Width - inkWidth) / 2.0;
                var top = bounds.Y + (bounds.Height - inkHeight) / 2.0;
                var digits = new char[len];
                var ok = true;
                double scoreSum = 0;
                for (var i = 0; i < len && ok; i++)
                {
                    var gx = left + i * PixelFont.AdvanceCols * cell;
                    var bestDigit = '?';
                    var bestLocal = -1.0;
                    for (var d = 0; d <= 9; d++)
                    {
                        var pattern = PixelFont.TryGetPattern((char)('0' + d), out var bits) ? bits : (UInt128)0;
                        var local = ScoreBrightGlyph(bgrBytes, width, height, gx, top, cell, pattern);
                        if (local > bestLocal)
                        {
                            bestLocal = local;
                            bestDigit = (char)('0' + d);
                        }
                    }

                    if (bestLocal < 0.52)
                    {
                        ok = false;
                        break;
                    }

                    digits[i] = bestDigit;
                    scoreSum += bestLocal;
                }

                if (!ok)
                    continue;
                var average = scoreSum / len;
                if (average > bestScore)
                {
                    bestScore = average;
                    bestDigits = new string(digits);
                    bestCell = cell;
                }
            }
        }

        if (string.IsNullOrEmpty(bestDigits) || bestScore < 0.55)
            return null;

        return new EditableObjectData
        {
            Kind = EditableObjectKind.Number,
            Color = color,
            Thickness = 2,
            FontSize = Math.Round(diameter * 0.46),
            Text = bestDigits,
            Bounds = bounds
        };
    }

    private static double ScoreBrightGlyph(byte[] bgr, int cols, int rows, double left, double top, double cell,
        UInt128 pattern)
    {
        double scoreSum = 0;
        var samples = 3;
        for (var r = 0; r < PixelFont.GlyphRows; r++)
        for (var c = 0; c < PixelFont.GlyphCols; c++)
        {
            var bright = 0;
            var total = 0;
            for (var sy = 0; sy < samples; sy++)
            for (var sx = 0; sx < samples; sx++)
            {
                var px = (int)Math.Floor(left + (c + 0.2 + 0.6 * sx / (samples - 1)) * cell);
                var py = (int)Math.Floor(top + (r + 0.2 + 0.6 * sy / (samples - 1)) * cell);
                total++;
                if (px < 0 || py < 0 || px >= cols || py >= rows)
                    continue;
                var idx = (py * cols + px) * 3;
                var b = bgr[idx];
                var g = bgr[idx + 1];
                var rr = bgr[idx + 2];
                if (b > 175 && g > 175 && rr > 175)
                    bright++;
            }

            var bit = ((pattern >> (r * PixelFont.GlyphCols + c)) & 1) != 0;
            var observed = bright >= total / 2.0 + 0.5;
            if (observed == bit)
                scoreSum += 1;
        }

        return scoreSum / (PixelFont.GlyphRows * PixelFont.GlyphCols);
    }

    // ---------------------------------------------------------------- pixel font decoding

    private sealed class GlyphMatch
    {
        public char Char { get; init; }
        public double Purity { get; init; }
        public bool IsBlank { get; init; }
    }

    private static GlyphMatch? SampleGlyph(byte[] mask, int cols, int rows, double left, double top, double cell,
        bool allowFuzzy = false)
    {
        if (cell < 1.2)
            return null;
        UInt128 pattern = 0;
        double puritySum = 0;
        var samples = 5;
        var totalSamples = samples * samples;
        for (var r = 0; r < PixelFont.GlyphRows; r++)
        for (var c = 0; c < PixelFont.GlyphCols; c++)
        {
            var on = 0;
            for (var sy = 0; sy < samples; sy++)
            for (var sx = 0; sx < samples; sx++)
            {
                var fx = left + (c + 0.12 + 0.76 * sx / (samples - 1)) * cell;
                var fy = top + (r + 0.12 + 0.76 * sy / (samples - 1)) * cell;
                var px = (int)Math.Floor(fx);
                var py = (int)Math.Floor(fy);
                if (px < 0 || py < 0 || px >= cols || py >= rows)
                    continue;
                if (mask[py * cols + px] > 0)
                    on++;
            }

            var fraction = on / (double)totalSamples;
            var bit = fraction >= 0.42;
            var consistency = bit ? fraction : 1.0 - fraction;
            puritySum += consistency;
            if (bit)
                pattern |= (UInt128)1 << (r * PixelFont.GlyphCols + c);
        }

        var purity = puritySum / (PixelFont.GlyphRows * PixelFont.GlyphCols);
        if (pattern == 0)
            return new GlyphMatch { Char = ' ', Purity = purity, IsBlank = true };
        if (PixelFont.TryGetChar(pattern, out var ch))
            return new GlyphMatch { Char = ch, Purity = purity, IsBlank = false };
        if (allowFuzzy && cell < 3.1 && purity >= 0.72 &&
            PixelFont.TryFindNearest(pattern, 5, out var fuzzy))
            return new GlyphMatch { Char = fuzzy, Purity = purity, IsBlank = false };
        return null;
    }

    private static EditableObjectData? TryDecodeText(byte[] mask, byte[] bgrBytes, int width, int height,
        int anchorX, int anchorY, int anchorW, int anchorH, int colorIndex, double? scaleHint)
    {
        var candidateCells = new List<double>();
        void AddExact(double c)
        {
            if (c < 1.3 || c > 12.5)
                return;
            var v = Math.Round(c * 100) / 100.0;
            if (!candidateCells.Contains(v))
                candidateCells.Add(v);
        }

        void AddCell(double c)
        {
            if (c < 1.3 || c > 12.5)
                return;
            for (var k = 0; k <= 4; k++)
            {
                foreach (var sign in k == 0 ? new[] { 0 } : new[] { 1, -1 })
                {
                    var v = Math.Round((c + sign * k * 0.15) * 20) / 20.0;
                    if (v >= 1.3 && v <= 12.5 && !candidateCells.Contains(v))
                        candidateCells.Add(v);
                }
            }
        }

        if (scaleHint is > 0.1)
        {
            foreach (var baseCell in new double[] { 2, 3, 4, 6, 8 })
            {
                var c = baseCell * scaleHint.Value;
                AddExact(c);
                AddExact(c - 0.03);
                AddExact(c + 0.03);
            }
        }

        for (var k = 1; k <= PixelFont.GlyphCols; k++)
            AddCell(anchorW / (double)k);
        for (var k = 1; k <= PixelFont.GlyphRows; k++)
            AddCell(anchorH / (double)k);

        EditableObjectData? bestText = null;
        var bestScore = -1;
        foreach (var cell in candidateCells)
        {
            if (anchorW > cell * 6.0 || anchorH > cell * 9.0 ||
                anchorW < cell * 0.4 || anchorH < cell * 0.4)
                continue;
            for (var kx = 0; kx < PixelFont.GlyphCols; kx++)
            for (var ky = 0; ky < PixelFont.GlyphRows; ky++)
            {
                var gx = anchorX - kx * cell;
                var gy = anchorY - ky * cell;
                if (gx < -cell || gy < -cell)
                    continue;
                var match = SampleGlyph(mask, width, height, gx, gy, cell);
                if (match == null || match.IsBlank || match.Purity < 0.86)
                    continue;

                var text = DecodeTextLineBlock(mask, bgrBytes, width, height, gx, gy, cell);
                if (text == null || !IsPlausibleText(text))
                    continue;
                var nonSpace = text.Text.Count(ch => !char.IsWhiteSpace(ch));
                var score = nonSpace * 1000 + text.Text.Length * 10 - (int)Math.Round(cell * 2);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestText = text;
                }
            }
        }

        if (bestText != null)
        {
            bestText.Kind = EditableObjectKind.Text;
            bestText.Color = Palette[colorIndex];
        }

        return bestText;
    }

    private static bool IsPlausibleText(EditableObjectData text)
    {
        var nonSpace = new string(text.Text.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
        if (nonSpace.Length < 2)
            return false;
        var alnumCount = nonSpace.Count(char.IsLetterOrDigit);
        if (alnumCount < 2 || alnumCount < nonSpace.Length * 0.3)
            return false;
        if (text.Bounds.Width < 4 || text.Bounds.Height < 4)
            return false;
        return true;
    }

    private static EditableObjectData? DecodeTextLineBlock(byte[] mask, byte[] bgrBytes, int width, int height,
        double anchorGx, double anchorGy, double cell)
    {
        var step = PixelFont.AdvanceCols * cell;

        // Идём влево до начала строки.
        var leftX = anchorGx;
        var probeX = anchorGx;
        var blanks = 0;
        for (var i = 0; i < 200; i++)
        {
            probeX -= step;
            if (probeX < -cell)
                break;
            var m = SampleGlyph(mask, width, height, probeX, anchorGy, cell, allowFuzzy: true);
            if (m == null || m.Purity < 0.80)
                break;
            if (!m.IsBlank)
            {
                leftX = probeX;
                blanks = 0;
            }
            else
            {
                blanks++;
                if (blanks > 4)
                    break;
            }
        }

        string? DecodeLineAt(double lineTop)
        {
            var chars = new List<char>();
            var pendingSpaces = 0;
            var started = false;
            for (var i = 0; i < 200; i++)
            {
                var x = leftX + i * step;
                if (x >= width + cell)
                    break;
                var m = SampleGlyph(mask, width, height, x, lineTop, cell, allowFuzzy: true);
                if (m == null || m.Purity < 0.80)
                    break;
                if (m.IsBlank)
                {
                    if (!started)
                        continue;
                    pendingSpaces++;
                    if (pendingSpaces > 6)
                        break;
                    continue;
                }

                if (pendingSpaces > 0)
                {
                    for (var s = 0; s < pendingSpaces; s++)
                        chars.Add(' ');
                    pendingSpaces = 0;
                }

                started = true;
                chars.Add(m.Char);
            }

            if (chars.Count == 0)
                return null;
            return new string(chars.ToArray()).TrimEnd();
        }

        var anchorLine = DecodeLineAt(anchorGy);
        if (string.IsNullOrEmpty(anchorLine))
            return null;

        var lineStep = PixelFont.LineRows * cell;
        var lines = new List<(int Index, double Top, string Text)> { (0, anchorGy, anchorLine) };

        var topLineIndex = 0;
        for (var k = 1; k <= 8; k++)
        {
            var top = anchorGy - k * lineStep;
            if (top < -cell)
                break;
            var line = DecodeLineAt(top);
            if (string.IsNullOrEmpty(line))
                break;
            lines.Add((-k, top, line));
            topLineIndex = -k;
        }

        for (var k = 1; k <= 8; k++)
        {
            var top = anchorGy + k * lineStep;
            if (top >= height)
                break;
            var line = DecodeLineAt(top);
            if (string.IsNullOrEmpty(line))
                break;
            lines.Add((k, top, line));
        }

        lines.Sort((a, b) => a.Index.CompareTo(b.Index));
        var allText = string.Join("\n", lines.Select(l => l.Text));
        if (allText.Length == 0)
            return null;

        var topY = anchorGy + topLineIndex * lineStep;
        var maxCols = lines.Max(l => l.Text.Length);
        var blockWidth = Math.Max(step, maxCols * step);
        var blockHeight = Math.Max(lineStep, lines.Count * lineStep);
        var bounds = new WpfRect(leftX, topY, blockWidth, blockHeight);
        if (bounds.Right <= 0 || bounds.Bottom <= 0 || bounds.X >= width || bounds.Y >= height)
            return null;

        var cellInt = Math.Max(1, (int)Math.Round(cell));
        return new EditableObjectData
        {
            Kind = EditableObjectKind.Text,
            Thickness = 2,
            FontSize = PixelFont.FontSizeForCell(cellInt),
            Text = allText,
            Bounds = bounds
        };
    }

    private static bool VerifyTextRing(byte[] bgr, int cols, int rows, WpfRect bounds, double cell)
    {
        var offsets = new (double X, double Y)[]
        {
            (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1)
        };
        var baseCells = new double[] { 2, 3, 4, 6, 8 };

        foreach (var baseCell in baseCells)
        {
            var s = 3.0 * cell / baseCell;
            if (s < 1.4 || s > 5.8)
                continue;
            foreach (var offset in offsets)
            {
                var rect = bounds;
                rect.Offset(offset.X, offset.Y);
                var limit = 1.12 * s + 0.25;
                var pad = (int)Math.Ceiling(limit) + 2;
                var x0 = Math.Max(0, (int)Math.Floor(rect.X) - pad);
                var y0 = Math.Max(0, (int)Math.Floor(rect.Y) - pad);
                var x1 = Math.Min(cols, (int)Math.Ceiling(rect.Right) + pad);
                var y1 = Math.Min(rows, (int)Math.Ceiling(rect.Bottom) + pad);
                var samples = new List<(double X, double Y, double Dist, sbyte Sign)>();
                var sides = new List<int>();
                for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var cx = x + 0.5;
                    var cy = y + 0.5;
                    var dx = cx < rect.Left ? rect.Left - cx : cx > rect.Right ? cx - rect.Right : 0;
                    var dy = cy < rect.Top ? rect.Top - cy : cy > rect.Bottom ? cy - rect.Bottom : 0;
                    var dist = Math.Sqrt(dx * dx + dy * dy);
                    if (dist <= 0.2 || dist > limit)
                        continue;
                    var sign = FrameSign(bgr, y * cols + x);
                    samples.Add((cx, cy, dist, sign));
                    sides.Add(dx > dy ? (cx < rect.Left ? 2 : 3) : (cy < rect.Top ? 0 : 1));
                }

                if (samples.Count < 30)
                    continue;
                var info = EvaluateScales(samples, new List<double> { s }, 12, null, 0);
                if (info == null)
                    continue;

                var sums = new double[4];
                var counts = new int[4];
                for (var i = 0; i < samples.Count; i++)
                {
                    var sample = samples[i];
                    if (sample.Dist <= 0.2 || sample.Dist > limit || sample.Sign == 0)
                        continue;
                    var px = (int)Math.Floor((sample.X + info.PhaseX) / s);
                    var py = (int)Math.Floor((sample.Y + info.PhaseY) / s);
                    var pattern = ((px + py) & 1) == 0 ? -1 : 1;
                    sums[sides[i]] += sample.Sign * pattern;
                    counts[sides[i]]++;
                }

                var sideOk = true;
                for (var side = 0; side < 4; side++)
                {
                    var ss = counts[side] > 0 ? sums[side] / counts[side] : 0;
                    if (counts[side] < 3 || ss < 0.30)
                        sideOk = false;
                }

                if (info.Score >= 0.68 && info.Purity >= 0.30 && sideOk)
                    return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------- OpenCV <-> WPF

    private static Mat ToBgrMat(BitmapSource source)
    {
        BitmapSource bgra = source;
        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
            bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        var width = bgra.PixelWidth;
        var height = bgra.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        using var bgraMat = Mat.FromPixelData(height, width, MatType.CV_8UC4, pixels, stride);
        var bgr = new Mat();
        Cv2.CvtColor(bgraMat, bgr, ColorConversionCodes.BGRA2BGR);
        return bgr;
    }

    private static BitmapSource MatToBitmapSource(Mat bgr)
    {
        using var bgra = new Mat();
        Cv2.CvtColor(bgr, bgra, ColorConversionCodes.BGR2BGRA);
        var width = bgra.Cols;
        var height = bgra.Rows;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        Marshal.Copy(bgra.Data, pixels, 0, pixels.Length);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }
}
