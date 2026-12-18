using System.Windows;
using System.Windows.Media;
using SkrinshoterClone.Services;

namespace SkrinshoterClone.Views;

/// <summary>
/// Слой предпросмотра рамок редактируемости. Не участвует в hit-testing.
/// </summary>
public sealed class EditableFrameLayer : FrameworkElement
{
    private IReadOnlyList<EditableFrameVisual> _frames = Array.Empty<EditableFrameVisual>();

    public void SetFrames(IReadOnlyList<EditableFrameVisual>? frames)
    {
        _frames = frames ?? Array.Empty<EditableFrameVisual>();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_frames.Count == 0)
            return;
        EditableFrameCodec.DrawFrames(dc, _frames);
    }
}
