using System;
using System.Windows;
using System.Windows.Media;

namespace SkrinshoterClone.Controls;

/// <summary>
/// Рендерит видео через MediaPlayer/VideoDrawing. В отличие от MediaElement,
/// этот путь продолжает воспроизведение на системах, где MediaElement
/// открывает файл, но не двигает позицию.
/// </summary>
public sealed class MediaPlayerSurface : FrameworkElement
{
    private MediaPlayer? _player;
    private VideoDrawing? _drawing;

    public MediaPlayer? Player
    {
        get => _player;
        set
        {
            if (ReferenceEquals(_player, value))
                return;

            if (_player != null)
                _player.MediaOpened -= OnMediaOpened;

            _player = value;
            if (_player == null)
            {
                _drawing = null;
            }
            else
            {
                _drawing = new VideoDrawing
                {
                    Player = _player,
                    Rect = new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight))
                };
                _player.MediaOpened += OnMediaOpened;
            }

            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_drawing == null)
            return;

        UpdateDrawingRect();
        dc.DrawDrawing(_drawing);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateDrawingRect();
        InvalidateVisual();
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        UpdateDrawingRect();
        InvalidateVisual();
    }

    private void UpdateDrawingRect()
    {
        if (_drawing == null)
            return;

        var width = Math.Max(1, ActualWidth);
        var height = Math.Max(1, ActualHeight);
        var videoWidth = _player?.NaturalVideoWidth ?? 0;
        var videoHeight = _player?.NaturalVideoHeight ?? 0;

        if (videoWidth <= 0 || videoHeight <= 0)
        {
            _drawing.Rect = new Rect(0, 0, width, height);
            return;
        }

        var scale = Math.Min(width / videoWidth, height / videoHeight);
        var drawWidth = videoWidth * scale;
        var drawHeight = videoHeight * scale;
        _drawing.Rect = new Rect((width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight);
    }
}
