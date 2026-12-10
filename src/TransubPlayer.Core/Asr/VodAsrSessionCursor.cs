namespace TransubPlayer.Core.Asr;

/// <summary>
/// Shared VOD window planner for Windows <c>AsrPipeline</c> and Engine <c>WhisperAsrRunner</c>.
/// Hosts may call <see cref="TryPeek"/> with an updated duration each iteration (live length growth).
/// </summary>
public sealed class VodAsrSessionCursor
{
    private double _cursor;
    private int _windowIndex;
    private bool _isFirst = true;

    public VodAsrSessionCursor(double startFromSeconds, double duration, double minTailSec = 0.35, bool alignRestart = true)
    {
        if (startFromSeconds > 0.5 && alignRestart)
            _cursor = AdaptiveChunkPolicy.AlignRestartStart(startFromSeconds);
        else
            _cursor = Math.Max(0, startFromSeconds);
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, duration - minTailSec));
    }

    public double Cursor => _cursor;
    public int WindowIndex => _windowIndex;
    public bool IsFirstWindow => _isFirst;

    public bool TryPeek(double duration, out VodAsrChunk chunk, double minTailSec = 0.35, double? playheadSeconds = null)
    {
        var remaining = duration - _cursor;
        if (remaining <= 0.05)
        {
            chunk = default;
            return false;
        }

        var window = AdaptiveChunkPolicy.WindowForPlayhead(_cursor, playheadSeconds, _windowIndex);
        var len = Math.Min(window, Math.Max(minTailSec, remaining));
        var start = _cursor;
        var overlapFloor = _isFirst
            ? double.NegativeInfinity
            : start + AdaptiveChunkPolicy.OverlapSec;
        var next = start + len - AdaptiveChunkPolicy.OverlapSec;
        chunk = new VodAsrChunk(_windowIndex, start, len, overlapFloor, next);
        return true;
    }

    /// <summary>True when this window is the last useful step (would not advance the grid).</summary>
    public bool WouldStall(in VodAsrChunk chunk)
        => chunk.NextCursor <= _cursor + 0.05;

    /// <summary>Advance after a successful window or a silent/VAD skip covering the same span.</summary>
    public void Commit(in VodAsrChunk chunk)
    {
        _cursor = chunk.NextCursor;
        _isFirst = false;
        _windowIndex++;
    }

    /// <summary>Fixed-duration helper for hosts that do not extend length mid-job.</summary>
    public static IEnumerable<VodAsrChunk> Iterate(double duration, double startFromSeconds, double minTailSec = 0.35)
    {
        var session = new VodAsrSessionCursor(startFromSeconds, duration, minTailSec);
        while (session.TryPeek(duration, out var chunk, minTailSec))
        {
            yield return chunk;
            if (session.WouldStall(chunk))
                yield break;
            session.Commit(chunk);
        }
    }
}
