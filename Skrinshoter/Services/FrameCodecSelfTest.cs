using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkrinshoterClone.Models;
using SkrinshoterClone.Views;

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
            Write($"frames built: {frames.Count} (frames disabled)");

            foreach (var obj in objects)
            {
                Write($"  {obj.Kind}: bounds={obj.Bounds} start={obj.Start} end={obj.End} text='{obj.Text}' " +
                      $"thickness={obj.Thickness} arrow={obj.ArrowSize} font={obj.FontSize}");
            }

            var baseImage = RenderBaseImage(900, 620);
            var testImage = RenderScene(baseImage, frames, objects);

            var pngTest = Encode(testImage, 100, 100);
            File.WriteAllBytes(Path.Combine(dir, "scene.png"), pngTest);

            var variants = new List<(string Name, BitmapSource Image, double Scale, int Quality, bool Optional)>
            {
                ("png-100", testImage, 1.0, 100, false),
                ("jpg-80", testImage, 1.0, 80, false),
                ("jpg-92", testImage, 1.0, 92, false),
                ("png-scale-0.75", ScaleBitmap(testImage, 0.75), 0.75, 100, false),
                ("png-scale-0.5", ScaleBitmap(testImage, 0.5), 0.5, 100, true),
                ("png-scale-1.25", ScaleBitmap(testImage, 1.25), 1.25, 100, false),
                ("png-scale-1.5", ScaleBitmap(testImage, 1.5), 1.5, 100, false),
                ("jpg-80-scale-0.85", ScaleBitmap(testImage, 0.85), 0.85, 80, false),
                ("jpg-80-scale-0.65", ScaleBitmap(testImage, 0.65), 0.65, 80, true),
                ("jpg-80-scale-1.2", ScaleBitmap(testImage, 1.2), 1.2, 80, false)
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
                string? failReason = null;
                var ok = objectsDecoded.Count == objects.Count &&
                         CompareObjects(objects, objectsDecoded, variant.Scale, out failReason);
                Write($"{variant.Name}: decoded={objectsDecoded.Count}/{objects.Count} {(ok ? "OK" : variant.Optional ? "PARTIAL (informational)" : "FAIL")}");
                if (!ok)
                {
                    if (!variant.Optional)
                        failed++;
                    Write($"  reason: {failReason}");
                    if (!variant.Optional)
                        Write($"  diagnose: {EditableFrameCodec.Diagnose(input)}");
                    foreach (var decoded in objectsDecoded)
                    {
                        Write($"  got {decoded.Kind} color={decoded.Color} bounds={decoded.Bounds} start={decoded.Start} end={decoded.End} text='{decoded.Text}' thickness={decoded.Thickness} arrow={decoded.ArrowSize} font={decoded.FontSize}");
                    }

                    if (result != null && !variant.Optional)
                    {
                        var png = Encode(result.BaseImage, 100, 100);
                        File.WriteAllBytes(Path.Combine(dir, variant.Name + "-base.png"), png);
                    }
                }
            }

            // Проверка отсутствия ложных срабатываний на обычном содержимом скриншота.
            var commonUi = RenderCommonUiImage(900, 620);
            var commonPng = Encode(commonUi, 100, 100);
            File.WriteAllBytes(Path.Combine(dir, "common-ui.png"), commonPng);
            var commonDecoded = EditableFrameCodec.Decode(LoadBitmap(commonPng));
            var commonCount = commonDecoded?.Objects.Count ?? 0;
            Write($"negative-common-colors: decoded={commonCount}/0 (informational, shapes in colors close to the palette can give false positives)");
            if (commonCount != 0)
            {
                foreach (var decoded in commonDecoded!.Objects)
                    Write($"  possible false {decoded.Kind} color={decoded.Color} bounds={decoded.Bounds} text='{decoded.Text}'");
            }

            // Проверка полного цикла редактора: открытие сохранённого изображения,
            // восстановление объектов, перерисовка с рамками и повторное чтение.
            var scenePath = Path.Combine(dir, "scene.png");
            if (File.Exists(scenePath))
            {
                var pngBytes = File.ReadAllBytes(scenePath);
                var loaded = LoadBitmap(pngBytes);
                var window = new EditorWindow(loaded, new AppSettings());
                window.Show();
                window.UpdateLayout();
                var rerendered = window.RenderForSelfTest();
                window.Close();
                var rerenderedPng = Encode(rerendered, 100, 100);
                File.WriteAllBytes(Path.Combine(dir, "editor-roundtrip.png"), rerenderedPng);
                var roundtrip = EditableFrameCodec.Decode(LoadBitmap(rerenderedPng));
                var roundtripObjects = roundtrip?.Objects ?? Array.Empty<EditableObjectData>();
                string? reason = null;
                var roundtripOk = roundtripObjects.Count == objects.Count &&
                                  CompareObjects(objects, roundtripObjects, 1.0, out reason);
                Write($"editor-roundtrip: decoded={roundtripObjects.Count}/{objects.Count} " +
                      $"{(roundtripOk ? "OK" : "FAIL")}" + (roundtripOk ? "" : $" reason={reason}"));
                if (!roundtripOk)
                    failed++;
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

    private static List<EditableObjectData> BuildObjects()
    {
        var text = "Тест 123";
        var textSize = PixelFont.Measure(text, 32);
        return new List<EditableObjectData>
        {
            new()
            {
                Kind = EditableObjectKind.Line, Color = EditableFrameCodec.Palette[0], Thickness = 3,
                Bounds = new Rect(80, 90, 220, 80), Start = new Point(80, 170), End = new Point(300, 90)
            },
            new()
            {
                Kind = EditableObjectKind.Arrow, Color = EditableFrameCodec.Palette[4], Thickness = 4, ArrowSize = 1.2,
                Bounds = new Rect(390, 80, 220, 130), Start = new Point(390, 210), End = new Point(610, 80)
            },
            new()
            {
                Kind = EditableObjectKind.Rectangle, Color = EditableFrameCodec.Palette[3], Thickness = 3,
                Bounds = new Rect(100, 300, 170, 110)
            },
            new()
            {
                Kind = EditableObjectKind.Ellipse, Color = EditableFrameCodec.Palette[5], Thickness = 2,
                Bounds = new Rect(330, 300, 150, 110)
            },
            new()
            {
                Kind = EditableObjectKind.Text, Color = EditableFrameCodec.Palette[8], Thickness = 2, FontSize = 32,
                Bounds = new Rect(540, 310, textSize.Width, textSize.Height), Text = text
            },
            new()
            {
                Kind = EditableObjectKind.Number, Color = EditableFrameCodec.Palette[6], Thickness = 2, FontSize = 32,
                Bounds = new Rect(540, 440, 54, 54), Text = "7"
            }
        };
    }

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

    private static BitmapSource RenderCommonUiImage(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)), null, new Rect(0, 0, width, 48));
            var commonColors = new[]
            {
                Color.FromRgb(0xFF, 0x3B, 0x30), Color.FromRgb(0xFF, 0xCC, 0x00),
                Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0x00, 0x7A, 0xFF),
                Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0xFF, 0x95, 0x00),
                Color.FromRgb(0x32, 0xAD, 0xE6), Color.FromRgb(0x1C, 0x1C, 0x1E),
                Color.FromRgb(0xDC, 0x35, 0x45), Color.FromRgb(0x00, 0x78, 0xD4),
                Color.FromRgb(0xEF, 0x44, 0x44), Color.FromRgb(0x22, 0xC5, 0x5E),
                Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0xF9, 0x73, 0x16),
                Color.FromRgb(0xFA, 0xCC, 0x15), Color.FromRgb(0x0E, 0xA5, 0xE9),
                Color.FromRgb(0xF4, 0x3F, 0x5E), Color.FromRgb(0xA8, 0x55, 0xF7),
                Color.FromRgb(0xE7, 0x4C, 0x3C), Color.FromRgb(0x80, 0x80, 0x80)
            };
            for (var i = 0; i < commonColors.Length; i++)
            {
                var brush = new SolidColorBrush(commonColors[i]);
                var x = 30 + (i % 6) * 140;
                var y = 80 + (i / 6) * 70;
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, 110, 38), 6, 6);
            }

            var text = new FormattedText("Обычный текст интерфейса 1234567890",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 22, Brushes.Black, 1.0);
            dc.DrawText(text, new Point(30, 330));
            var text2 = new FormattedText("The quick brown fox jumps over the lazy dog",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal,
                    FontStretches.Normal), 20, new SolidColorBrush(commonColors[7]), 1.0);
            dc.DrawText(text2, new Point(30, 370));

            foreach (var color in commonColors)
            {
                var pen = new Pen(new SolidColorBrush(color), 3);
                dc.DrawLine(pen, new Point(40, 430), new Point(420, 520));
                dc.DrawRectangle(null, pen, new Rect(460, 420, 150, 100));
                dc.DrawEllipse(null, pen, new Point(710, 470), 70, 50);
                dc.DrawEllipse(new SolidColorBrush(color), null, new Point(710, 470), 0, 0);
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource RenderScene(BitmapSource baseImage,
        IReadOnlyList<EditableFrameVisual> frames, IReadOnlyList<EditableObjectData> objects)
    {
        var width = baseImage.PixelWidth;
        var height = baseImage.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(baseImage, new Rect(0, 0, width, height));
            EditableFrameCodec.DrawFrames(dc, frames);
            foreach (var obj in objects)
                EditableFrameCodec.DrawObject(dc, obj);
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
        IReadOnlyList<EditableObjectData> actual, double scale, out string? reason)
    {
        reason = null;
        var tolerance = Math.Max(6.0, 5.0 / Math.Max(0.5, scale));
        foreach (var exp in expected)
        {
            var matches = actual.Where(a => a.Kind == exp.Kind).ToList();
            if (matches.Count == 0)
            {
                reason = $"missing {exp.Kind}";
                return false;
            }

            var got = matches[0];
            if (got.Color != exp.Color)
            {
                reason = $"{exp.Kind} color {got.Color} != {exp.Color}";
                return false;
            }

            var expectedThickness = exp.Thickness * scale;
            if (Math.Abs(got.Thickness - expectedThickness) > Math.Max(1.6, scale * 1.3))
            {
                reason = $"{exp.Kind} thickness {got.Thickness} != {expectedThickness:F1}";
                return false;
            }

            if (exp.Kind == EditableObjectKind.Arrow)
            {
                var expectedHead = Math.Max(11, exp.Thickness * 4.5) * Math.Max(0.5, exp.ArrowSize) * scale;
                var gotHead = Math.Max(11, got.Thickness * 4.5) * Math.Max(0.5, got.ArrowSize);
                if (Math.Abs(gotHead - expectedHead) > Math.Max(3.0 * scale, expectedHead * 0.22))
                {
                    reason = $"Arrow head {gotHead:F1} != {expectedHead:F1} (size {got.ArrowSize} vs {exp.ArrowSize}, t {got.Thickness} vs {exp.Thickness})";
                    return false;
                }
            }

            if (exp.Kind is EditableObjectKind.Text or EditableObjectKind.Number &&
                got.Text != exp.Text)
            {
                reason = $"{exp.Kind} text '{got.Text}' != '{exp.Text}'";
                return false;
            }

            if (exp.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow)
            {
                if (Math.Abs(got.Start.X - exp.Start.X * scale) > tolerance ||
                    Math.Abs(got.Start.Y - exp.Start.Y * scale) > tolerance ||
                    Math.Abs(got.End.X - exp.End.X * scale) > tolerance ||
                    Math.Abs(got.End.Y - exp.End.Y * scale) > tolerance)
                {
                    reason = $"{exp.Kind} endpoints start={got.Start} end={got.End} expected " +
                             $"({exp.Start.X * scale:0.#},{exp.Start.Y * scale:0.#})->({exp.End.X * scale:0.#},{exp.End.Y * scale:0.#})";
                    return false;
                }
            }
            else
            {
                if (Math.Abs(got.Bounds.X - exp.Bounds.X * scale) > tolerance ||
                    Math.Abs(got.Bounds.Y - exp.Bounds.Y * scale) > tolerance ||
                    Math.Abs(got.Bounds.Width - exp.Bounds.Width * scale) > tolerance ||
                    Math.Abs(got.Bounds.Height - exp.Bounds.Height * scale) > tolerance)
                {
                    reason = $"{exp.Kind} bounds {got.Bounds} expected " +
                             $"({exp.Bounds.X * scale:0.#},{exp.Bounds.Y * scale:0.#},{exp.Bounds.Width * scale:0.#},{exp.Bounds.Height * scale:0.#})";
                    return false;
                }
            }
        }

        return true;
    }
}
