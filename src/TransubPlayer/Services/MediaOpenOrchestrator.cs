namespace TransubPlayer.Services;

/// <summary>
/// 2.0 split target: open-media sequencing (resolve stream, restore session, pick subtitle source).
/// Logic still largely lives in <see cref="PreviewController"/>; this type holds generation tokens
/// so new call sites do not grow the monolith further.
/// </summary>
internal sealed class MediaOpenOrchestrator
{
    private int _generation;

    public int MediaGeneration => Volatile.Read(ref _generation);

    public int BumpGeneration() => Interlocked.Increment(ref _generation);

    public void Reset() => Interlocked.Exchange(ref _generation, 0);
}
