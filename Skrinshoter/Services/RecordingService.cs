using System.Diagnostics;
using System.Text;
using System.Windows;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Services;

/// <summary>
/// Запись экрана через FFmpeg/gdigrab. Пауза реализована сегментами: при паузе текущий
/// сегмент закрывается, при продолжении начинается новый, при остановке сегменты склеиваются.
/// </summary>
public sealed class RecordingService : IDisposable
{
    private readonly StringBuilder _log = new();
    private readonly List<string> _segments = new();
    private readonly Stopwatch _activeWatch = new();
    private Process? _process;
    private AppSettings? _settings;
    private Rect _area;
    private string? _outputPath;
    private string? _tempDir;
    private TimeSpan _accumulated;
    private int _failedStartAttempts;
    private string _microphoneDevice = string.Empty;
    private string _systemAudioDevice = string.Empty;

    public bool IsRecording { get; private set; }
    public bool IsPaused { get; private set; }
    public string? OutputPath => _outputPath;
    public string Log => _log.ToString();

    public RecordingService()
    {
        CleanupStaleTemp();
    }

    private static void CleanupStaleTemp()
    {
        try
        {
            var root = Path.Combine(Path.GetTempPath(), "Skrinshoter");
            if (!Directory.Exists(root))
                return;

            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                try
                {
                    // После аварийного завершения в %TEMP% могли остаться фрагменты записи.
                    if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddHours(-24))
                        Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Занятый или недоступный каталог пропускаем.
                }
            }
        }
        catch
        {
            // Очистка временных файлов не должна мешать запуску.
        }
    }

    public TimeSpan Elapsed => _accumulated + (_activeWatch.IsRunning ? _activeWatch.Elapsed : TimeSpan.Zero);

    public event EventHandler? StateChanged;

    public async Task StartAsync(Rect areaPixels, string outputPath, AppSettings settings)
    {
        if (IsRecording)
            throw new InvalidOperationException("Запись уже идёт.");

        _settings = settings;
        _area = NormalizeArea(areaPixels);
        _outputPath = outputPath;
        _tempDir = Path.Combine(Path.GetTempPath(), "Skrinshoter", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _segments.Clear();
        _accumulated = TimeSpan.Zero;
        _failedStartAttempts = 0;
        _log.Clear();

        await PrepareAudioDevicesAsync();
        await StartSegmentAsyncWithCleanupAsync();
        IsRecording = true;
        IsPaused = false;
        _activeWatch.Restart();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task PrepareAudioDevicesAsync()
    {
        var settings = _settings!;
        var configuredMic = settings.MicrophoneDevice?.Trim() ?? string.Empty;
        var configuredSystem = settings.SystemAudioDevice?.Trim() ?? string.Empty;
        _microphoneDevice = string.Empty;
        _systemAudioDevice = string.Empty;

        if (configuredMic.Length == 0 && configuredSystem.Length == 0)
            return;

        try
        {
            var ffmpeg = FfmpegLocator.Resolve(settings.FfmpegPath);
            var devices = await FfmpegLocator.ListAudioDevicesAsync(ffmpeg);
            AppLog.Write($"Recording audio: {devices.Count} device(s) found.");
            if (devices.Count == 0)
            {
                _log.AppendLine("Аудио: FFmpeg не вернул список устройств, запись пойдёт без звука.");
                AppLog.Write("Recording audio: device list is empty; recording without audio.");
                return;
            }

            _microphoneDevice = MatchAudioDevice(configuredMic, devices);
            _systemAudioDevice = MatchAudioDevice(configuredSystem, devices);

            if (configuredMic.Length > 0 && _microphoneDevice.Length == 0)
            {
                _log.AppendLine($"Аудио: микрофон «{configuredMic}» не найден.");
                AppLog.Write($"Recording audio: microphone not found: {configuredMic}");
            }

            if (configuredSystem.Length > 0 && _systemAudioDevice.Length == 0)
            {
                _log.AppendLine($"Аудио: устройство «{configuredSystem}» не найдено.");
                AppLog.Write($"Recording audio: system device not found: {configuredSystem}");
            }

            // Сохраняем исправленные имена в памяти; при следующем «Сохранить» они
            // попадут в settings.json без кракозябр.
            settings.MicrophoneDevice = _microphoneDevice;
            settings.SystemAudioDevice = _systemAudioDevice;
        }
        catch (Exception ex)
        {
            _microphoneDevice = string.Empty;
            _systemAudioDevice = string.Empty;
            _log.AppendLine("Аудио: не удалось проверить устройства — " + ex.Message);
            AppLog.Write("Recording audio validation: " + ex.Message);
        }
    }

    private static string MatchAudioDevice(string configured, IReadOnlyList<string> devices)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return string.Empty;

        var direct = devices.FirstOrDefault(device =>
            string.Equals(device, configured, StringComparison.OrdinalIgnoreCase));
        if (direct != null)
            return direct;

        var repaired = FfmpegLocator.RepairDeviceName(configured);
        return devices.FirstOrDefault(device =>
                   string.Equals(device, repaired, StringComparison.OrdinalIgnoreCase))
               ?? string.Empty;
    }

    public async Task PauseAsync()
    {
        if (!IsRecording || IsPaused)
            return;

        await StopSegmentAsync();
        AccumulateElapsed();
        IsPaused = true;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ResumeAsync()
    {
        if (!IsRecording || !IsPaused)
            return;

        await StartSegmentAsync();
        _activeWatch.Restart();
        IsPaused = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task TogglePauseAsync()
    {
        if (IsPaused)
            await ResumeAsync();
        else
            await PauseAsync();
    }

    public async Task<string> StopAsync()
    {
        if (!IsRecording)
            return _outputPath ?? string.Empty;

        await StopSegmentAsync();
        AccumulateElapsed();
        IsRecording = false;
        _activeWatch.Reset();

        try
        {
            var final = await FinalizeAsync();
            return final;
        }
        finally
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task CancelAsync()
    {
        if (!IsRecording)
            return;

        await StopSegmentAsync();
        AccumulateElapsed();
        IsRecording = false;
        IsPaused = false;
        _activeWatch.Reset();
        CleanupTemp();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task StartSegmentAsyncWithCleanupAsync()
    {
        try
        {
            await StartSegmentAsync();
        }
        catch
        {
            CleanupTemp();
            throw;
        }
    }

    private async Task StartSegmentAsync()
    {
        if (_settings == null || _tempDir == null)
            throw new InvalidOperationException("Запись не сконфигурирована.");

        var ffmpeg = FfmpegLocator.Resolve(_settings.FfmpegPath);
        var segment = Path.Combine(_tempDir, $"segment{_segments.Count:000}.mp4");
        _segments.Add(segment);

        var info = BuildFfmpegStartInfo(ffmpeg, segment, _settings);
        var process = new Process { StartInfo = info };
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                lock (_log)
                    _log.AppendLine(args.Data);
            }
        };

        process.Start();
        ChildProcessJob.Track(process);
        process.BeginErrorReadLine();
        _process = process;

        // Ждём, пока FFmpeg начнёт отдавать прогресс: аудиоустройство может
        // открываться 1–2 секунды, и таймер записи не должен убегать вперёд.
        var firstOutputTask = WaitForFirstOutputAsync(process, TimeSpan.FromSeconds(5));
        var exitTask = process.WaitForExitAsync();
        var completed = await Task.WhenAny(firstOutputTask, exitTask);
        if (completed == exitTask || process.HasExited)
        {
            _failedStartAttempts++;
            var tail = TailLog();
            _segments.Remove(segment);
            _process = null;
            throw new InvalidOperationException(
                "FFmpeg завершился при старте записи." +
                (string.IsNullOrWhiteSpace(tail) ? string.Empty : Environment.NewLine + tail));
        }

        if (!await firstOutputTask)
        {
            // -progress недоступен или FFmpeg долго не отдаёт данные — даём
            // захвату короткую дополнительную паузу и продолжаем.
            await Task.Delay(300);
            if (process.HasExited)
            {
                _failedStartAttempts++;
                var tail = TailLog();
                _segments.Remove(segment);
                _process = null;
                throw new InvalidOperationException(
                    "FFmpeg завершился при старте записи." +
                    (string.IsNullOrWhiteSpace(tail) ? string.Empty : Environment.NewLine + tail));
            }
        }
    }

    private static async Task<bool> WaitForFirstOutputAsync(Process process, TimeSpan timeout)
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Читаем stdout до конца: -progress пишет туда постоянно, и если
        // перестать читать, FFmpeg может заблокироваться на переполненном канале.
        _ = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (!started.Task.IsCompleted &&
                        line.StartsWith("frame=", StringComparison.Ordinal))
                    {
                        started.TrySetResult(true);
                    }
                }
            }
            catch
            {
                // Процесс завершился или поток закрылся.
            }
            finally
            {
                started.TrySetResult(false);
            }
        });

        var delay = Task.Delay(timeout);
        var completed = await Task.WhenAny(started.Task, delay).ConfigureAwait(false);
        return completed == started.Task && await started.Task.ConfigureAwait(false);
    }

    private ProcessStartInfo BuildFfmpegStartInfo(string ffmpeg, string output, AppSettings settings)
    {
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };

        var args = info.ArgumentList;
        void Add(params string[] values)
        {
            foreach (var value in values)
                args.Add(value);
        }

        Add("-hide_banner", "-loglevel", "error", "-y", "-progress", "pipe:1", "-nostats");

        // Аудио открываем до gdigrab. Инициализация dshow занимает 1–2 секунды;
        // если видео захватывать первым, в начале записи образуется разрыв
        // и первые кадры выглядят как чёрный экран.
        var audioInputs = new List<string>();
        var inputIndex = 0;
        if (!string.IsNullOrWhiteSpace(_microphoneDevice))
        {
            Add("-f", "dshow", "-i", $"audio={_microphoneDevice}");
            audioInputs.Add($"{inputIndex}:a:0");
            inputIndex++;
        }

        if (!string.IsNullOrWhiteSpace(_systemAudioDevice) &&
            !string.Equals(_systemAudioDevice, _microphoneDevice, StringComparison.OrdinalIgnoreCase))
        {
            Add("-f", "dshow", "-i", $"audio={_systemAudioDevice}");
            audioInputs.Add($"{inputIndex}:a:0");
            inputIndex++;
        }

        Add("-f", "gdigrab", "-framerate", settings.VideoFps.ToString(),
            "-draw_mouse", settings.CaptureCursorVideo ? "1" : "0");

        var virtualRect = new ScreenCaptureService().GetVirtualScreenRect();
        var isFullDesktop = Math.Abs(_area.X - virtualRect.X) < 2 &&
                            Math.Abs(_area.Y - virtualRect.Y) < 2 &&
                            Math.Abs(_area.Width - virtualRect.Width) < 2 &&
                            Math.Abs(_area.Height - virtualRect.Height) < 2;

        if (!isFullDesktop)
        {
            Add("-offset_x", ((int)Math.Round(_area.X)).ToString());
            Add("-offset_y", ((int)Math.Round(_area.Y)).ToString());
            Add("-video_size", $"{(int)_area.Width}x{(int)_area.Height}");
        }

        Add("-i", "desktop");
        var videoInput = inputIndex;

        var quality = QualityPresets.VideoFor(settings.VideoQuality);
        Add("-c:v", "libx264", "-preset", quality.X264Preset, "-crf", quality.Crf.ToString(),
            "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
            "-pix_fmt", "yuv420p");

        if (audioInputs.Count == 1)
        {
            Add("-map", $"{videoInput}:v:0", "-map", audioInputs[0],
                "-c:a", "aac", "-b:a", quality.AudioBitrate);
        }
        else if (audioInputs.Count >= 2)
        {
            Add("-filter_complex",
                $"[{audioInputs[0]}][{audioInputs[1]}]amix=inputs=2:duration=longest[aout]",
                "-map", $"{videoInput}:v:0", "-map", "[aout]",
                "-c:a", "aac", "-b:a", quality.AudioBitrate);
        }
        else
        {
            Add("-map", $"{videoInput}:v:0");
        }

        Add("-movflags", "+faststart", output);
        return info;
    }

    private async Task StopSegmentAsync()
    {
        var process = _process;
        _process = null;
        if (process == null)
            return;

        try
        {
            if (!process.HasExited)
            {
                try
                {
                    await process.StandardInput.WriteLineAsync("q");
                    await process.StandardInput.FlushAsync();
                }
                catch
                {
                    // stdin может быть уже закрыт.
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    await process.WaitForExitAsync(cts.Token);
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

                    await process.WaitForExitAsync();
                }
            }
        }
        finally
        {
            process.Dispose();
        }
    }

    private async Task<string> FinalizeAsync()
    {
        if (_segments.Count == 0)
            throw new InvalidOperationException("Не записано ни одного фрагмента.");

        Directory.CreateDirectory(Path.GetDirectoryName(_outputPath!) ?? ".");
        string source;

        if (_segments.Count == 1)
        {
            source = _segments[0];
        }
        else
        {
            source = await ConcatenateAsync();
        }

        var length = new FileInfo(source).Length;
        if (length <= 0)
            throw new InvalidOperationException("Получился пустой видеофайл.");

        File.Move(source, _outputPath!, overwrite: true);
        CleanupTemp();
        return _outputPath!;
    }

    private async Task<string> ConcatenateAsync()
    {
        var listPath = Path.Combine(_tempDir!, "segments.txt");
        var lines = _segments.Select(path =>
            $"file '{path.Replace("\\", "/").Replace("'", "'\\''")}'");
        await File.WriteAllLinesAsync(listPath, lines);

        var joined = Path.Combine(_tempDir!, "joined.mp4");
        var ffmpeg = FfmpegLocator.Resolve(_settings!.FfmpegPath);
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var arg in new[]
                 {
                     "-hide_banner", "-loglevel", "error", "-y", "-f", "concat", "-safe", "0",
                     "-i", listPath, "-c", "copy", "-movflags", "+faststart", joined
                 })
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Не удалось запустить FFmpeg.");
        ChildProcessJob.Track(process);
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0 || !File.Exists(joined))
        {
            throw new InvalidOperationException("Не удалось склеить фрагменты записи." +
                                                (string.IsNullOrWhiteSpace(stderr) ? string.Empty : Environment.NewLine + stderr));
        }

        return joined;
    }

    private void AccumulateElapsed()
    {
        if (_activeWatch.IsRunning)
        {
            _accumulated += _activeWatch.Elapsed;
            _activeWatch.Reset();
        }
    }

    private Rect NormalizeArea(Rect area)
    {
        var x = (int)Math.Round(area.X);
        var y = (int)Math.Round(area.Y);
        var w = Math.Max(16, ((int)Math.Round(area.Width)) & ~1);
        var h = Math.Max(16, ((int)Math.Round(area.Height)) & ~1);
        return new Rect(x, y, w, h);
    }

    private string TailLog()
    {
        lock (_log)
        {
            var text = _log.ToString().Trim();
            if (text.Length <= 1500)
                return text;
            return text[^1500..];
        }
    }

    private void CleanupTemp()
    {
        if (_tempDir == null)
            return;

        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Временные файлы удалим при следующем запуске ОС.
        }

        _tempDir = null;
        _segments.Clear();
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(true);
        }
        catch
        {
            // ignore
        }

        _process?.Dispose();
        _process = null;
        CleanupTemp();
    }
}
