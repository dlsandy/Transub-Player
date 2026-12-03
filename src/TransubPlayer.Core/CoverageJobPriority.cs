namespace TransubPlayer.Core;

/// <summary>ASR/MT work classes for the coverage scheduler.</summary>
public enum CoverageJobKind
{
    PlayheadNear = 0,
    SpeculativeAhead = 1,
    PlaylistPrefetch = 2,
    LiveRolling = 3,
}

/// <summary>Lower number = higher priority.</summary>
public static class CoverageJobPriorities
{
    public static int Rank(CoverageJobKind kind) => (int)kind;
}

/// <summary>In-memory priority queue for subtitle coverage work units.</summary>
public sealed class AsrMtPriorityQueue
{
    private readonly object _gate = new();
    private readonly PriorityQueue<CoverageWorkItem, (int Rank, long Ticks)> _queue = new();
    private int _count;

    public int Count
    {
        get { lock (_gate) return _count; }
    }

    public void Enqueue(CoverageWorkItem item)
    {
        lock (_gate)
        {
            _queue.Enqueue(item, (CoverageJobPriorities.Rank(item.Kind), item.EnqueuedUtc.Ticks));
            _count++;
        }
    }

    public bool TryDequeue(out CoverageWorkItem item)
    {
        lock (_gate)
        {
            if (!_queue.TryDequeue(out item!, out _))
            {
                item = default!;
                return false;
            }

            _count = Math.Max(0, _count - 1);
            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            while (_queue.TryDequeue(out _, out _)) { }
            _count = 0;
        }
    }

    public void RemoveWhere(Func<CoverageWorkItem, bool> predicate)
    {
        lock (_gate)
        {
            if (_count == 0) return;
            var keep = new List<CoverageWorkItem>(_count);
            while (_queue.TryDequeue(out var item, out _))
            {
                if (!predicate(item))
                    keep.Add(item);
            }

            _count = 0;
            foreach (var item in keep)
            {
                _queue.Enqueue(item, (CoverageJobPriorities.Rank(item.Kind), item.EnqueuedUtc.Ticks));
                _count++;
            }
        }
    }
}

public sealed record CoverageWorkItem(
    CoverageJobKind Kind,
    string MediaPath,
    double StartFromSeconds,
    DateTime EnqueuedUtc,
    string? CorrelationId = null);
