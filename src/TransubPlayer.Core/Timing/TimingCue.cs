namespace TransubPlayer.Core.Timing;

/// <summary>Lightweight cue used by PCM timing polish (seconds on the media clock).</summary>
public sealed class TimingCue
{
    public double Start { get; set; }
    public double End { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Optional word/char stamps; cleared when <see cref="WordStampCollapse.LooksCollapsed"/>.</summary>
    public List<WordStamp>? Words { get; set; }
}

/// <summary>Word-level stamp in seconds (relative or absolute — caller must be consistent).</summary>
public readonly record struct WordStamp(double Start, double End, string? Text = null);
