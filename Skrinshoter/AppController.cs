using System.IO;
using System.Media;
using System.Windows;
using SkrinshoterClone.Models;
using SkrinshoterClone.Services;
using SkrinshoterClone.Views;

namespace SkrinshoterClone;

/// <summary>
/// Связывает горячие клавиши, трей, захват экрана, редактор и запись видео.
/// </summary>
public sealed class AppController : IDisposable
{
    private readonly SettingsService _settings;
    private readonly ScreenCaptureService _capture;
    private readonly RecordingService _recording;
    private readonly TrayService _tray;
    private readonly HotkeyService _hotkeys;

    private bool _busy;
    private RecordingControlWindow? _recordingWindow;
    private RecordingAreaBorderWindow? _areaBorder;
    private SettingsWindow? _settingsWindow;
    private FloatingLauncherWindow? _floatingWindow;
    private string? _lastVideoPath;

    public AppController(
        SettingsService settings,
        ScreenCaptureService capture,
        RecordingService recording,
        TrayService tray,
        HotkeyService hotkeys)
    {
        _settings = settings;
        _capture = capture;
        _recording = recording;
        _tray = tray;
        _hotkeys = hotkeys;
    }

    public void Initialize()
    {
        _tray.NotificationsEnabled = _settings.Current.ShowNotifications;
        Middleware();

        _settings.Changed += (_, _) => ApplySettings();
        ApplySettings(showFailures: true);
        ShowFloatingPanel();
    }

    private static T Track<T>(T window) where T : Window
    {
        window.Closed += (_, _) => MemoryTrimmer.Schedule();
        return window;
    }

    private void Middleware()
    {
        _tray.RegionScreenshotRequested += (_, _) => OnUi(() => _ = MakeRegionScreenshotAsync(fromTray: true));
        _tray.ActiveWindowScreenshotRequested += (_, _) => OnUi(() => _ = MakeWindowScreenshotAsync(fromTray: true));
        _tray.WindowPickerScreenshotRequested += (_, _) => OnUi(() => _ = MakeWindowPickerScreenshotAsync(fromTray: true));
        _tray.ScreenScreenshotRequested += (_, _) => OnUi(() => _ = MakeFullScreenScreenshotAsync(fromTray: true));
        _tray.OpenImageInEditorRequested += (_, _) => OnUi(() => OpenImageInEditor());
        _tray.RecordAreaRequested += (_, _) => OnUi(() => _ = ToggleRecordingAsync(fullScreen: false, fromTray: true));
        _tray.RecordScreenRequested += (_, _) => OnUi(() => _ = ToggleRecordingAsync(fullScreen: true, fromTray: true));
        _tray.PauseRecordingRequested += (_, _) => OnUi(() => _ = TogglePauseAsync());
        _tray.EditVideoRequested += (_, _) => OnUi(() => ShowVideoEditor());
        _tray.EditLastVideoRequested += (_, _) => OnUi(() => ShowVideoEditor(_lastVideoPath));
        _tray.ScreenshotQualityRequested += (_, key) => OnUi(() => ApplyScreenshotQuality(key));
        _tray.VideoQualityRequested += (_, name) => OnUi(() => ApplyVideoQuality(name));
        _tray.ScreenshotQualitySettingsRequested += (_, _) => OnUi(() => _ = ShowSettingsAsync(initialTab: 1));
        _tray.VideoQualitySettingsRequested += (_, _) => OnUi(() => _ = ShowSettingsAsync(initialTab: 2));
        _tray.SettingsRequested += (_, _) => OnUi(() => _ = ShowSettingsAsync());
        _tray.FloatingPanelRequested += (_, _) => OnUi(ToggleFloatingPanel);
        _tray.HotkeysSettingsRequested += (_, _) => OnUi(() => _ = ShowSettingsAsync(openHotkeys: true));
        _tray.OpenScreenshotsFolderRequested += (_, _) => OnUi(() => ScreenshotSaver.OpenFolder(_settings.Current.ScreenshotsPath));
        _tray.OpenVideosFolderRequested += (_, _) => OnUi(() => ScreenshotSaver.OpenFolder(_settings.Current.VideoSavePath));
        _tray.AboutRequested += (_, _) => OnUi(ShowAbout);
        _tray.ExitRequested += (_, _) => OnUi(() => _ = ExitAsync());

        _hotkeys.HotkeyPressed += (_, action) => OnUi(() => HandleHotkey(action));
        _recording.StateChanged += (_, _) => OnUi(HandleRecordingStateChanged);
    }

