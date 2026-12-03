namespace TransubPlayer.Core;

/// <summary>
/// Decides what ASR/MT work to run next given playhead, frontiers, and idle capacity.
/// Pure policy — hosts execute jobs via <see cref="IAsrEngine"/> / translate ports.
/// </summary>
public sealed class SubtitleCoverageScheduler
{
    private readonly AsrMtPriorityQueue _queue = new();

    public AsrMtPriorityQueue Queue => _queue;

    public void RequestPlayheadRestart(string mediaPath, double playheadSeconds)
    {
        _queue.RemoveWhere(x =>
            x.Kind is CoverageJobKind.PlayheadNear or CoverageJobKind.SpeculativeAhead
            && string.Equals(x.MediaPath, mediaPath, StringComparison.OrdinalIgnoreCase));

        var start = AdaptiveChunkPolicy.AlignRestartStart(playheadSeconds);
        _queue.Enqueue(new CoverageWorkItem(
            CoverageJobKind.PlayheadNear,
            mediaPath,
            start,
            DateTime.UtcNow));
    }

    public void RequestSpeculativeAhead(string mediaPath, double coveredThrough, double playhead, double duration)
    {
        var next = AdaptiveChunkPolicy.NextSpeculativeStart(coveredThrough, playhead, duration);
        if (next <= coveredThrough + 0.25)
            return;

        _queue.RemoveWhere(x =>
            x.Kind == CoverageJobKind.SpeculativeAhead
            && string.Equals(x.MediaPath, mediaPath, StringComparison.OrdinalIgnoreCase));

        _queue.Enqueue(new CoverageWorkItem(
            CoverageJobKind.SpeculativeAhead,
            mediaPath,
            coveredThrough,
            DateTime.UtcNow));
    }

    public void RequestPrefetch(string mediaPath)
    {
        _queue.Enqueue(new CoverageWorkItem(
            CoverageJobKind.PlaylistPrefetch,
            mediaPath,
            0,
            DateTime.UtcNow));
    }

    public void RequestLiveRolling(string mediaPath, double windowStart)
    {
        _queue.Enqueue(new CoverageWorkItem(
            CoverageJobKind.LiveRolling,
            mediaPath,
            windowStart,
            DateTime.UtcNow));
    }

    public bool TryTakeNext(out CoverageWorkItem item) => _queue.TryDequeue(out item);

    public void Clear() => _queue.Clear();
}
