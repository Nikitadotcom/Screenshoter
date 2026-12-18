namespace SkrinshoterClone.Models;

/// <summary>
/// Настройки приложения. Имена и значения повторяют логику оригинала «Скриншотер» 4.84
/// (горячие клавиши хранятся как список VK-кодов через запятую).
/// </summary>
public sealed class AppSettings
{
    public bool AutostartOn { get; set; } = true;

    public string Theme { get; set; } = "light";

    public bool CaptureCursor { get; set; } = true;
    public bool PlaySound { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool CopyScreenshotToClipboard { get; set; } = true;
    public bool OpenEditorAfterCapture { get; set; } = true;
    public bool SaveScreenshotToFolder { get; set; }
    public bool EmbedEditableFrames { get; set; } = true;
    public int CaptureDelaySeconds { get; set; }
    public int FloatingPanelIdleOpacity { get; set; } = 20;

    public string ScreenshotsPath { get; set; } = DefaultScreenshotsPath();
    public string ScreenshotFormat { get; set; } = "jpg";
    public int JpegQuality { get; set; } = 80;
    public string ScreenshotFileNameTemplate { get; set; } = "Скриншот-{YYYY}{MM}{DD}-{hh}{mm}{ss}";

    public string VideoSavePath { get; set; } = DefaultVideosPath();
    public string VideoFileNameTemplate { get; set; } = "Видео-{YYYY}{MM}{DD}-{hh}{mm}{ss}";
    public int VideoFps { get; set; } = 30;
    public string VideoQuality { get; set; } = "Среднее";
    public bool CaptureCursorVideo { get; set; } = true;
    public string MicrophoneDevice { get; set; } = "";
    public string SystemAudioDevice { get; set; } = "";
    public string FfmpegPath { get; set; } = "";
    public bool StartRecordingImmediately { get; set; } = true;

    public string HotkeyRegionScreenshot { get; set; } = "44";
    public string HotkeyActiveWindowScreenshot { get; set; } = "18,44";
    public string HotkeyFullScreenshot { get; set; } = "16,44";
    public string HotkeyWindowPicker { get; set; } = "17,18,87";
    public string HotkeyRecordVideo { get; set; } = "17,44";
    public string HotkeyPauseVideo { get; set; } = "16,19";

    public string LastVideoArea { get; set; } = "";
    public string LastScreenshotArea { get; set; } = "";

    public static string DefaultScreenshotsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Скриншоты");

    public static string DefaultVideosPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Записи экрана");

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(ScreenshotFormat))
            ScreenshotFormat = "jpg";
        ScreenshotFormat = ScreenshotFormat.Trim().ToLowerInvariant();
        if (ScreenshotFormat is "jpeg")
            ScreenshotFormat = "jpg";
        if (ScreenshotFormat is not ("png" or "jpg"))
            ScreenshotFormat = "jpg";

        JpegQuality = Math.Clamp(JpegQuality <= 0 ? 80 : JpegQuality, 30, 100);
        CaptureDelaySeconds = Math.Clamp(CaptureDelaySeconds, 0, 30);
        FloatingPanelIdleOpacity = Math.Clamp(FloatingPanelIdleOpacity <= 0 ? 20 : FloatingPanelIdleOpacity, 10, 100);
        VideoFps = Math.Clamp(VideoFps <= 0 ? 30 : VideoFps, 5, 60);
        if (!QualityPresets.Videos.Any(preset => preset.Name == VideoQuality))
            VideoQuality = "Среднее";

        ScreenshotsPath = string.IsNullOrWhiteSpace(ScreenshotsPath) ? DefaultScreenshotsPath() : ScreenshotsPath.Trim();
        VideoSavePath = string.IsNullOrWhiteSpace(VideoSavePath) ? DefaultVideosPath() : VideoSavePath.Trim();
        ScreenshotFileNameTemplate = string.IsNullOrWhiteSpace(ScreenshotFileNameTemplate)
            ? "Скриншот-{YYYY}{MM}{DD}-{hh}{mm}{ss}"
            : ScreenshotFileNameTemplate.Trim();
        VideoFileNameTemplate = string.IsNullOrWhiteSpace(VideoFileNameTemplate)
            ? "Видео-{YYYY}{MM}{DD}-{hh}{mm}{ss}"
            : VideoFileNameTemplate.Trim();

        HotkeyRegionScreenshot ??= "44";
        HotkeyActiveWindowScreenshot ??= "18,44";
        HotkeyFullScreenshot ??= "16,44";
        HotkeyWindowPicker ??= "17,18,87";
        HotkeyRecordVideo ??= "17,44";
        HotkeyPauseVideo ??= "16,19";
        Theme = string.Equals(Theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
    }
}