    private void HandleRecordingStateChanged()
    {
        if (!_recording.IsRecording)
        {
            CloseAreaBorder();
            _tray.SetRecordingState(false, false);
            RestoreFloatingPanel();
            return;
        }

        _areaBorder?.SetPaused(_recording.IsPaused);
        _tray.SetRecordingState(true, _recording.IsPaused);
    }

    private void HandleHotkey(string action)
    {
        switch (action)
        {
            case "region":
                _ = MakeRegionScreenshotAsync();
                break;
            case "window":
                _ = MakeWindowScreenshotAsync();
                break;
            case "pick":
                _ = MakeWindowPickerScreenshotAsync();
                break;
            case "full":
                _ = MakeFullScreenScreenshotAsync();
                break;
            case "record":
                _ = ToggleRecordingAsync(fullScreen: false, fromTray: false);
                break;
            case "pause":
                _ = TogglePauseAsync();
                break;
        }
    }

    private void ApplySettings(bool showFailures = false)
    {
        var s = _settings.Current;
        ThemeService.Apply(s.Theme);
        _tray.NotificationsEnabled = s.ShowNotifications;
        AutostartService.Apply(s.AutostartOn);
        _floatingWindow?.SetIdleOpacity(s.FloatingPanelIdleOpacity);
        _tray.UpdateQualityChecks(s.ScreenshotFormat, s.JpegQuality, s.VideoQuality);

        var failures = RegisterHotkeys();
        _tray.SetTooltip(failures.Count == 0
            ? "Скриншотер"
            : "Скриншотер — клавиши заняты");

        if (showFailures && failures.Count > 0)
            NotifyHotkeyConflicts(failures);
    }

    private sealed record HotkeyFailure(string Action, string Title, string Spec, string Error);

    private List<HotkeyFailure> RegisterHotkeys()
    {
        var s = _settings.Current;
        var failures = new List<HotkeyFailure>();

        Register("region", s.HotkeyRegionScreenshot, "Скриншот области", failures);
        Register("window", s.HotkeyActiveWindowScreenshot, "Скриншот окна", failures);
        Register("pick", s.HotkeyWindowPicker, "Скриншот с выбором окна", failures);
        Register("full", s.HotkeyFullScreenshot, "Скриншот экрана", failures);
        Register("record", s.HotkeyRecordVideo, "Запись видео", failures);
        Register("pause", s.HotkeyPauseVideo, "Пауза записи", failures);

        foreach (var failure in failures)
            AppLog.Write($"Hotkey: {failure.Title} ({HotkeyService.Format(failure.Spec)}) — {failure.Error}");

        return failures;
    }

    private void Register(string action, string spec, string title, List<HotkeyFailure> failures)
    {
        if (!_hotkeys.Register(action, spec, out var error) && !string.IsNullOrWhiteSpace(error))
            failures.Add(new HotkeyFailure(action, title, spec, error));
    }

    private void NotifyHotkeyConflicts(IReadOnlyList<HotkeyFailure> failures)
    {
        if (failures.Count == 0)
            return;

        var names = string.Join(", ", failures.Take(3).Select(f =>
            $"{f.Title} ({HotkeyService.Format(f.Spec)})"));
        if (failures.Count > 3)
            names += $" и ещё {failures.Count - 3}";

        _tray.Notify(
            "Клавиши уже заняты",
            $"{names}. Нажмите, чтобы назначить другие — запись и скриншоты доступны из меню трея.",
            () => _ = ShowSettingsAsync(openHotkeys: true));
    }

    private void ApplyScreenshotQuality(string key)
    {
        var preset = QualityPresets.FindScreenshot(key);
        if (preset == null)
            return;

        _settings.Current.ScreenshotFormat = preset.Format;
        _settings.Current.JpegQuality = preset.JpegQuality;
        _settings.Save();
    }

    private void ApplyVideoQuality(string name)
    {
        if (!QualityPresets.IsValidVideo(name))
            return;

        _settings.Current.VideoQuality = name;
        _settings.Save();
    }

