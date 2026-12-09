using System.Diagnostics;
using System.Globalization;

namespace SkrinshoterClone.Services;

/// <summary>Обрезка MP4 через FFmpeg с перекодированием в высоком качестве.</summary>
public static class VideoTrimService
{
    public static async Task<string> TrimAsync(string inputPath, TimeSpan start, TimeSpan end,
        string outputPath, CancellationToken cancellationToken = default)
    {
        if (end <= start)
            throw new ArgumentException("Конец фрагмента должен быть позже начала.");

        var ffmpeg = FfmpegLocator.Resolve(string.Empty);
        var duration = end - start;
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        void Add(string arg) => info.ArgumentList.Add(arg);
        Add("-hide_banner");
        Add("-loglevel");
        Add("error");
        Add("-y");
        Add("-ss");
        Add(start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        Add("-i");
        Add(inputPath);
        Add("-t");
        Add(duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        Add("-c:v");
        Add("libx264");
        Add("-preset");
        Add("veryfast");
        Add("-crf");
        Add("16");
        Add("-pix_fmt");
        Add("yuv420p");
        Add("-c:a");
        Add("aac");
        Add("-b:a");
        Add("192k");
        Add("-movflags");
        Add("+faststart");
        Add(outputPath);

        using var process = new Process { StartInfo = info };
        process.Start();
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // ignore
            }

            throw;
        }

        var stderr = await stderrTask;
        if (process.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException("FFmpeg не смог обрезать видео." +
                                                (string.IsNullOrWhiteSpace(stderr)
                                                    ? string.Empty
                                                    : Environment.NewLine + stderr.Trim()));
        }

        return outputPath;
    }
}
