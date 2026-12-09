using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace SkrinshoterClone.Services;

/// <summary>Монтаж записи: несколько фрагментов, скорость, звук и поворот.</summary>
public static class VideoEditService
{
    public static async Task<string> ExportAsync(
        string inputPath,
        IReadOnlyList<Models.VideoClip> clips,
        double speed,
        double volume,
        bool muted,
        int rotationDegrees,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (clips.Count == 0)
            throw new InvalidOperationException("В монтаже нет ни одного фрагмента.");

        var validClips = clips
            .Where(clip => clip.End > clip.Start + TimeSpan.FromMilliseconds(5))
            .ToList();
        if (validClips.Count == 0)
            throw new InvalidOperationException("Не выбрано ни одного корректного фрагмента.");

        speed = Math.Clamp(speed, 0.25, 4);
        volume = Math.Clamp(volume, 0, 2);
        rotationDegrees = ((rotationDegrees % 360) + 360) % 360;

        var ffmpeg = FfmpegLocator.Resolve(string.Empty);
        var hasAudio = await HasAudioAsync(ffmpeg, inputPath, cancellationToken);
        var includeAudio = hasAudio && !muted;
        var totalSeconds = validClips.Sum(clip => clip.SourceDuration.TotalSeconds) / speed;

        var attempt = await RunExportAsync(ffmpeg, inputPath, validClips, speed, volume,
            rotationDegrees, outputPath, includeAudio, totalSeconds, progress, cancellationToken);

        // Старые записи иногда содержат короткую звуковую дорожку. Если в выбранном
        // диапазоне у неё нет пакетов, FFmpeg не может открыть аудиокодер. В этом
        // случае повторяем экспорт без звука, чтобы не терять видео.
        if (attempt.ExitCode != 0 && includeAudio && LooksLikeAudioFailure(attempt.Stderr))
        {
            AppLog.Write("Video export: audio failed, retrying without audio. " + attempt.Stderr.Trim());
            progress?.Report(0);
            attempt = await RunExportAsync(ffmpeg, inputPath, validClips, speed, volume,
                rotationDegrees, outputPath, includeAudio: false, totalSeconds, progress, cancellationToken);
        }

        if (attempt.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException("FFmpeg не смог сохранить видео." +
                                                (string.IsNullOrWhiteSpace(attempt.Stderr)
                                                    ? string.Empty
                                                    : Environment.NewLine + attempt.Stderr.Trim()));
        }

        progress?.Report(1);
        return outputPath;
    }

    private static async Task<ExportAttempt> RunExportAsync(
        string ffmpeg,
        string inputPath,
        IReadOnlyList<Models.VideoClip> validClips,
        double speed,
        double volume,
        int rotationDegrees,
        string outputPath,
        bool includeAudio,
        double totalSeconds,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var speedText = Number(speed);
        var filters = new List<string>();
        for (var i = 0; i < validClips.Count; i++)
        {
            var clip = validClips[i];
            var start = Number(clip.Start.TotalSeconds);
            var end = Number(clip.End.TotalSeconds);
            filters.Add($"[0:v]fps=30,trim=start={start}:end={end},setpts=(PTS-STARTPTS)/{speedText}[v{i}]");
            if (includeAudio)
                filters.Add($"[0:a]atrim=start={start}:end={end},asetpts=PTS-STARTPTS,atempo={speedText}[a{i}]");
        }

        string videoLabel;
        string audioLabel = string.Empty;
        if (validClips.Count == 1)
        {
            videoLabel = "v0";
            if (includeAudio)
                audioLabel = "a0";
        }
        else
        {
            var inputs = string.Concat(Enumerable.Range(0, validClips.Count)
                .Select(i => includeAudio ? $"[v{i}][a{i}]" : $"[v{i}]"));
            filters.Add(includeAudio
                ? $"{inputs}concat=n={validClips.Count}:v=1:a=1[vc][ac]"
                : $"{inputs}concat=n={validClips.Count}:v=1:a=0[vc]");
            videoLabel = "vc";
            if (includeAudio)
                audioLabel = "ac";
        }

        var rotation = RotationFilter(rotationDegrees);
        if (!string.IsNullOrEmpty(rotation))
        {
            filters.Add($"[{videoLabel}]{rotation}[vr]");
            videoLabel = "vr";
        }

        if (includeAudio)
        {
            filters.Add($"[{audioLabel}]volume={Number(volume)}[ar]");
            audioLabel = "ar";
        }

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
        Add("-i");
        Add(inputPath);
        Add("-filter_complex");
        Add(string.Join(";", filters));
        Add("-map");
        Add($"[{videoLabel}]");
        if (includeAudio)
        {
            Add("-map");
            Add($"[{audioLabel}]");
        }
        else
        {
            Add("-an");
        }

        Add("-c:v");
        Add("libx264");
        Add("-preset");
        Add("veryfast");
        Add("-crf");
        Add("16");
        Add("-pix_fmt");
        Add("yuv420p");
        if (includeAudio)
        {
            Add("-c:a");
            Add("aac");
            Add("-b:a");
            Add("192k");
        }

        Add("-movflags");
        Add("+faststart");
        Add("-progress");
        Add("pipe:1");
        Add("-nostats");
        Add(outputPath);

        AppLog.Write("Video export: " + string.Join(" ", info.ArgumentList.Select(Quote)));
        using var process = new Process { StartInfo = info };
        process.Start();
        ChildProcessJob.Track(process);

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var progressTask = ReadProgressAsync(process, totalSeconds, progress, cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await progressTask;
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
        return new ExportAttempt(process.ExitCode, stderr);
    }

    private static async Task ReadProgressAsync(Process process, double totalSeconds,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
        {
            if (progress == null || totalSeconds <= 0)
                continue;

            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line["out_time_us=".Length..], NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var microseconds))
            {
                var seconds = microseconds / 1_000_000d;
                progress.Report(Math.Clamp(seconds / totalSeconds, 0, 0.99));
            }
            else if (line.Equals("progress=end", StringComparison.Ordinal))
            {
                progress.Report(1);
            }
        }
    }

    private static async Task<bool> HasAudioAsync(string ffmpeg, string inputPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var info = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            info.ArgumentList.Add("-hide_banner");
            info.ArgumentList.Add("-i");
            info.ArgumentList.Add(inputPath);

            using var process = new Process { StartInfo = info };
            process.Start();
            ChildProcessJob.Track(process);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var error = await errorTask;
            return error.Contains("Audio:", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Если проверка не удалась, пробуем сохранить со звуком.
            return true;
        }
    }

    private static bool LooksLikeAudioFailure(string stderr) =>
        stderr.Contains("aost", StringComparison.OrdinalIgnoreCase) ||
        stderr.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
        stderr.Contains("no packets", StringComparison.OrdinalIgnoreCase) ||
        stderr.Contains("encoder before EOF", StringComparison.OrdinalIgnoreCase);

    private static string RotationFilter(int degrees) => degrees switch
    {
        90 => "transpose=1",
        180 => "hflip,vflip",
        270 => "transpose=2",
        _ => string.Empty
    };

    private static string Number(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Quote(string value) =>
        value.Contains(' ') || value.Contains(';') ? $"\"{value}\"" : value;

    private sealed record ExportAttempt(int ExitCode, string Stderr);
}