    public async Task MakeRegionScreenshotAsync(bool fromTray = false)
    {
        if (_busy)
            return;
        _busy = true;
        HideFloatingPanel();
        try
        {
            if (fromTray)
                await Task.Delay(350);
            await ApplyDelayAsync();

            var background = _capture.CaptureVirtualScreen(_settings.Current.CaptureCursor);
            var overlay = Track(new OverlayWindow(background, false, _settings.Current));
            if (overlay.ShowDialog() != true)
                return;

            var image = ScreenCaptureService.Crop(background, overlay.SelectedRegionPixels);
            HandleScreenshot(image);
        }
        catch (Exception ex)
        {
            ReportError("Не удалось сделать скриншот", ex);
        }
        finally
        {
            RestoreFloatingPanel();
            _busy = false;
        }
    }

    public async Task MakeWindowScreenshotAsync(bool fromTray = false)
    {
        if (_busy)
            return;
        _busy = true;
        HideFloatingPanel();
        try
        {
            if (fromTray)
                await Task.Delay(450);
            await ApplyDelayAsync();

            var (image, _) = _capture.CaptureForegroundWindow(_settings.Current.CaptureCursor);
            HandleScreenshot(image);
        }
        catch (Exception ex)
        {
            ReportError("Не удалось сделать скриншот окна", ex);
        }
        finally
        {
            RestoreFloatingPanel();
            _busy = false;
        }
    }

    public async Task MakeWindowPickerScreenshotAsync(bool fromTray = false)
    {
        if (_busy)
            return;
        _busy = true;
        HideFloatingPanel();
        try
        {
            if (fromTray)
                await Task.Delay(350);
            await ApplyDelayAsync();

            var virtualRect = _capture.GetVirtualScreenRect();
            var background = _capture.CaptureVirtualScreen(_settings.Current.CaptureCursor);
            var picker = Track(new WindowPickerWindow(background, virtualRect));
            if (picker.ShowDialog() != true)
                return;

            var target = picker.TargetRectPixels;
            var crop = new Int32Rect(
                (int)Math.Round(target.X - virtualRect.X),
                (int)Math.Round(target.Y - virtualRect.Y),
                Math.Max(1, (int)Math.Round(target.Width)),
                Math.Max(1, (int)Math.Round(target.Height)));

            var image = ScreenCaptureService.Crop(background, crop);
            HandleScreenshot(image);
        }
        catch (Exception ex)
        {
            ReportError("Не удалось сделать скриншот окна", ex);
        }
        finally
        {
            RestoreFloatingPanel();
            _busy = false;
        }
    }

    public async Task MakeFullScreenScreenshotAsync(bool fromTray = false)
    {
        if (_busy)
            return;
        _busy = true;
        HideFloatingPanel();
        try
        {
            if (fromTray)
                await Task.Delay(350);
            await ApplyDelayAsync();

            var (image, _) = _capture.CaptureActiveMonitor(_settings.Current.CaptureCursor);
            HandleScreenshot(image);
        }
        catch (Exception ex)
        {
            ReportError("Не удалось сделать скриншот экрана", ex);
        }
        finally
        {
            RestoreFloatingPanel();
            _busy = false;
        }
    }

    private async Task ApplyDelayAsync()
    {
        var seconds = _settings.Current.CaptureDelaySeconds;
        if (seconds > 0)
            await Task.Delay(TimeSpan.FromSeconds(seconds));
    }

