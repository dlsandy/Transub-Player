namespace TransubPlayer.Core;

/// <summary>
/// Stateful protocol handler for <see cref="EngineProtocol"/> (used by TransubPlayer.Engine).
/// Keeps job/frontier bookkeeping without pulling Whisper into the headless host yet.
/// </summary>
public sealed class EngineHostSession
{
    private readonly SubtitleCoverageScheduler _scheduler = new();
    private readonly object _gate = new();
    private string? _media;
    private bool _live;
    private bool _translate;
    private string? _watchStrategy;
    private double _srcFrontier;
    private double _zhFrontier;
    private int _jobSerial;

    public string? Media
    {
        get { lock (_gate) return _media; }
    }

    public bool HasJob
    {
        get { lock (_gate) return _media is not null; }
    }

    public IReadOnlyList<EngineMessage> Handle(EngineMessage msg)
    {
        var op = (msg.Op ?? "").Trim().ToLowerInvariant();
        return op switch
        {
            "ping" => [new EngineMessage { Op = "pong" }],
            "open" => HandleOpen(msg),
            "seek" => HandleSeek(msg),
            "cancel" => HandleCancel(),
            "shutdown" => HandleShutdown(),
            _ => [new EngineMessage { Op = "error", Message = $"unknown_op:{msg.Op}" }],
        };
    }

    private List<EngineMessage> HandleOpen(EngineMessage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Media))
            return [new EngineMessage { Op = "error", Message = "media_required" }];

        lock (_gate)
        {
            _media = msg.Media;
            _live = msg.Live == true;
            _translate = msg.Translate != false;
            _watchStrategy = msg.WatchStrategy;
            _srcFrontier = Math.Max(0, msg.StartFrom ?? 0);
            _zhFrontier = 0;
            _jobSerial++;
            _scheduler.Clear();
            if (_live)
                _scheduler.RequestLiveRolling(_media, _srcFrontier);
            else
                _scheduler.RequestPlayheadRestart(_media, _srcFrontier);
        }

        var events = new List<EngineMessage>
        {
            new()
            {
                Op = "status",
                Text = _live ? "live_asr_queued" : "vod_asr_queued",
                Media = msg.Media,
            },
            new() { Op = "src_frontier", Seconds = _srcFrontier, Media = msg.Media },
        };
        if (!_translate)
            events.Add(new EngineMessage { Op = "degraded", Reason = "translate_off", Media = msg.Media });
        return events;
    }

    private List<EngineMessage> HandleSeek(EngineMessage msg)
    {
        lock (_gate)
        {
            if (_media is null)
                return [new EngineMessage { Op = "error", Message = "no_job" }];
            var pos = Math.Max(0, msg.Position ?? 0);
            if (!_live)
                _scheduler.RequestPlayheadRestart(_media, pos);
            return
            [
                new EngineMessage { Op = "status", Text = "seek_ack", Seconds = pos, Media = _media },
            ];
        }
    }

    private List<EngineMessage> HandleCancel()
    {
        lock (_gate)
        {
            _scheduler.Clear();
            var media = _media;
            _media = null;
            _live = false;
            return
            [
                new EngineMessage { Op = "status", Text = "cancelled", Media = media },
            ];
        }
    }

    private List<EngineMessage> HandleShutdown()
    {
        lock (_gate)
        {
            _scheduler.Clear();
            _media = null;
            _live = false;
        }

        return
        [
            new EngineMessage { Op = "status", Text = "shutdown" },
        ];
    }

    /// <summary>Test/host helper: advance frontiers after a simulated recognition slice.</summary>
    public EngineMessage ReportSrcFrontier(double seconds)
    {
        lock (_gate)
        {
            _srcFrontier = Math.Max(_srcFrontier, seconds);
            return new EngineMessage { Op = "src_frontier", Seconds = _srcFrontier, Media = _media };
        }
    }

    public EngineMessage ReportZhFrontier(double seconds)
    {
        lock (_gate)
        {
            _zhFrontier = Math.Max(_zhFrontier, seconds);
            return new EngineMessage { Op = "zh_frontier", Seconds = _zhFrontier, Media = _media };
        }
    }

    public bool TryTakeWork(out CoverageWorkItem item) => _scheduler.TryTakeNext(out item);
}
