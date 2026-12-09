namespace SkrinshoterClone.Models;

/// <summary>Фрагмент исходной записи, который остаётся в монтаже.</summary>
public sealed class VideoClip
{
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }

    public TimeSpan SourceDuration => End - Start;

    public VideoClip Clone() => new() { Start = Start, End = End };
}
