using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SkrinshoterClone.Models;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>Монтаж записи: клипы, обрезка, скорость, звук и поворот.</summary>
public partial class VideoEditorWindow : Window
{
    private static readonly TimeSpan MinClipDuration = TimeSpan.FromMilliseconds(100);

    private readonly string _inputPath;
    private readonly MediaPlayer _player = new();
    private readonly DispatcherTimer _timer;
    private readonly List<VideoClip> _clips = new();
    private readonly Stack<EditorState> _undo = new();
    private readonly Stack<EditorState> _redo = new();
    private TimeSpan _duration;
    private TimeSpan _playhead;
    private int _selectedClip;
    private double _speed = 1;
    private double _volume = 0.8;
    private bool _muted;
    private int _rotation;
    private bool _isPlaying;
    private bool _saving;
    private bool _updatingControls = true;
    private bool _timelineFitted;

    public VideoEditorWindow(string inputPath)
    {
        InitializeComponent();
        _inputPath = inputPath;
        Title = "Редактор видео — " + Path.GetFileName(inputPath);

        PlayerView.Player = _player;
        _player.ScrubbingEnabled = true;
        _player.Volume = _volume;
        _player.MediaOpened += Player_MediaOpened;
        _player.MediaEnded += Player_MediaEnded;
        _player.MediaFailed += Player_MediaFailed;
        _player.Open(new Uri(inputPath, UriKind.Absolute));

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => UpdatePlayback(), Dispatcher);
        _timer.Start();

        Timeline.SeekRequested += OnTimelineSeek;
        Timeline.SelectionChanged += OnTimelineSelection;
        Timeline.EditStarted += PushUndo;
        Timeline.EditCompleted += UpdateEditorUi;
        Timeline.Changed += UpdateEditorUi;
        Timeline.SeekViewport += offset => TimelineScroll.ScrollToHorizontalOffset(offset);

        Closing += (_, e) =>
        {
            if (_saving)
            {
                e.Cancel = true;
                return;
            }

            try
            {
                _player.Stop();
                _player.Close();
                PlayerView.Player = null;
            }
            catch
            {
                // ignore
            }
        };
        Closed += (_, _) => _timer.Stop();

