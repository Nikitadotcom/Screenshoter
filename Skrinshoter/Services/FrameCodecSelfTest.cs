using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SkrinshoterClone.Services;

public static class FrameCodecSelfTest
{
    public static int Run(string? outputDirectory)
    {
        var dir = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(Path.GetTempPath(), "SkrinshoterFrameTest")
            : Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var failed = 0;

        void Write(string text)
        {
            log.AppendLine(text);
            AppLog.Write("FrameTest: " + text);
        }

        try
        {
            var objects = BuildObjects();
            var frames = EditableFrameCodec.BuildFrames(objects);
            Write($"frames built: {frames.Count} (expected {objects.Count})");
            if (frames.Count != objects.Count)
                failed++;

            var baseImage = RenderBaseImage(900, 620);
            var testImage = RenderWithFrames(baseImage, frames);

            var variants = new List<(string Name, BitmapSource Image, double Scale, int Quality)>
            {
                ("png-100", testImage, 1.0, 100),
                ("jpg-80", testImage, 1.0, 80),
                ("jpg-92", testImage, 1.0, 92),
                ("png-scale-0.75", ScaleBitmap(testImage, 0.75), 0.75, 100),
                ("png-scale-0.5", ScaleBitmap(testImage, 0.5), 0.5, 100),
                ("png-scale-1.25", ScaleBitmap(testImage, 1.25), 1.25, 100),
                ("png-scale-1.5", ScaleBitmap(testImage, 1.5), 1.5, 100),
                ("jpg-80-scale-0.85", ScaleBitmap(testImage, 0.85), 0.85, 80),
                ("jpg-80-scale-0.65", ScaleBitmap(testImage, 0.65), 0.65, 80),
                ("jpg-80-scale-1.2", ScaleBitmap(testImage, 1.2), 1.2, 80)
            };

            foreach (var variant in variants)
            {
                BitmapSource input;
                if (variant.Name.StartsWith("jpg", StringComparison.Ordinal))
                {
                    var jpeg = Encode(variant.Image, 80, variant.Quality);
                    File.WriteAllBytes(Path.Combine(dir, variant.Name + ".jpg"), jpeg);
                    input = LoadBitmap(jpeg);
                }
                else
                {
                    var png = Encode(variant.Image, 100, 100);
                    File.WriteAllBytes(Path.Combine(dir, variant.Name + ".png"), png);
                    input = LoadBitmap(png);
                }

                var result = EditableFrameCodec.Decode(input);
                var objectsDecoded = result?.Objects ?? Array.Empty<EditableObjectData>();
                var ok = objectsDecoded.Count == objects.Count && CompareObjects(objects, objectsDecoded, variant.Scale);
                Write($"{variant.Name}: decoded={objectsDecoded.Count}/{objects.Count} {(ok ? "OK" : "FAIL")} | {EditableFrameCodec.Diagnose(input)}");
                if (!ok)
                {
                    failed++;
                    foreach (var decoded in objectsDecoded)
                    {
                        Write($"  got {decoded.Kind} bounds={decoded.Bounds} start={decoded.Start} end={decoded.End} text='{decoded.Text}'");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Write("EXCEPTION: " + ex);
            failed++;
        }

        File.WriteAllText(Path.Combine(dir, "frame-selftest.log"), log.ToString());
        return failed == 0 ? 0 : 1;
    }

    private static List<EditableObjectData> BuildObjects() => new()
    {
        new EditableObjectData
        {
            Kind = EditableObjectKind.Line, Color = Color.FromRgb(255, 59, 48), Thickness = 3,
            Bounds = new Rect(80, 90, 220, 80), Start = new Point(80, 170), End = new Point(300, 90)
        },
        new EditableObjectData
        {
            Kind = EditableObjectKind.Arrow, Color = Color.FromRgb(0, 122, 255), Thickness = 4, ArrowSize = 1.2,
            Bounds = new Rect(390, 80, 220, 130), Start = new Point(390, 210), End = new Point(610, 80)
        },
        new EditableObjectData
        {
            Kind = EditableObjectKind.Rectangle, Color = Color.FromRgb(52, 199, 89), Thickness = 3,
            Bounds = new Rect(100, 300, 170, 110)
        },
        new EditableObjectData
        {
            Kind = EditableObjectKind.Ellipse, Color = Color.FromRgb(175, 82, 222), Thickness = 2,
            Bounds = new Rect(330, 300, 150, 110)
        },
        new EditableObjectData
        {
            Kind = EditableObjectKind.Text, Color = Colors.Black, Thickness = 2, FontSize = 32,
            Bounds = new Rect(540, 310, 290, 70), Text = "Тест 123"
        },
        new EditableObjectData
        {
            Kind = EditableObjectKind.Number, Color = Color.FromRgb(255, 149, 0), Thickness = 2, FontSize = 32,
            Bounds = new Rect(540, 430, 54, 54), Text = "7"
        }
    };

    private static BitmapSource RenderBaseImage(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 247, 250)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(210, 230, 250)), null, new Rect(40, 40, 250, 160));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(210, 245, 215)), null, new Point(700, 170), 110, 110);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(255, 240, 200)), null, new Rect(300, 460, 480, 110));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource RenderWithFrames(BitmapSource baseImage, IReadOnlyList<EditableFrameVisual> frames)
    {
        var width = baseImage.PixelWidth;
        var height = baseImage.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(baseImage, new Rect(0, 0, width, height));
            EditableFrameCodec.DrawFrames(dc, frames);
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource ScaleBitmap(BitmapSource source, double scale)
    {
        var transform = new ScaleTransform(scale, scale);
        var scaled = new TransformedBitmap(source, transform);
        scaled.Freeze();
        return scaled;
    }

    private static byte[] Encode(BitmapSource source, int pngQuality, int jpegQuality)
    {
        BitmapEncoder encoder = jpegQuality < 100
            ? new JpegBitmapEncoder { QualityLevel = jpegQuality }
            : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static BitmapSource LoadBitmap(byte[] bytes)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static bool CompareObjects(IReadOnlyList<EditableObjectData> expected,
        IReadOnlyList<EditableObjectData> actual, double scale)
    {
        var tolerance = 5.0;
        foreach (var exp in expected)
        {
            var matches = actual.Where(a => a.Kind == exp.Kind).ToList();
            if (matches.Count == 0)
                return false;
            var got = matches[0];
            if (got.Color != exp.Color)
                return false;
            if (Math.Abs(got.Thickness - exp.Thickness) > 1.01)
                return false;
            if (Math.Abs(got.ArrowSize - exp.ArrowSize) > 0.02)
                return false;
            if (Math.Abs(got.FontSize - exp.FontSize) > 1.01)
                return false;
            if (got.Text != exp.Text)
                return false;

            if (exp.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow)
            {
                if (Math.Abs(got.Start.X - exp.Start.X * scale) > tolerance ||
                    Math.Abs(got.Start.Y - exp.Start.Y * scale) > tolerance ||
                    Math.Abs(got.End.X - exp.End.X * scale) > tolerance ||
                    Math.Abs(got.End.Y - exp.End.Y * scale) > tolerance)
                    return false;
            }
            else
            {
                if (Math.Abs(got.Bounds.X - exp.Bounds.X * scale) > tolerance ||
                    Math.Abs(got.Bounds.Y - exp.Bounds.Y * scale) > tolerance ||
                    Math.Abs(got.Bounds.Width - exp.Bounds.Width * scale) > tolerance ||
                    Math.Abs(got.Bounds.Height - exp.Bounds.Height * scale) > tolerance)
                    return false;
            }
        }

        return true;
    }
}
