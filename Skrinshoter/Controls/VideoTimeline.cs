using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Controls;

/// <summary>Дорожка монтажа в стиле CapCut: клипы, маркеры обрезки и playhead.</summary>
public sealed class VideoTimeline : FrameworkElement
{
    private const double RulerHeight = 22;
    private const double TrackTop = 30;
    private const double TrackHeight = 64;
    private const double HandleWidth = 7;
    private const double HandleHitWidth = 11;
    private static readonly TimeSpan MinClipDuration = TimeSpan.FromMilliseconds(100);

    private enum DragMode
    {
        None,
        Scrub,
        TrimStart,
        TrimEnd
    }

    private IReadOnlyList<VideoClip> _clips = Array.Empty<VideoClip>();
    private TimeSpan _sourceDuration;
    private TimeSpan _playhead;
    private double _speed = 1;
    private double _pixelsPerSecond = 24;
    private int _selectedIndex;
    private DragMode _dragMode;
    private int _dragClip;

    public VideoTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        MinHeight = 118;
    }

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.Gainsboro, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ClipBrushProperty = DependencyProperty.Register(
        nameof(ClipBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ClipBorderBrushProperty = DependencyProperty.Register(
        nameof(ClipBorderBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedBrushProperty = DependencyProperty.Register(
        nameof(SelectedBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.LightBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(VideoTimeline),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush ClipBrush
    {
        get => (Brush)GetValue(ClipBrushProperty);
        set => SetValue(ClipBrushProperty, value);
    }

    public Brush ClipBorderBrush
    {
        get => (Brush)GetValue(ClipBorderBrushProperty);
        set => SetValue(ClipBorderBrushProperty, value);
    }

    public Brush SelectedBrush
    {
        get => (Brush)GetValue(SelectedBrushProperty);
        set => SetValue(SelectedBrushProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush MutedBrush
    {
        get => (Brush)GetValue(MutedBrushProperty);
        set => SetValue(MutedBrushProperty, value);
    }

    public IReadOnlyList<VideoClip> Clips => _clips;

    public TimeSpan SourceDuration => _sourceDuration;

    public TimeSpan TimelineDuration => _sourceDuration;

    public TimeSpan OutputDuration => TimeSpan.FromSeconds(
        _clips.Sum(clip => clip.SourceDuration.TotalSeconds) / Math.Max(0.01, _speed));

    public double Speed
    {
        get => _speed;
        set
        {
            if (Math.Abs(_speed - value) < 0.0001)
                return;
            _speed = Math.Clamp(value, 0.25, 4);
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public double PixelsPerSecond
    {
        get => _pixelsPerSecond;
        set
        {
            var next = Math.Clamp(value, 1, 500);
            if (Math.Abs(_pixelsPerSecond - next) < 0.001)
                return;
            _pixelsPerSecond = next;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public TimeSpan Playhead
    {
        get => _playhead;
        set
        {
            var next = ClampSource(value);
            if (Math.Abs((_playhead - next).TotalMilliseconds) < 0.5)
                return;
            _playhead = next;
            InvalidateVisual();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var next = _clips.Count == 0 ? -1 : Math.Clamp(value, 0, _clips.Count - 1);
            if (_selectedIndex == next)
                return;
            _selectedIndex = next;
            InvalidateVisual();
        }
    }

    public event Action<TimeSpan>? SeekRequested;
    public event Action<int>? SelectionChanged;
    public event Action? EditStarted;
    public event Action? EditCompleted;
    public event Action? Changed;

    public void SetClips(IReadOnlyList<VideoClip> clips, TimeSpan sourceDuration)
    {
        _clips = clips;
        _sourceDuration = sourceDuration;
        _selectedIndex = _clips.Count == 0 ? -1 : Math.Clamp(_selectedIndex, 0, _clips.Count - 1);
        _playhead = ClampSource(_playhead);
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

    public void FitToWidth(double viewportWidth)
    {
        var seconds = TimelineDuration.TotalSeconds;
        if (seconds <= 0 || viewportWidth <= 0)
            return;

        PixelsPerSecond = Math.Clamp((viewportWidth - 24) / seconds, 1, 500);
    }

    public void EnsurePlayheadVisible(TimeSpan viewportStart, double viewportWidth)
    {
        var x = XFromOutput(_playhead);
        var start = viewportStart.TotalSeconds * _pixelsPerSecond;
        if (x < start + 24 || x > start + viewportWidth - 24)
        {
            var target = Math.Max(0, x - viewportWidth / 2);
            SeekViewport?.Invoke(target);
        }
    }

    public event Action<double>? SeekViewport;

    protected override Size MeasureOverride(Size availableSize)
    {
        var contentWidth = TimelineDuration.TotalSeconds * _pixelsPerSecond + 24;
        var width = Math.Max(MinWidth, contentWidth);
        var height = double.IsInfinity(availableSize.Height)
            ? Math.Max(MinHeight, 118)
            : Math.Max(MinHeight, availableSize.Height);
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = Math.Max(1, ActualWidth);
        var textPen = new Pen(MutedBrush, 0.7);
        var borderPen = new Pen(ClipBorderBrush, 1);
        var accentPen = new Pen(AccentBrush, 2);
        var playheadPen = new Pen(AccentBrush, 1.6);

        DrawRuler(dc, width, textPen);

        var trackRect = new Rect(0, TrackTop, width, TrackHeight);
        dc.DrawRoundedRectangle(TrackBrush, null, trackRect, 9, 9);

        if (_clips.Count == 0)
        {
            DrawText(dc, "Нет фрагментов", 16, TrackTop + 22, 11, MutedBrush);
            DrawPlayhead(dc, width, playheadPen);
            return;
        }

        for (var i = 0; i < _clips.Count; i++)
        {
            var left = XFromOutput(TimeSpan.FromSeconds(ClipStartSeconds(i)));
            var clipWidth = Math.Max(2, ClipWidth(i));
            var rect = new Rect(left, TrackTop + 1, clipWidth, TrackHeight - 2);
            var isSelected = i == _selectedIndex;
            var fill = isSelected ? SelectedBrush : ClipBrush;
            dc.DrawRoundedRectangle(fill, isSelected ? accentPen : borderPen, rect, 7, 7);

            if (isSelected)
                DrawTrimHandles(dc, rect);

            if (clipWidth > 64)
            {
                DrawText(dc, $"Клип {i + 1}", left + 12, TrackTop + 12, 11, TextBrush);
                DrawText(dc, FormatClipDuration(_clips[i].SourceDuration),
                    left + 12, TrackTop + 30, 10, MutedBrush);
            }
        }

        DrawPlayhead(dc, width, playheadPen);
    }

    private void DrawRuler(DrawingContext dc, double width, Pen pen)
    {
        var duration = TimelineDuration.TotalSeconds;
        var pps = Math.Max(1, _pixelsPerSecond);
        var interval = pps >= 90 ? 1d : pps >= 45 ? 2d : pps >= 22 ? 5d : pps >= 10 ? 10d : pps >= 4 ? 30d : 60d;
        var end = Math.Max(duration, 0);

        dc.DrawLine(pen, new Point(0, RulerHeight - 0.5), new Point(width, RulerHeight - 0.5));

        for (var t = 0d; t <= end + interval; t += interval)
        {
            var x = t * pps;
            if (x > width)
                break;

            dc.DrawLine(pen, new Point(x, RulerHeight - 6), new Point(x, RulerHeight));
            DrawText(dc, FormatTime(TimeSpan.FromSeconds(t)), x + 3, 3, 9, MutedBrush);
        }
    }

    private void DrawTrimHandles(DrawingContext dc, Rect rect)
    {
        var handleBrush = AccentBrush;
        var left = new Rect(rect.Left, rect.Top, HandleWidth, rect.Height);
        var right = new Rect(rect.Right - HandleWidth, rect.Top, HandleWidth, rect.Height);
        dc.DrawRoundedRectangle(handleBrush, null, left, 4, 4);
        dc.DrawRoundedRectangle(handleBrush, null, right, 4, 4);

        var gripPen = new Pen(Brushes.White, 1);
        for (var i = 0; i < 2; i++)
        {
            var offset = 2.5 + i * 2;
            dc.DrawLine(gripPen, new Point(left.Left + offset, rect.Top + 20),
                new Point(left.Left + offset, rect.Bottom - 20));
            dc.DrawLine(gripPen, new Point(right.Left + offset, rect.Top + 20),
                new Point(right.Left + offset, rect.Bottom - 20));
        }
    }

    private void DrawPlayhead(DrawingContext dc, double width, Pen pen)
    {
        var x = Math.Clamp(XFromOutput(_playhead), 0, Math.Max(0, width - 0.5));
        dc.DrawLine(pen, new Point(x, RulerHeight - 8), new Point(x, TrackTop + TrackHeight));
        var head = new StreamGeometry();
        using (var ctx = head.Open())
        {
            ctx.BeginFigure(new Point(x - 5, RulerHeight - 12), true, true);
            ctx.LineTo(new Point(x + 5, RulerHeight - 12), true, false);
            ctx.LineTo(new Point(x, RulerHeight - 4), true, false);
        }

        head.Freeze();
        dc.DrawGeometry(AccentBrush, null, head);
    }

    private void DrawText(DrawingContext dc, string text, double x, double y, double size, Brush brush)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, dpi);
        dc.DrawText(formatted, new Point(x, y));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_clips.Count == 0)
            return;

        Focus();
        var point = e.GetPosition(this);
        var clipIndex = ClipAtX(point.X);
        if (clipIndex >= 0)
        {
            var left = XFromOutput(TimeSpan.FromSeconds(ClipStartSeconds(clipIndex)));
            var right = left + ClipWidth(clipIndex);
            if (Math.Abs(point.X - left) <= HandleHitWidth || Math.Abs(point.X - right) <= HandleHitWidth)
            {
                SelectClip(clipIndex);
                _dragMode = Math.Abs(point.X - left) <= HandleHitWidth ? DragMode.TrimStart : DragMode.TrimEnd;
                _dragClip = clipIndex;
                EditStarted?.Invoke();
                CaptureMouse();
                e.Handled = true;
                return;
            }

            SelectClip(clipIndex);
        }

        _dragMode = DragMode.Scrub;
        CaptureMouse();
        SeekTo(point.X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);

        if (!IsMouseCaptured)
        {
            UpdateCursor(point.X);
            return;
        }

        if (_dragMode == DragMode.Scrub)
        {
            SeekTo(point.X);
            return;
        }

        if (_dragMode is DragMode.TrimStart or DragMode.TrimEnd)
        {
            var clip = _clips[_dragClip];
            var sourceTime = ClampSource(TimeSpan.FromSeconds(
                Math.Clamp(point.X, 0, Math.Max(0, ActualWidth)) / Math.Max(1, _pixelsPerSecond)));
            if (_dragMode == DragMode.TrimStart)
            {
                clip.Start = Min(sourceTime, clip.End - MinClipDuration);
            }
            else
            {
                clip.End = Max(sourceTime, clip.Start + MinClipDuration);
            }

            Changed?.Invoke();
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured)
            return;

        var wasTrim = _dragMode is DragMode.TrimStart or DragMode.TrimEnd;
        _dragMode = DragMode.None;
        ReleaseMouseCapture();
        if (wasTrim)
        {
            Changed?.Invoke();
            EditCompleted?.Invoke();
        }

        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;

        var before = _pixelsPerSecond;
        var factor = e.Delta > 0 ? 1.2 : 1 / 1.2;
        PixelsPerSecond = before * factor;
        e.Handled = true;
    }

    private void UpdateCursor(double x)
    {
        if (_clips.Count == 0)
        {
            Cursor = Cursors.Arrow;
            return;
        }

        var index = ClipAtX(x);
        if (index < 0)
        {
            Cursor = Cursors.Arrow;
            return;
        }

        var left = XFromOutput(TimeSpan.FromSeconds(ClipStartSeconds(index)));
        var right = left + ClipWidth(index);
        Cursor = Math.Abs(x - left) <= HandleHitWidth || Math.Abs(x - right) <= HandleHitWidth
            ? Cursors.SizeWE
            : Cursors.Hand;
    }

    private void SeekTo(double x)
    {
        var time = ClampSource(TimeSpan.FromSeconds(x / Math.Max(1, _pixelsPerSecond)));
        _playhead = time;
        InvalidateVisual();
        SeekRequested?.Invoke(time);
    }

    private void SelectClip(int index)
    {
        if (_selectedIndex == index)
            return;
        _selectedIndex = index;
        InvalidateVisual();
        SelectionChanged?.Invoke(index);
    }

    private int ClipAtX(double x)
    {
        for (var i = 0; i < _clips.Count; i++)
        {
            var left = XFromOutput(TimeSpan.FromSeconds(ClipStartSeconds(i)));
            var right = left + ClipWidth(i);
            if (x >= left - 1 && x <= right + 1)
                return i;
        }

        return -1;
    }

    private double ClipStartSeconds(int index)
    {
        if (index < 0 || index >= _clips.Count)
            return 0;
        return _clips[index].Start.TotalSeconds;
    }

    private double ClipWidth(int index)
    {
        if (index < 0 || index >= _clips.Count)
            return 0;
        return _clips[index].SourceDuration.TotalSeconds * _pixelsPerSecond;
    }

    private double XFromOutput(TimeSpan time) => time.TotalSeconds * _pixelsPerSecond;

    private TimeSpan ClampSource(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            return TimeSpan.Zero;
        return time > _sourceDuration ? _sourceDuration : time;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static string FormatTime(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss")
            : time.ToString(@"m\:ss");

    private static string FormatClipDuration(TimeSpan time) =>
        time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss")
            : time.ToString(@"m\:ss\.f");
}
