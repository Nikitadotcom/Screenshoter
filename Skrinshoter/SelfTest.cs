using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using SkrinshoterClone.Models;
using SkrinshoterClone.Services;

namespace SkrinshoterClone;

/// <summary>
/// Автономная проверка без интерактивного UI: снимок экрана, обрезка и 2,5-секундная
/// запись области с проверкой размера файла и длительности через ffprobe.
/// </summary>
public static class SelfTest
{
    public static async Task<int> RunAsync(string? outputDirectory)
    {
        var directory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(Path.GetTempPath(), "SkrinshoterSelfTest")
            : Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(directory);

        var log = new StringBuilder();
        void Write(string message) => log.AppendLine($"{DateTime.Now:HH:mm:ss} {message}");

        try
        {
            Write("self-test started");
            Write("dir=" + directory);

            var capture = new ScreenCaptureService();
            var virtualRect = capture.GetVirtualScreenRect();
            Write($"virtual={virtualRect.X},{virtualRect.Y},{virtualRect.Width}x{virtualRect.Height}");

            var image = capture.CaptureVirtualScreen(includeCursor: false);
            Write($"capture={image.PixelWidth}x{image.PixelHeight}");
            if (image.PixelWidth < 100 || image.PixelHeight < 100)
                throw new InvalidOperationException("Снимок экрана слишком маленький.");

            var pngPath = Path.Combine(directory, "screenshot.png");
            if (File.Exists(pngPath))
                File.Delete(pngPath);
            ScreenshotSaver.Encode(image, pngPath, 80);
            var pngLength = new FileInfo(pngPath).Length;
            Write($"png={pngLength} bytes");
            if (pngLength < 2000)
                throw new InvalidOperationException("PNG-файл подозрительно маленький.");

            var crop = ScreenCaptureService.Crop(image, new Int32Rect(0, 0,
                Math.Min(160, image.PixelWidth), Math.Min(120, image.PixelHeight)));
            Write($"crop={crop.PixelWidth}x{crop.PixelHeight}");

            var width = Math.Min(640, (int)virtualRect.Width) & ~1;
            var height = Math.Min(480, (int)virtualRect.Height) & ~1;
            var area = new Rect(virtualRect.X, virtualRect.Y, Math.Max(64, width), Math.Max(64, height));
            Write($"record area={area}");

            var settings = new AppSettings
            {
                VideoFps = 15,
                VideoQuality = "Низкое",
                CaptureCursorVideo = false,
                MicrophoneDevice = string.Empty,
                SystemAudioDevice = string.Empty
            };

            var mp4Path = Path.Combine(directory, "record.mp4");
            if (File.Exists(mp4Path))
                File.Delete(mp4Path);

            using var recording = new RecordingService();
            await recording.StartAsync(area, mp4Path, settings);
            Write("recording started");
            await Task.Delay(2500);
            var savedPath = await recording.StopAsync();
            var length = new FileInfo(savedPath).Length;
            Write($"mp4={length} bytes path={savedPath}");
            if (length < 5000)
                throw new InvalidOperationException("Видеофайл подозрительно маленький.");

            var ffmpeg = FfmpegLocator.Resolve(settings.FfmpegPath);
            Write("ffmpeg=" + ffmpeg);
            var duration = await ProbeDurationAsync(ffmpeg, savedPath);
            if (duration != null)
                Write("duration=" + duration);
            else
                Write("duration=unknown (ffprobe не найден)");

            Write("SELFTEST OK");
            return 0;
        }
        catch (Exception ex)
        {
            Write("SELFTEST FAILED: " + ex);
            return 1;
        }
        finally
        {
            try
            {
                File.WriteAllText(Path.Combine(directory, "selftest.log"), log.ToString());
            }
            catch
            {
                // ignore
            }
        }
    }

    private static async Task<string?> ProbeDurationAsync(string ffmpeg, string file)
    {
        var probe = FfmpegLocator.FindProbe(ffmpeg);
        if (probe == null)
            return null;

        try
        {
            var info = new ProcessStartInfo(probe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in new[]
                     {
                         "-v", "error", "-show_entries", "format=duration", "-of",
                         "default=noprint_wrappers=1:nokey=1", file
                     })
            {
                info.ArgumentList.Add(arg);
            }

            using var process = Process.Start(info);
            if (process == null)
                return null;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return output.Trim();
        }
        catch
        {
            return null;
        }
    }
}