    public void OpenImageInEditor(string? path = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Открыть изображение в редакторе",
                Filter = "Изображения (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|Все файлы (*.*)|*.*"
            };
            if (dialog.ShowDialog() != true)
                return;
            path = dialog.FileName;
        }

        if (!File.Exists(path))
            return;

        try
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();

            var editor = Track(new EditorWindow(bitmap, _settings.Current));
            editor.Show();
            editor.Activate();
        }
        catch (Exception ex)
        {
            ReportError("Не удалось открыть изображение", ex);
        }
    }

    private void OpenEditorFromClipboard()
    {
        var image = ScreenshotSaver.TryGetClipboardImage();
        if (image == null)
            return;

        var editor = Track(new EditorWindow(image, _settings.Current));
        editor.Show();
        editor.Activate();
    }

    private void HandleScreenshot(System.Windows.Media.Imaging.BitmapSource image)
    {
        var settings = _settings.Current;
        string? savedPath = null;
        var copied = false;

        if (settings.SaveScreenshotToFolder)
        {
            try
            {
                savedPath = ScreenshotSaver.Save(image, settings);
            }
            catch (Exception ex)
            {
                ReportError("Не удалось сохранить скриншот", ex);
            }
        }

        if (settings.CopyScreenshotToClipboard)
            copied = ScreenshotSaver.TryCopyToClipboard(image);

        if (settings.OpenEditorAfterCapture)
        {
            var editor = Track(new EditorWindow(image, settings));
            editor.Show();
            editor.Activate();
            return;
        }

        if (settings.PlaySound)
            SystemSounds.Asterisk.Play();

        var details = new List<string>();
        if (savedPath != null)
            details.Add(Path.GetFileName(savedPath));
        if (copied)
            details.Add("скопировано в буфер");

        if (details.Count == 0)
            return;

        _tray.Notify(
            savedPath != null ? "Скриншот сохранён" : "Скриншот скопирован",
            string.Join(" · ", details),
            savedPath != null ? () => ScreenshotSaver.OpenFile(savedPath) : null);
    }

    public async Task ToggleRecordingAsync(bool fullScreen, bool fromTray)
    {
        if (_recording.IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        if (_busy)
            return;
        _busy = true;
        HideFloatingPanel();
        try
        {
            if (fromTray)
                await Task.Delay(350);

            Rect area;
            if (fullScreen)
            {
                area = _capture.GetVirtualScreenRect();
            }
            else
            {
                var background = _capture.CaptureVirtualScreen(_settings.Current.CaptureCursor);
                var overlay = Track(new OverlayWindow(background, true, _settings.Current));
                if (overlay.ShowDialog() != true)
                    return;

                var px = overlay.SelectedRegionPixels;
                var virtualRect = _capture.GetVirtualScreenRect();
                area = new Rect(virtualRect.X + px.X, virtualRect.Y + px.Y, px.Width, px.Height);
            }

            var path = BuildVideoPath();
            ShowAreaBorder(area);

            try
            {
                await _recording.StartAsync(area, path, _settings.Current);
            }
            catch
            {
                CloseAreaBorder();
                throw;
            }

            var window = Track(new RecordingControlWindow(_recording, path, area));
            _recordingWindow = window;
            window.Finished += OnRecordingFinished;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_recordingWindow, window))
                    _recordingWindow = null;
            };
            window.Show();
            _tray.SetRecordingState(true, _recording.IsPaused);

            if (_settings.Current.PlaySound)
                SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            ReportError("Не удалось начать запись", ex);
        }
        finally
        {
            if (!_recording.IsRecording)
                RestoreFloatingPanel();
            _busy = false;
        }
    }

    public async Task StopRecordingAsync()
    {
        if (_recordingWindow != null)
        {
            await _recordingWindow.StopAndCloseAsync();
            return;
        }

        if (!_recording.IsRecording)
            return;

        try
        {
            var path = await _recording.StopAsync();
            CloseAreaBorder();
            _tray.SetRecordingState(false, false);
            NotifyVideoSaved(path);
        }
        catch (Exception ex)
        {
            CloseAreaBorder();
            _tray.SetRecordingState(false, false);
            ReportError("Не удалось сохранить запись", ex);
        }
    }

    private async Task TogglePauseAsync()
    {
        if (!_recording.IsRecording)
            return;

        try
        {
            await _recording.TogglePauseAsync();
            _tray.SetRecordingState(true, _recording.IsPaused);
        }
        catch (Exception ex)
        {
            ReportError("Не удалось поставить запись на паузу", ex);
        }
    }

    private void OnRecordingFinished(object? sender, RecordingFinishedEventArgs e)
    {
        CloseAreaBorder();
        _tray.SetRecordingState(false, false);
        if (e.Error != null)
        {
            ReportError("Ошибка записи видео", new Exception(e.Error));
            return;
        }

        if (e.Canceled)
        {
            _tray.Notify("Запись отменена", "Видеофайл удалён.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(e.Path))
        {
            if (_settings.Current.PlaySound)
                SystemSounds.Asterisk.Play();
            NotifyVideoSaved(e.Path);
        }
    }

    private void NotifyVideoSaved(string path)
    {
        _lastVideoPath = path;
        _tray.SetLastVideoAvailable(true);
        _tray.Notify(
            "Запись сохранена",
            Path.GetFileName(path) + " — нажмите, чтобы обрезать",
            () => ShowVideoEditor(path));
    }

    private void HideFloatingPanel()
    {
        if (_floatingWindow is { IsVisible: true })
            _floatingWindow.Hide();
    }

    private void RestoreFloatingPanel()
    {
        if (_floatingWindow is not { IsVisible: false } || _recording.IsRecording)
            return;

        try
        {
            _floatingWindow.Show();
        }
        catch
        {
            _floatingWindow = null;
        }
    }

    private void ToggleFloatingPanel()
    {
        if (_floatingWindow is { IsVisible: true })
        {
            if (_floatingWindow.IsCollapsed)
                _floatingWindow.Expand();
            else
            {
                _floatingWindow.Close();
                _floatingWindow = null;
            }

            return;
        }

        ShowFloatingPanel();
    }

    private void ShowFloatingPanel()
    {
        if (_floatingWindow != null)
        {
            _floatingWindow.Expand();
            _floatingWindow.Show();
            _floatingWindow.Activate();
            return;
        }

        var panel = Track(new FloatingLauncherWindow());
        panel.SetIdleOpacity(_settings.Current.FloatingPanelIdleOpacity);
        panel.RegionScreenshotRequested += (_, _) => OnUi(() => _ = MakeRegionScreenshotAsync(fromTray: true));
        panel.WindowScreenshotRequested += (_, _) => OnUi(() => _ = MakeWindowScreenshotAsync(fromTray: true));
        panel.WindowPickerRequested += (_, _) => OnUi(() => _ = MakeWindowPickerScreenshotAsync(fromTray: true));
        panel.ScreenScreenshotRequested += (_, _) => OnUi(() => _ = MakeFullScreenScreenshotAsync(fromTray: true));
        panel.EditorRequested += (_, _) => OnUi(OpenEditorFromClipboard);
        panel.RecordAreaRequested += (_, _) => OnUi(() => _ = ToggleRecordingAsync(fullScreen: false, fromTray: true));
        panel.RecordScreenRequested += (_, _) => OnUi(() => _ = ToggleRecordingAsync(fullScreen: true, fromTray: true));
        panel.SettingsRequested += (_, _) => OnUi(() => _ = ShowSettingsAsync());
        panel.Closed += (_, _) =>
        {
            if (ReferenceEquals(_floatingWindow, panel))
                _floatingWindow = null;
        };
        _floatingWindow = panel;
        panel.Show();
    }

    public void ShowVideoEditor(string? path = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Выберите видео для редактирования",
                Filter = "Видео (*.mp4)|*.mp4|Все файлы (*.*)|*.*"
            };
            if (dialog.ShowDialog() != true)
                return;
            path = dialog.FileName;
        }

        try
        {
            var editor = Track(new VideoEditorWindow(path));
            if (editor.ShowDialog() == true && !string.IsNullOrWhiteSpace(editor.SavedPath))
            {
                var saved = editor.SavedPath;
                _tray.Notify("Фрагмент сохранён", Path.GetFileName(saved),
                    () => ScreenshotSaver.OpenFile(saved));
            }
        }
        catch (Exception ex)
        {
            ReportError("Не удалось открыть редактор видео", ex);
        }
    }

    private string BuildVideoPath()
    {
        var folder = _settings.Current.VideoSavePath;
        Directory.CreateDirectory(folder);
        var name = FileNameTemplate.Resolve(_settings.Current.VideoFileNameTemplate, DateTime.Now);
        return FileNameTemplate.EnsureUniquePath(folder, name, ".mp4");
    }

    private void ShowAreaBorder(Rect area)
    {
        var virtualRect = _capture.GetVirtualScreenRect();
        var coversWholeDesktop =
            Math.Abs(area.X - virtualRect.X) < 2 &&
            Math.Abs(area.Y - virtualRect.Y) < 2 &&
            Math.Abs(area.Width - virtualRect.Width) < 2 &&
            Math.Abs(area.Height - virtualRect.Height) < 2;

        if (coversWholeDesktop)
            return;

        CloseAreaBorder();
        _areaBorder = new RecordingAreaBorderWindow(area);
        _areaBorder.Show();
    }

    private void CloseAreaBorder()
    {
        var border = _areaBorder;
        _areaBorder = null;
        try
        {
            border?.Close();
        }
        catch
        {
            // Рамка уже могла быть закрыта.
        }
    }

    public async Task ShowSettingsAsync(bool openHotkeys = false, int initialTab = -1)
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            var existingTab = openHotkeys ? 3 : initialTab;
            if (existingTab >= 0)
                _settingsWindow.SelectTab(existingTab);
            return;
        }

        _hotkeys.Suspend();
        var saved = false;

        try
        {
            IReadOnlyList<string> devices = Array.Empty<string>();
            try
            {
                devices = await FfmpegLocator.ListAudioDevicesAsync(
                    FfmpegLocator.Resolve(_settings.Current.FfmpegPath));
            }
            catch (Exception ex)
            {
                AppLog.Write("Audio devices: " + ex.Message);
            }

            var window = Track(new SettingsWindow(_settings, devices, spec =>
            {
                if (string.IsNullOrWhiteSpace(spec))
                    return null;
                return _hotkeys.Probe(spec, out var error) ? null : error;
            }));
            _settingsWindow = window;
            var tabIndex = openHotkeys ? 3 : initialTab;
            if (tabIndex >= 0)
                window.SelectTab(tabIndex);

            saved = window.ShowDialog() == true;
        }
        catch (Exception ex)
        {
            ReportError("Не удалось открыть настройки", ex);
        }
        finally
        {
            _settingsWindow = null;
            var failures = _hotkeys.Resume();
            _tray.SetTooltip(failures.Count == 0
                ? "Скриншотер"
                : "Скриншотер — клавиши заняты");

            if (saved && failures.Count > 0)
            {
                var detailed = failures
                    .Select(f => new HotkeyFailure(f.Action, HotkeyTitle(f.Action), HotkeySpec(f.Action), f.Error))
                    .ToList();
                NotifyHotkeyConflicts(detailed);
            }
        }
    }

    private static string HotkeyTitle(string action) => action switch
    {
        "region" => "Скриншот области",
        "window" => "Скриншот окна",
        "pick" => "Скриншот с выбором окна",
        "full" => "Скриншот экрана",
        "record" => "Запись видео",
        "pause" => "Пауза записи",
        _ => action
    };

    private string HotkeySpec(string action) => action switch
    {
        "region" => _settings.Current.HotkeyRegionScreenshot,
        "window" => _settings.Current.HotkeyActiveWindowScreenshot,
        "pick" => _settings.Current.HotkeyWindowPicker,
        "full" => _settings.Current.HotkeyFullScreenshot,
        "record" => _settings.Current.HotkeyRecordVideo,
        "pause" => _settings.Current.HotkeyPauseVideo,
        _ => string.Empty
    };

    public async Task ExitAsync()
    {
        try
        {
            if (_recordingWindow != null)
                await _recordingWindow.StopAndCloseAsync();
            else if (_recording.IsRecording)
                await _recording.StopAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write("Exit recording: " + ex.Message);
        }

        CloseAreaBorder();
        Application.Current.Shutdown();
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            "Скриншотер 1.1\n\n" +
            "• скриншоты области, активного окна и экрана;\n" +
            "• редактор с фигурами, текстом, размытием и нумерацией;\n" +
            "• запись экрана со звуком;\n" +
            "• глобальные горячие клавиши и работа в трее.\n\n" +
            "Windows 10/11",
            "О программе",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ReportError(string title, Exception ex)
    {
        AppLog.Write(title + ": " + ex);
        _tray.Notify(title, ex.Message);
    }

    private static void OnUi(Action action)
    {
        var app = Application.Current;
        if (app == null)
            return;

        if (app.Dispatcher.CheckAccess())
            action();
        else
            app.Dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        CloseAreaBorder();
        _hotkeys.Dispose();
        _recording.Dispose();
        _tray.Dispose();
    }
}
