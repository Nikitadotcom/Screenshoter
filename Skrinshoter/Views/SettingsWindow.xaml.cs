using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SkrinshoterClone.Controls;
using SkrinshoterClone.Models;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly IReadOnlyList<string> _audioDevices;
    private readonly Func<string, string?> _probeHotkey;
    private readonly HotkeyBox[] _hotkeyBoxes = new HotkeyBox[6];
    private readonly TextBlock?[] _hotkeyStatuses = new TextBlock?[6];
    private bool _loading = true;
    private bool _qualityPresetGuard;
    private bool _saved;

    public SettingsWindow(SettingsService settings, IReadOnlyList<string> audioDevices,
        Func<string, string?> probeHotkey)
    {
        InitializeComponent();
        _settings = settings;
        _audioDevices = audioDevices;
        _probeHotkey = probeHotkey;
        LoadValues();
        AddHotkeyRows();
        UpdateHotkeyStatuses();
        _loading = false;
        UpdateScreenshotPresetFromValues();
    }

    public void SelectTab(int index)
    {
        if (index >= 0 && index < Tabs.Items.Count)
            Tabs.SelectedIndex = index;
    }

    private void LoadValues()
    {
        var s = _settings.Current;

        AutostartCheck.IsChecked = s.AutostartOn;
        SoundCheck.IsChecked = s.PlaySound;
        NotificationsCheck.IsChecked = s.ShowNotifications;
        CursorCheck.IsChecked = s.CaptureCursor;
        DelayBox.Text = s.CaptureDelaySeconds.ToString();
        PanelOpacitySlider.Value = s.FloatingPanelIdleOpacity;
        PanelOpacityText.Text = s.FloatingPanelIdleOpacity + "%";
        ThemeCombo.SelectedIndex = s.Theme == "dark" ? 1 : 0;

        ScreenshotPathBox.Text = s.ScreenshotsPath;
        FormatCombo.SelectedIndex = s.ScreenshotFormat == "jpg" ? 1 : 0;
        QualitySlider.Value = s.JpegQuality;
        QualityText.Text = s.JpegQuality.ToString();
        ScreenshotTemplateBox.Text = s.ScreenshotFileNameTemplate;
        OpenEditorCheck.IsChecked = s.OpenEditorAfterCapture;
        SaveToFolderCheck.IsChecked = s.SaveScreenshotToFolder;
        CopyClipboardCheck.IsChecked = s.CopyScreenshotToClipboard;
        EmbedFramesCheck.IsChecked = s.EmbedEditableFrames;

        VideoPathBox.Text = s.VideoSavePath;
        SelectComboByContent(FpsCombo, s.VideoFps.ToString(), 2);
        SelectComboByContent(VideoQualityCombo, s.VideoQuality, 1);
        FillDeviceCombo(MicrophoneCombo, s.MicrophoneDevice);
        FillDeviceCombo(SystemAudioCombo, s.SystemAudioDevice);
        VideoTemplateBox.Text = s.VideoFileNameTemplate;
        FfmpegPathBox.Text = s.FfmpegPath;
        VideoCursorCheck.IsChecked = s.CaptureCursorVideo;
    }

    private void PanelOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PanelOpacityText != null)
            PanelOpacityText.Text = (int)Math.Round(e.NewValue) + "%";
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;

        ThemeService.Apply(ThemeCombo.SelectedIndex == 1 ? ThemeService.Dark : ThemeService.Light);
        foreach (var box in _hotkeyBoxes)
            box?.RefreshTheme();
    }

    private static void SelectComboByContent(ComboBox combo, string value, int fallbackIndex)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.SelectedIndex = fallbackIndex;
    }

    private void FillDeviceCombo(ComboBox combo, string selected)
    {
        combo.Items.Clear();
        combo.Items.Add("Отключён");
        foreach (var device in _audioDevices)
            combo.Items.Add(device);

        var index = FindDeviceIndex(combo, selected);
        if (index == 0 && !string.IsNullOrWhiteSpace(selected))
        {
            var repaired = FfmpegLocator.RepairDeviceName(selected);
            if (!string.Equals(repaired, selected, StringComparison.Ordinal))
                index = FindDeviceIndex(combo, repaired);
        }

        combo.SelectedIndex = index;
    }

    private static int FindDeviceIndex(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0;

        for (var i = 1; i < combo.Items.Count; i++)
        {
            if (string.Equals(combo.Items[i]?.ToString(), value, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return 0;
    }

    private void AddHotkeyRows()
    {
        var s = _settings.Current;
        AddHotkeyRow("Скриншот области", "PrintScreen", s.HotkeyRegionScreenshot, 0);
        AddHotkeyRow("Скриншот активного окна", "Alt+PrintScreen", s.HotkeyActiveWindowScreenshot, 1);
        AddHotkeyRow("Скриншот с выбором окна", "Ctrl+Alt+W", s.HotkeyWindowPicker, 2);
        AddHotkeyRow("Скриншот экрана", "Shift+PrintScreen", s.HotkeyFullScreenshot, 3);
        AddHotkeyRow("Начать / остановить запись", "Ctrl+PrintScreen", s.HotkeyRecordVideo, 4);
        AddHotkeyRow("Пауза записи", "Shift+Pause", s.HotkeyPauseVideo, 5);
    }

    private void AddHotkeyRow(string title, string hint, string value, int index)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = 12.5
        };
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        textPanel.Children.Add(titleBlock);

        var hintBlock = new TextBlock
        {
            Text = "По умолчанию: " + hint,
            FontSize = 11,
            Margin = new Thickness(0, 2, 0, 0)
        };
        hintBlock.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        textPanel.Children.Add(hintBlock);

        var box = new HotkeyBox
        {
            Width = 230,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        box.SetHotkey(value);
        box.HotkeyChanged += (_, _) => UpdateHotkeyStatuses();

        var status = new TextBlock
        {
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(10, 0, 0, 0),
            Text = "проверка…"
        };
        status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        Grid.SetColumn(box, 1);
        Grid.SetColumn(status, 2);
        grid.Children.Add(textPanel);
        grid.Children.Add(box);
        grid.Children.Add(status);
        HotkeysPanel.Children.Add(grid);
        _hotkeyBoxes[index] = box;
        _hotkeyStatuses[index] = status;
    }

    private void UpdateHotkeyStatuses()
    {
        var specs = _hotkeyBoxes
            .Select(box => box?.HotkeyValue.Trim() ?? string.Empty)
            .ToArray();
        var conflicts = new List<string>();

        var freeBrush = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59));
        var busyBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));

        for (var i = 0; i < _hotkeyBoxes.Length; i++)
        {
            var status = _hotkeyStatuses[i];
            if (status == null)
                continue;

            var spec = specs[i];
            if (string.IsNullOrWhiteSpace(spec))
            {
                status.Text = "не назначено";
                status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                status.ToolTip = null;
                continue;
            }

            var duplicate = specs.Where((other, j) => j != i &&
                                                       string.Equals(other, spec, StringComparison.Ordinal))
                .Any();
            if (duplicate)
            {
                status.Text = "повторяется";
                status.Foreground = busyBrush;
                status.ToolTip = "Одно и то же сочетание назначено на несколько действий.";
                conflicts.Add(HotkeyService.Format(spec));
                continue;
            }

            var error = _probeHotkey(spec);
            if (string.IsNullOrWhiteSpace(error))
            {
                status.Text = "свободно";
                status.Foreground = freeBrush;
                status.ToolTip = null;
            }
            else
            {
                status.Text = "занято";
                status.Foreground = busyBrush;
                status.ToolTip = error;
                conflicts.Add(HotkeyService.Format(spec));
            }
        }

        if (conflicts.Count > 0)
        {
            HotkeyWarning.Visibility = Visibility.Visible;
            HotkeyWarningText.Text =
                "Сочетания " + string.Join(", ", conflicts.Distinct()) +
                " уже используются другим приложением или повторяются. Назначьте свободные клавиши — " +
                "скриншоты и запись видео при этом доступны из меню трея.";
        }
        else
        {
            HotkeyWarning.Visibility = Visibility.Collapsed;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var specs = _hotkeyBoxes
            .Where(box => !string.IsNullOrWhiteSpace(box.HotkeyValue))
            .Select(box => box.HotkeyValue)
            .ToList();
        if (specs.Count != specs.Distinct(StringComparer.Ordinal).Count())
        {
            MessageBox.Show(this, "Сочетания горячих клавиш не должны повторяться.", "Горячие клавиши",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var s = _settings.Current;
            s.AutostartOn = AutostartCheck.IsChecked == true;
            s.PlaySound = SoundCheck.IsChecked == true;
            s.ShowNotifications = NotificationsCheck.IsChecked == true;
            s.CaptureCursor = CursorCheck.IsChecked == true;
            s.CaptureDelaySeconds = int.TryParse(DelayBox.Text, out var delay) ? Math.Clamp(delay, 0, 30) : 0;
            s.FloatingPanelIdleOpacity = (int)Math.Round(PanelOpacitySlider.Value);
            s.Theme = ThemeCombo.SelectedIndex == 1 ? "dark" : "light";

            s.ScreenshotsPath = string.IsNullOrWhiteSpace(ScreenshotPathBox.Text)
                ? AppSettings.DefaultScreenshotsPath()
                : ScreenshotPathBox.Text.Trim();
            s.ScreenshotFormat = FormatCombo.SelectedIndex == 1 ? "jpg" : "png";
            s.JpegQuality = (int)Math.Round(QualitySlider.Value);
            s.ScreenshotFileNameTemplate = ScreenshotTemplateBox.Text.Trim();
            s.OpenEditorAfterCapture = OpenEditorCheck.IsChecked == true;
            s.SaveScreenshotToFolder = SaveToFolderCheck.IsChecked == true;
            s.CopyScreenshotToClipboard = CopyClipboardCheck.IsChecked == true;
            s.EmbedEditableFrames = EmbedFramesCheck.IsChecked == true;

            s.VideoSavePath = string.IsNullOrWhiteSpace(VideoPathBox.Text)
                ? AppSettings.DefaultVideosPath()
                : VideoPathBox.Text.Trim();
            s.VideoFps = int.TryParse((FpsCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var fps) ? fps : 30;
            s.VideoQuality = (VideoQualityCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Среднее";
            s.MicrophoneDevice = MicrophoneCombo.SelectedIndex <= 0 ? string.Empty : MicrophoneCombo.SelectedItem?.ToString() ?? string.Empty;
            s.SystemAudioDevice = SystemAudioCombo.SelectedIndex <= 0 ? string.Empty : SystemAudioCombo.SelectedItem?.ToString() ?? string.Empty;
            s.VideoFileNameTemplate = VideoTemplateBox.Text.Trim();
            s.FfmpegPath = FfmpegPathBox.Text.Trim();
            s.CaptureCursorVideo = VideoCursorCheck.IsChecked == true;

            s.HotkeyRegionScreenshot = _hotkeyBoxes[0].HotkeyValue;
            s.HotkeyActiveWindowScreenshot = _hotkeyBoxes[1].HotkeyValue;
            s.HotkeyWindowPicker = _hotkeyBoxes[2].HotkeyValue;
            s.HotkeyFullScreenshot = _hotkeyBoxes[3].HotkeyValue;
            s.HotkeyRecordVideo = _hotkeyBoxes[4].HotkeyValue;
            s.HotkeyPauseVideo = _hotkeyBoxes[5].HotkeyValue;

            Directory.CreateDirectory(s.ScreenshotsPath);
            Directory.CreateDirectory(s.VideoSavePath);

            _settings.Save();
            _saved = true;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Не удалось сохранить настройки", MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void QualitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (QualityText != null)
            QualityText.Text = ((int)Math.Round(e.NewValue)).ToString();
        UpdateScreenshotPresetFromValues();
    }

    private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateScreenshotPresetFromValues();

    private void ScreenshotQuality_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _qualityPresetGuard)
            return;

        if (ScreenshotQualityCombo.SelectedItem is not ComboBoxItem { Tag: string key } || key == "custom")
            return;

        var preset = QualityPresets.FindScreenshot(key);
        if (preset == null)
            return;

        _qualityPresetGuard = true;
        try
        {
            FormatCombo.SelectedIndex = preset.Format == "png" ? 0 : 1;
            QualitySlider.Value = preset.JpegQuality;
            if (QualityText != null)
                QualityText.Text = preset.JpegQuality.ToString();
        }
        finally
        {
            _qualityPresetGuard = false;
        }
    }

    private void UpdateScreenshotPresetFromValues()
    {
        if (_loading || _qualityPresetGuard || ScreenshotQualityCombo == null ||
            FormatCombo == null || QualitySlider == null)
            return;

        var format = FormatCombo.SelectedIndex == 1 ? "jpg" : "png";
        var key = QualityPresets.MatchScreenshotKey(format, (int)Math.Round(QualitySlider.Value)) ?? "custom";

        foreach (var item in ScreenshotQualityCombo.Items.OfType<ComboBoxItem>())
        {
            if (!Equals(item.Tag, key))
                continue;

            _qualityPresetGuard = true;
            try
            {
                ScreenshotQualityCombo.SelectedItem = item;
            }
            finally
            {
                _qualityPresetGuard = false;
            }

            break;
        }
    }

    private void BrowseScreenshots_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка для скриншотов" };
        if (dialog.ShowDialog(this) == true)
            ScreenshotPathBox.Text = dialog.FolderName;
    }

    private void BrowseVideos_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Папка для видео" };
        if (dialog.ShowDialog(this) == true)
            VideoPathBox.Text = dialog.FolderName;
    }

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите ffmpeg.exe",
            Filter = "ffmpeg.exe|ffmpeg.exe|Исполняемые файлы (*.exe)|*.exe"
        };
        if (dialog.ShowDialog(this) == true)
            FfmpegPathBox.Text = dialog.FileName;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.ClickCount == 1)
            DragMove();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_saved)
            ThemeService.Apply(_settings.Current.Theme);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
