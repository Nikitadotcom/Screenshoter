using System.Windows;
using System.Windows.Media;

namespace SkrinshoterClone.Services;

/// <summary>
/// Светлая и тёмная темы приложения. Кисти меняются на месте, поэтому открытые
/// окна обновляются без перезапуска приложения.
/// </summary>
public static class ThemeService
{
    public const string Light = "light";
    public const string Dark = "dark";

    private static readonly Dictionary<string, string> LightPalette = new()
    {
        ["BgBrush"] = "#F5F5F7",
        ["BgDeepBrush"] = "#FFFFFF",
        ["PanelBrush"] = "#FFFFFF",
        ["Panel2Brush"] = "#F2F2F7",
        ["Panel3Brush"] = "#E5E5EA",
        ["BorderBrush"] = "#E5E5EA",
        ["BorderStrongBrush"] = "#C7C7CC",
        ["TextBrush"] = "#1D1D1F",
        ["MutedBrush"] = "#6E6E73",
        ["Muted2Brush"] = "#8E8E93",
        ["AccentBrush"] = "#007AFF",
        ["AccentHoverBrush"] = "#0A84FF",
        ["AccentPressedBrush"] = "#0066CC",
        ["AccentSoftBrush"] = "#1A007AFF",
        ["AccentSoftHoverBrush"] = "#33007AFF",
        ["SuccessBrush"] = "#34C759",
        ["WarningBrush"] = "#FF9500",
        ["GlassBrush"] = "#F7FFFFFF",
        ["GlassBorderBrush"] = "#33000000",
        ["SwatchOutlineBrush"] = "#33000000",
        ["FrameBrush"] = "#FFFFFF",
        ["FrameBorderBrush"] = "#AEAEB2",
        ["InputBorderBrush"] = "#D2D2D7",
        ["ControlHoverBrush"] = "#E8E8ED",
        ["ControlPressedBrush"] = "#EAEAEF",
        ["SeparatorBrush"] = "#E5E5EA",
        ["ScrollThumbBrush"] = "#C7C7CC",
        ["ScrollThumbHoverBrush"] = "#AEAEB2",
        ["DangerBrush"] = "#FF3B30",
        ["DangerHoverBrush"] = "#FF6961",
        ["DangerPressedBrush"] = "#D70015",
        ["WarningSoftBrush"] = "#FFF4E5",
        ["WarningBorderBrush"] = "#FFD9A8",
        ["WarningTextBrush"] = "#B25000",
        ["WarningMutedBrush"] = "#8A5A00"
    };

    private static readonly Dictionary<string, string> DarkPalette = new()
    {
        ["BgBrush"] = "#1C1C1E",
        ["BgDeepBrush"] = "#1C1C1E",
        ["PanelBrush"] = "#2C2C2E",
        ["Panel2Brush"] = "#3A3A3C",
        ["Panel3Brush"] = "#3A3A3C",
        ["BorderBrush"] = "#3A3A3C",
        ["BorderStrongBrush"] = "#48484A",
        ["TextBrush"] = "#F5F5F7",
        ["MutedBrush"] = "#A1A1A6",
        ["Muted2Brush"] = "#8E8E93",
        ["AccentBrush"] = "#0A84FF",
        ["AccentHoverBrush"] = "#409CFF",
        ["AccentPressedBrush"] = "#0066CC",
        ["AccentSoftBrush"] = "#330A84FF",
        ["AccentSoftHoverBrush"] = "#4D0A84FF",
        ["SuccessBrush"] = "#30D158",
        ["WarningBrush"] = "#FF9F0A",
        ["GlassBrush"] = "#F22C2C2E",
        ["GlassBorderBrush"] = "#40FFFFFF",
        ["SwatchOutlineBrush"] = "#40FFFFFF",
        ["FrameBrush"] = "#2C2C2E",
        ["FrameBorderBrush"] = "#48484A",
        ["InputBorderBrush"] = "#48484A",
        ["ControlHoverBrush"] = "#3A3A3C",
        ["ControlPressedBrush"] = "#48484A",
        ["SeparatorBrush"] = "#3A3A3C",
        ["ScrollThumbBrush"] = "#48484A",
        ["ScrollThumbHoverBrush"] = "#636366",
        ["DangerBrush"] = "#FF453A",
        ["DangerHoverBrush"] = "#FF6961",
        ["DangerPressedBrush"] = "#D70015",
        ["WarningSoftBrush"] = "#3A2A1A",
        ["WarningBorderBrush"] = "#5A3A1A",
        ["WarningTextBrush"] = "#FFB340",
        ["WarningMutedBrush"] = "#D9A066"
    };

    public static string Normalize(string? theme) =>
        string.Equals(theme, Dark, StringComparison.OrdinalIgnoreCase) ? Dark : Light;

    public static bool IsDark(string? theme) => Normalize(theme) == Dark;

    public static void Apply(string? theme)
    {
        var resources = Application.Current?.Resources;
        if (resources == null)
            return;

        var palette = IsDark(theme) ? DarkPalette : LightPalette;
        foreach (var (key, hex) in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            resources[key] = new SolidColorBrush(color);
        }
    }
}
