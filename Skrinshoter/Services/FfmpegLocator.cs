using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SkrinshoterClone.Services;

public static class FfmpegLocator
{
    private static string? _cachedPath;
    private static readonly object Sync = new();

    public static string Resolve(string configuredPath)
    {
        lock (Sync)
        {
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                if (File.Exists(configuredPath))
                    return configuredPath;

                var candidate = Path.Combine(configuredPath, "ffmpeg.exe");
                if (File.Exists(candidate))
                    return candidate;
            }

            if (_cachedPath != null && File.Exists(_cachedPath))
                return _cachedPath;

            // FFmpeg, положенный рядом с приложением установщиком.
            foreach (var local in new[]
                     {
                         Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
                         Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe")
                     })
            {
                if (File.Exists(local))
                    return _cachedPath = local;
            }

            var envPath = Environment.GetEnvironmentVariable("FFMPEG_PATH");
            if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
                return _cachedPath = envPath;

            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                         .Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var exe = Path.Combine(dir.Trim(), "ffmpeg.exe");
                    if (File.Exists(exe))
                        return _cachedPath = exe;
                }
                catch
                {
                    // Некорректная запись в PATH — пропускаем.
                }
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var wingetRoot = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
            var wingetExe = FindUnder(wingetRoot);
            if (wingetExe != null)
                return _cachedPath = wingetExe;

            foreach (var root in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                     })
            {
                var exe = FindUnder(Path.Combine(root, "ffmpeg"));
                if (exe != null)
                    return _cachedPath = exe;
            }

            throw new FileNotFoundException(
                "ffmpeg.exe не найден. Установите FFmpeg или укажите путь к ffmpeg.exe в настройках (вкладка «Видео»).");
        }
    }

    private static string? FindUnder(string root)
    {
        if (!Directory.Exists(root))
            return null;

        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 6
            };
            return Directory.EnumerateFiles(root, "ffmpeg.exe", options).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static async Task<IReadOnlyList<string>> ListAudioDevicesAsync(string ffmpegPath)
    {
        var result = new List<string>();
        var info = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" })
            info.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(info);
            if (process == null)
                return result;
            ChildProcessJob.Track(process);

            // Читаем оба потока и ждём завершения, но не позволяем зависнуть
            // запуску записи, если драйвер DirectShow не отвечает.
            var stderrTask = process.StandardError.ReadToEndAsync();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var exitTask = process.WaitForExitAsync();
            var allTask = Task.WhenAll(stderrTask, stdoutTask, exitTask);
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(3));
            var completed = await Task.WhenAny(allTask, timeoutTask);

            if (completed == timeoutTask)
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(true);
                }
                catch
                {
                    // ignore
                }

                try
                {
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // ignore
                }
            }

            var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
            foreach (Match match in Regex.Matches(stderr, "\"([^\"]+)\"\\s*\\(audio\\)"))
            {
                var name = match.Groups[1].Value.Trim();
                if (name.Length > 0 && !result.Contains(name, StringComparer.OrdinalIgnoreCase))
                    result.Add(name);
            }
        }
        catch
        {
            // Список устройств не критичен: запись без звука остаётся доступной.
        }

        return result;
    }

    /// <summary>
    /// Исправляет имена устройств, сохранённые прежней версией как UTF-8,
    /// прочитанный в кодировке Windows-1251.
    /// </summary>
    public static string RepairDeviceName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value ?? string.Empty;

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var repaired = Encoding.UTF8.GetString(Encoding.GetEncoding(1251).GetBytes(value));
            return string.IsNullOrWhiteSpace(repaired) ? value : repaired;
        }
        catch
        {
            return value;
        }
    }

    public static string? FindProbe(string ffmpegPath)
    {
        var dir = Path.GetDirectoryName(ffmpegPath);
        if (string.IsNullOrWhiteSpace(dir))
            return null;
        var probe = Path.Combine(dir, "ffprobe.exe");
        return File.Exists(probe) ? probe : null;
    }
}
