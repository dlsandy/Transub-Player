namespace TransubPlayer.Core.Subtitles;

/// <summary>Platform-agnostic subtitle cue for preview SRT writers and frontier math.</summary>
public sealed class SubtitleCue
{
    public int Index { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Translated line (any MT target). Empty when source-only.</summary>
    public string Zh { get; set; } = "";
}
