using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>Просмотр записи и обрезка начала/конца через FFmpeg.</summary>
public partial class VideoEditorWindow : Window
{
    private readonly string _inputPath;
    private readonly MediaPlayer _player = new();
    private readonly DispatcherTimer _timer;
    private TimeSpan _duration;
    private TimeSpan _start;
    private TimeSpan _end;
    private bool _isPlaying;
    private bool _updatingSlider;
    private bool _saving;

    public VideoEditorWindow(string inputPath)
    {
        InitializeComponent();
        _inputPath = inputPath;
        Title = "Редактор видео — " + Path.GetFileName(inputPath);

        PlayerView.Player = _player;
        _player.ScrubbingEnabled = true;
        _player.Volume = 0.8;
        _player.MediaOpened += Player_MediaOpened;
        _player.MediaEnded += Player_MediaEnded;
        _player.MediaFailed += Player_MediaFailed;
        _player.Open(new Uri(inputPath, UriKind.Absolute));
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background,
            (_, _) => UpdatePlayback(), Dispatcher);
        _timer.Start();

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

        PositionSlider.Maximum = Math.Max(0.1, _duration.TotalSeconds);
        _start = TimeSpan.Zero;
        _end = _duration;
        UpdateRangeLabels();
        TotalTimeText.Text = FormatTime(_duration);
        CurrentTimeText.Text = FormatTime(TimeSpan.Zero);
        StatusText.Text = "Выберите начало и конец фрагмента (кнопки «Установить…»).";
        TryRenderFirstFrame();
    }

    private void Player_MediaEnded(object? sender, EventArgs e)
    {
        Pause();
        _player.Position = _end;
        UpdateSlider();
    }

    private void Player_MediaFailed(object? sender, ExceptionEventArgs e)
    {
        var message = e.ErrorException?.Message ?? "неизвестная ошибка";
        StatusText.Text = "Не удалось открыть видео: " + message;
        AppLog.Write($"Video editor failed: {_inputPath}: {message}");
    }

    private void TryRenderFirstFrame()
    {
        if (_duration <= TimeSpan.Zero)
            return;

        try
        {
            _player.Position = TimeSpan.Zero;
            UpdateSlider();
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

        var position = _player.Position;
        if (position >= _end)
        {
            Pause();
            _player.Position = _end;
            UpdateSlider();
            return;
        }

        _updatingSlider = true;
        try
        {
            PositionSlider.Value = Math.Clamp(position.TotalSeconds, 0, PositionSlider.Maximum);
            CurrentTimeText.Text = FormatTime(position);
        }
        finally
        {
            _updatingSlider = false;
        }
    }

    private void UpdateSlider()
    {
        var position = _player.Position;
        _updatingSlider = true;
        try
        {
            PositionSlider.Value = Math.Clamp(position.TotalSeconds, 0, PositionSlider.Maximum);
            CurrentTimeText.Text = FormatTime(position);
        }
        finally
        {
            _updatingSlider = false;
        }
    }

    private void PositionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSlider)
            return;

        try
        {
            _player.Position = TimeSpan.FromSeconds(e.NewValue);
            CurrentTimeText.Text = FormatTime(_player.Position);
        }
        catch
        {
            // Позиция может быть ещё недоступна до MediaOpened.
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
        {
            Pause();
            return;
        }

        if (_duration <= TimeSpan.Zero)
            return;

        if (_player.Position < _start || _player.Position >= _end)
            _player.Position = _start;

        _player.Play();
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

    private void SetStart_Click(object sender, RoutedEventArgs e)
    {
        var current = _player.Position;
        if (current >= _end - TimeSpan.FromMilliseconds(100))
        {
            MessageBox.Show(this, "Начало должно быть раньше конца фрагмента.", "Обрезка видео",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _start = current;
        UpdateRangeLabels();
    }

    private void SetEnd_Click(object sender, RoutedEventArgs e)
    {
        var current = _player.Position;
        if (current <= _start + TimeSpan.FromMilliseconds(100))
        {
            MessageBox.Show(this, "Конец должен быть позже начала фрагмента.", "Обрезка видео",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _end = current;
        UpdateRangeLabels();
        if (_player.Position > _end)
        {
            _player.Position = _end;
            UpdateSlider();
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_duration <= TimeSpan.Zero)
            return;
        _start = TimeSpan.Zero;
        _end = _duration;
        UpdateRangeLabels();
        _player.Position = TimeSpan.Zero;
        UpdateSlider();
    }

    private void UpdateRangeLabels()
    {
        StartText.Text = "Начало: " + FormatTimeShort(_start);
        EndText.Text = "Конец: " + FormatTimeShort(_end);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;

        if (_duration <= TimeSpan.Zero || _end <= _start)
        {
            MessageBox.Show(this, "Выберите корректный фрагмент.", "Обрезка видео",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var directory = Path.GetDirectoryName(_inputPath) ?? Environment.CurrentDirectory;
        var baseName = Path.GetFileNameWithoutExtension(_inputPath) + " — обрезка";
        var outputPath = FileNameTemplate.EnsureUniquePath(directory, baseName, ".mp4");

        _saving = true;
        ContentRoot.IsEnabled = false;
        SaveButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        StatusText.Text = "Сохранение фрагмента…";

        try
        {
            await VideoTrimService.TrimAsync(_inputPath, _start, _end, outputPath);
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
            StatusText.Text = "Ошибка сохранения";
            MessageBox.Show(this, ex.Message, "Обрезка видео", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;
        DialogResult = false;
        Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.ClickCount == 1)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_saving)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && !_saving)
        {
            Play_Click(sender, e);
            e.Handled = true;
        }
    }

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"hh\:mm\:ss")
            : time.ToString(@"mm\:ss\.f");

    private static string FormatTimeShort(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"hh\:mm\:ss\.f")
            : time.ToString(@"mm\:ss\.f");
}