        _updatingControls = false;
        UpdateEditorUi();
    }

    public string? SavedPath { get; private set; }

    private void Player_MediaOpened(object? sender, EventArgs e)
    {
        _duration = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan : TimeSpan.Zero;
        AppLog.Write($"Video editor opened: {Path.GetFileName(_inputPath)}, duration={_duration}");
        if (_duration <= TimeSpan.Zero)
        {
            StatusText.Text = "Не удалось определить длительность видео.";
            return;
        }

        _clips.Clear();
        _clips.Add(new VideoClip { Start = TimeSpan.Zero, End = _duration });
        _selectedClip = 0;
        _playhead = TimeSpan.Zero;
        _speed = 1;
        _volume = 0.8;
        _muted = false;
        _rotation = 0;
        _undo.Clear();
        _redo.Clear();
        _timelineFitted = false;

        _updatingControls = true;
        SpeedCombo.SelectedIndex = 1;
        VolumeSlider.Value = 80;
        VolumeText.Text = "80%";
        MuteCheck.IsChecked = false;
        _updatingControls = false;

        _player.SpeedRatio = _speed;
        _player.Volume = _volume;
        _player.IsMuted = false;
        ApplyRotation();
        Timeline.SetClips(_clips, _duration);
        Timeline.Speed = _speed;
        Timeline.SelectedIndex = _selectedClip;
        Timeline.Playhead = _playhead;
        StatusText.Text = "Двигайте playhead, тяните края клипа и добавляйте эффекты.";
        UpdateEditorUi();
        Dispatcher.BeginInvoke(FitTimelineToViewport, DispatcherPriority.Loaded);
        TryRenderFirstFrame();
    }

    private void Player_MediaEnded(object? sender, EventArgs e)
    {
        if (!_isPlaying)
            return;

        Pause();
        _playhead = _clips.Count > 0 ? _clips[^1].End : _duration;
        UpdateEditorUi();
    }

    private void Player_MediaFailed(object? sender, ExceptionEventArgs e)
    {
        var message = e.ErrorException?.Message ?? "неизвестная ошибка";
        StatusText.Text = "Не удалось открыть видео: " + message;
        AppLog.Write($"Video editor failed: {_inputPath}: {message}");
    }

    private void TryRenderFirstFrame()
    {
        if (_clips.Count == 0)
            return;

        try
        {
            _player.Position = _clips[0].Start;
            UpdateEditorUi();
        }
        catch
        {
            // Некоторые кодеки не отдают кадр до нажатия Play — это не критично.
        }
    }

    private void UpdatePlayback()
    {
        if (!_isPlaying)
            return;

        var source = _player.Position;
        var index = FindClipIndex(source);
        if (index < 0)
        {
            var next = FindNextClipStart(source);
            if (next == null)
            {
                Pause();
                _playhead = _clips.Count > 0 ? _clips[^1].End : _duration;
                UpdateEditorUi();
                return;
            }

            _player.Position = next.Value;
            source = next.Value;
            index = FindClipIndex(source);
            if (index < 0)
                return;
        }

        _playhead = source;
        UpdatePlayheadView();
    }

    private void UpdatePlayheadView()
    {
        Timeline.Playhead = _playhead;
        CurrentTimeText.Text = FormatTime(_playhead);
        Timeline.EnsurePlayheadVisible(
            TimeSpan.FromSeconds(TimelineScroll.HorizontalOffset / Math.Max(1, Timeline.PixelsPerSecond)),
            TimelineScroll.ViewportWidth);
    }

    private void OnTimelineSeek(TimeSpan source)
    {
        if (_isPlaying)
            Pause();

        _playhead = ClampSource(source);
        _updatingControls = true;
        try
        {
            _player.Position = _playhead;
        }
        catch
        {
            // Позиция может быть недоступна до MediaOpened.
        }
        finally
        {
            _updatingControls = false;
        }

        UpdateEditorUi();
    }

    private void OnTimelineSelection(int index)
    {
        _selectedClip = index;
        UpdateEditorUi();
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
        {
            Pause();
            return;
        }

        if (_clips.Count == 0)
            return;

        var source = _playhead;
        var index = FindClipIndex(source);
        if (index < 0)
        {
            var next = FindNextClipStart(source);
            if (next == null)
                source = _clips[0].Start;
            else
                source = next.Value;
        }

        try
        {
            _player.Position = source;
            _player.SpeedRatio = _speed;
            _player.Volume = _volume;
            _player.IsMuted = _muted;
            _player.Play();
        }
        catch
        {
            return;
        }

        _isPlaying = true;
        PlayGlyph.Visibility = Visibility.Collapsed;
        PauseGlyph.Visibility = Visibility.Visible;
        PlayButton.ToolTip = "Пауза";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, "Пауза");
    }

    private void Pause()
    {
        try
        {
            _player.Pause();
        }
        catch
        {
            // ignore
        }

        _isPlaying = false;
        PlayGlyph.Visibility = Visibility.Visible;
        PauseGlyph.Visibility = Visibility.Collapsed;
        PlayButton.ToolTip = "Воспроизвести";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, "Воспроизвести");
    }

    private void Split_Click(object sender, RoutedEventArgs e) => SplitAtPlayhead();

    private void SplitAtPlayhead()
    {
        if (_clips.Count == 0)
            return;

        var index = FindClipIndex(_playhead);
        if (index < 0)
        {
            StatusText.Text = "Поставьте playhead внутрь фрагмента.";
            return;
        }

        var clip = _clips[index];
        if (_playhead <= clip.Start + MinClipDuration || _playhead >= clip.End - MinClipDuration)
        {
            StatusText.Text = "Разделять нужно не у самого края фрагмента.";
            return;
        }

        PushUndo();
        var left = new VideoClip { Start = clip.Start, End = _playhead };
        var right = new VideoClip { Start = _playhead, End = clip.End };
        _clips.RemoveAt(index);
        _clips.Insert(index, left);
        _clips.Insert(index + 1, right);
        _selectedClip = index + 1;
        StatusText.Text = "Фрагмент разделён.";
        UpdateEditorUi();
    }

    private void DeleteClip_Click(object sender, RoutedEventArgs e) => DeleteSelectedClip();

    private void DeleteSelectedClip()
    {
        if (_clips.Count <= 1)
        {
            StatusText.Text = "Нельзя удалить единственный фрагмент.";
            return;
        }

        if (_selectedClip < 0 || _selectedClip >= _clips.Count)
            return;

        PushUndo();
        _clips.RemoveAt(_selectedClip);
        _selectedClip = Math.Clamp(_selectedClip, 0, _clips.Count - 1);
        _playhead = ClampSource(_playhead);
        StatusText.Text = "Фрагмент удалён.";
        UpdateEditorUi();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        if (_undo.Count == 0)
            return;

        Pause();
        _redo.Push(CaptureState());
        ApplyState(_undo.Pop());
        StatusText.Text = "Действие отменено.";
    }

    private void Redo()
    {
        if (_redo.Count == 0)
            return;

        Pause();
        _undo.Push(CaptureState());
        ApplyState(_redo.Pop());
        StatusText.Text = "Действие возвращено.";
    }

    private void PushUndo()
    {
        _undo.Push(CaptureState());
        _redo.Clear();
        UpdateControlStates();
    }

    private EditorState CaptureState() => new(
        _clips.Select(clip => clip.Clone()).ToList(),
        _speed, _volume, _muted, _rotation, _playhead, _selectedClip);

    private void ApplyState(EditorState state)
    {
        _clips.Clear();
        _clips.AddRange(state.Clips.Select(clip => clip.Clone()));
        _speed = state.Speed;
        _volume = state.Volume;
        _muted = state.Muted;
        _rotation = state.Rotation;
        _playhead = ClampSource(state.Playhead);
        _selectedClip = Math.Clamp(state.SelectedClip, 0, Math.Max(0, _clips.Count - 1));

        _updatingControls = true;
        try
        {
            SpeedCombo.SelectedIndex = SpeedIndex(_speed);
            VolumeSlider.Value = Math.Round(_volume * 100);
            VolumeText.Text = $"{Math.Round(_volume * 100)}%";
            MuteCheck.IsChecked = _muted;
        }
        finally
        {
            _updatingControls = false;
        }

        _player.SpeedRatio = _speed;
        _player.Volume = _volume;
        _player.IsMuted = _muted;
        ApplyRotation();
        UpdateEditorUi();
    }

    private void SpeedCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_updatingControls || SpeedCombo.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
            return;

        if (!double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
            return;
        if (Math.Abs(speed - _speed) < 0.001)
            return;

        PushUndo();
        _speed = speed;
        _player.SpeedRatio = _speed;
        Timeline.Speed = _speed;
        StatusText.Text = $"Скорость: {speed:0.##}x";
        UpdateEditorUi();
    }

    private void VolumeSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => PushUndo();

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingControls || VolumeText == null)
            return;

        _volume = Math.Clamp(e.NewValue / 100, 0, 2);
        _player.Volume = _volume;
        VolumeText.Text = $"{Math.Round(e.NewValue)}%";
    }

    private void MuteCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingControls || MuteCheck == null)
            return;

        PushUndo();
        _muted = MuteCheck.IsChecked == true;
        _player.IsMuted = _muted;
        StatusText.Text = _muted ? "Звук выключен." : "Звук включён.";
        UpdateEditorUi();
    }

    private void Rotate_Click(object sender, RoutedEventArgs e)
    {
        PushUndo();
        _rotation = (_rotation + 90) % 360;
        ApplyRotation();
        StatusText.Text = _rotation == 0 ? "Поворот сброшен." : $"Поворот: {_rotation}°";
        UpdateEditorUi();
    }

    private void ApplyRotation()
    {
        PlayerView.RenderTransformOrigin = new Point(0.5, 0.5);
        PlayerView.RenderTransform = _rotation == 0 ? Transform.Identity : new RotateTransform(_rotation);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_duration <= TimeSpan.Zero)
            return;

        PushUndo();
        _clips.Clear();
        _clips.Add(new VideoClip { Start = TimeSpan.Zero, End = _duration });
        _selectedClip = 0;
        _playhead = TimeSpan.Zero;
        _speed = 1;
        _volume = 0.8;
        _muted = false;
        _rotation = 0;

        _updatingControls = true;
        try
        {
            SpeedCombo.SelectedIndex = 1;
            VolumeSlider.Value = 80;
            VolumeText.Text = "80%";
            MuteCheck.IsChecked = false;
        }
        finally
        {
            _updatingControls = false;
        }

        _player.SpeedRatio = 1;
        _player.Volume = _volume;
        _player.IsMuted = false;
        ApplyRotation();
        _player.Position = TimeSpan.Zero;
        StatusText.Text = "Монтаж сброшен.";
        UpdateEditorUi();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) =>
        Timeline.PixelsPerSecond *= 1.3;

    private void ZoomOut_Click(object sender, RoutedEventArgs e) =>
        Timeline.PixelsPerSecond /= 1.3;

    private void FitTimeline_Click(object sender, RoutedEventArgs e) => FitTimelineToViewport();

    private void FitTimelineToViewport()
    {
        var width = TimelineScroll.ViewportWidth > 0
            ? TimelineScroll.ViewportWidth
            : TimelineScroll.ActualWidth;
        if (width <= 0)
            return;

        Timeline.MinWidth = Math.Max(0, width - 2);
        Timeline.FitToWidth(width);
        _timelineFitted = true;
    }

    private void TimelineScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Timeline.MinWidth = Math.Max(0, e.NewSize.Width - 2);
        if (!_timelineFitted && _duration > TimeSpan.Zero)
            FitTimelineToViewport();
    }

    private void TimelineScroll_ScrollChanged(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        // Скролл нужен для больших записей; playhead остаётся в своей координате.
    }

    private void UpdateEditorUi()
    {
        if (Timeline == null)
            return;

        Timeline.SetClips(_clips, _duration);
        Timeline.Speed = _speed;
        Timeline.SelectedIndex = _selectedClip;
        Timeline.Playhead = _playhead;

        CurrentTimeText.Text = FormatTime(_playhead);
        TotalTimeText.Text = "Итого: " + FormatTime(Timeline.OutputDuration);
        if (_clips.Count == 0)
        {
            SelectionText.Text = "Нет фрагментов";
        }
        else
        {
            var clip = _clips[Math.Clamp(_selectedClip, 0, _clips.Count - 1)];
            SelectionText.Text = $"Клип {_selectedClip + 1}/{_clips.Count} · " +
                                 $"{FormatTime(clip.Start)}–{FormatTime(clip.End)}";
        }

        if (VolumeText != null)
            VolumeText.Text = $"{Math.Round(_volume * 100)}%";
        if (RotateText != null)
            RotateText.Text = _rotation == 0 ? "Повернуть" : $"Повернуть {_rotation}°";

        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        var index = FindClipIndex(_playhead);
        var canSplit = index >= 0 &&
                       _playhead > _clips[index].Start + MinClipDuration &&
                       _playhead < _clips[index].End - MinClipDuration;
        if (SplitButton != null)
            SplitButton.IsEnabled = canSplit;
        if (DeleteButton != null)
            DeleteButton.IsEnabled = _clips.Count > 1;
        if (UndoButton != null)
            UndoButton.IsEnabled = _undo.Count > 0;
        if (RedoButton != null)
            RedoButton.IsEnabled = _redo.Count > 0;
        if (PlayButton != null)
            PlayButton.IsEnabled = _clips.Count > 0;
        if (SaveButton != null)
            SaveButton.IsEnabled = _clips.Count > 0 && Timeline.OutputDuration > MinClipDuration;
    }

    private int FindClipIndex(TimeSpan source)
    {
        for (var i = 0; i < _clips.Count; i++)
        {
            var clip = _clips[i];
            if (source >= clip.Start && (source < clip.End || i == _clips.Count - 1 && source <= clip.End))
                return i;
        }

        return -1;
    }

    private TimeSpan? FindNextClipStart(TimeSpan source)
    {
        foreach (var clip in _clips)
        {
            if (clip.End <= source + TimeSpan.FromMilliseconds(10))
                continue;
            return source < clip.Start ? clip.Start : source;
        }

        return null;
    }

    private TimeSpan ClampSource(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            return TimeSpan.Zero;
        return time > _duration ? _duration : time;
    }

    private static int SpeedIndex(double speed) => speed switch
    {
        <= 0.75 => 0,
        <= 1.25 => 1,
        <= 1.75 => 2,
        _ => 3
    };

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;

        if (_clips.Count == 0 || Timeline.OutputDuration <= MinClipDuration)
        {
            MessageBox.Show(this, "В монтаже нет корректных фрагментов.", "Экспорт видео",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var directory = Path.GetDirectoryName(_inputPath) ?? Environment.CurrentDirectory;
        var baseName = Path.GetFileNameWithoutExtension(_inputPath) + " — монтаж";
        var outputPath = FileNameTemplate.EnsureUniquePath(directory, baseName, ".mp4");

        _saving = true;
        ContentRoot.IsEnabled = false;
        SaveButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        ExportProgress.Visibility = Visibility.Visible;
        ExportProgress.Value = 0;
        StatusText.Text = "Экспорт видео…";

        var progress = new Progress<double>(value =>
        {
            ExportProgress.Value = Math.Clamp(value * 100, 0, 100);
        });

        try
        {
            await VideoEditService.ExportAsync(_inputPath, _clips, _speed, _volume, _muted,
                _rotation, outputPath, progress);
            SavedPath = outputPath;
            StatusText.Text = "Сохранено: " + outputPath;
            _saving = false;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _saving = false;
            ContentRoot.IsEnabled = true;
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            ExportProgress.Visibility = Visibility.Collapsed;
            StatusText.Text = "Ошибка экспорта";
            MessageBox.Show(this, ex.Message, "Экспорт видео", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;
        DialogResult = false;
        Close();
    }

    private void TitleBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || e.ClickCount != 1)
            return;

        if (FindButton(e.OriginalSource as DependencyObject) != null)
            return;

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Кнопка мыши уже отпущена — перетаскивание не начинаем.
        }
    }

    private static System.Windows.Controls.Button? FindButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is System.Windows.Controls.Button button)
                return button;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_saving)
            return;

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            Play_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.S)
        {
            SplitAtPlayhead();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            DeleteSelectedClip();
            e.Handled = true;
        }
        else if (control && e.Key == Key.Z)
        {
            Undo();
            e.Handled = true;
        }
        else if (control && e.Key == Key.Y)
        {
            Redo();
            e.Handled = true;
        }
        else if (e.Key == Key.Home)
        {
            OnTimelineSeek(TimeSpan.Zero);
            e.Handled = true;
        }
        else if (e.Key == Key.End)
        {
            OnTimelineSeek(_duration);
            e.Handled = true;
        }
    }

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss\.f")
            : time.ToString(@"mm\:ss\.f");

    private sealed record EditorState(
        List<VideoClip> Clips,
        double Speed,
        double Volume,
        bool Muted,
        int Rotation,
        TimeSpan Playhead,
        int SelectedClip);
}
