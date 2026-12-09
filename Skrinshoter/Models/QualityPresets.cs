namespace SkrinshoterClone.Models;

public sealed record ScreenshotPreset(string Key, string Title, string Format, int JpegQuality);

public sealed record VideoPreset(string Name, int Crf, string X264Preset, string AudioBitrate);

/// <summary>
/// Пресеты качества. Для скриншотов «Максимальное» — PNG без потерь,
/// остальные — JPEG с разным уровнем. Для видео качество задаётся CRF:
/// чем меньше CRF, тем выше качество и больше файл.
/// </summary>
public static class QualityPresets
{
    public static readonly ScreenshotPreset[] Screenshots =
    {
        new("standard", "Стандартное (JPEG 80)", "jpg", 80),
        new("high", "Высокое (JPEG 92)", "jpg", 92),
        new("veryhigh", "Очень высокое (JPEG 97)", "jpg", 97),
        new("max", "Максимальное (PNG без потерь)", "png", 100)
    };

    public static readonly VideoPreset[] Videos =
    {
        new("Низкое", 30, "veryfast", "128k"),
        new("Среднее", 23, "veryfast", "160k"),
        new("Высокое", 18, "medium", "192k"),
        new("Очень высокое", 15, "medium", "256k"),
        new("Максимальное", 12, "slow", "320k")
    };

    public static ScreenshotPreset? FindScreenshot(string key) =>
        Screenshots.FirstOrDefault(preset => preset.Key == key);

    public static string? MatchScreenshotKey(string format, int jpegQuality)
    {
        var normalizedFormat = format == "png" ? "png" : "jpg";
        foreach (var preset in Screenshots)
        {
            if (preset.Format != normalizedFormat)
                continue;

            if (normalizedFormat == "png" || Math.Abs(preset.JpegQuality - jpegQuality) <= 1)
                return preset.Key;
        }

        return null;
    }

    public static VideoPreset VideoFor(string name) =>
        Videos.FirstOrDefault(preset => preset.Name == name) ?? Videos[1];

    public static bool IsValidVideo(string name) =>
        Videos.Any(preset => preset.Name == name);
}
