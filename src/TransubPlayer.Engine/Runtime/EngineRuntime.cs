using TransubPlayer.Core;

namespace TransubPlayer.Engine.Runtime;

/// <summary>Owns ASR/MT work for the headless host; emits protocol events on the UI thread of Program.</summary>
internal sealed class EngineRuntime : IAsyncDisposable
{
    private readonly EngineHostSession _session;
    private readonly Action<EngineMessage> _emit;
    private readonly object _gate = new();
    private CancellationTokenSource? _jobCts;
    private Task? _jobTask;
    private WhisperAsrRunner? _asr;
    private string _dataRoot = EnginePaths.DefaultDataRoot();
    private string? _llmBaseUrl = Environment.GetEnvironmentVariable("TRANSUB_PRO_LLM_BASE_URL");

    public EngineRuntime(EngineHostSession session, Action<EngineMessage> emit)
    {
        _session = session;
        _emit = emit;
    }

    public IReadOnlyList<EngineMessage> Handle(EngineMessage msg)
    {
        var op = (msg.Op ?? "").Trim().ToLowerInvariant();
        switch (op)
        {
            case "download_model":
                return HandleDownload(msg);
            case "open":
                var opened = _session.Handle(msg);
                StartJob(msg);
                return opened;
            case "seek":
                // Protocol ack only. Client sends a fresh `open` with start_from for hard restart.
                return _session.Handle(msg);
            case "cancel":
                CancelJob();
                return _session.Handle(msg);
            case "shutdown":
                CancelJob();
                return _session.Handle(msg);
            case "configure":
                if (!string.IsNullOrWhiteSpace(msg.DataRoot))
                    _dataRoot = msg.DataRoot!;
                if (!string.IsNullOrWhiteSpace(msg.LlmBaseUrl))
                    _llmBaseUrl = msg.LlmBaseUrl;
                return [new EngineMessage { Op = "status", Text = "configured", Path = _dataRoot }];
            default:
                return _session.Handle(msg);
        }
    }

    private IReadOnlyList<EngineMessage> HandleDownload(EngineMessage msg)
    {
        var kind = (msg.Kind ?? "asr").Trim().ToLowerInvariant();
        if (kind is not ("asr" or "whisper" or "turbo"))
            return [new EngineMessage { Op = "error", Message = "unsupported_model_kind:" + kind }];

        _ = Task.Run(async () =>
        {
            try
            {
                await AsrModelDownloader.EnsureTurboAsync(
                    _dataRoot,
                    s => _emit(new EngineMessage { Op = "status", Text = s }),
                    CancellationToken.None).ConfigureAwait(false);
                _emit(new EngineMessage { Op = "status", Text = "asr_model_ready", Id = "ggml-large-v3-turbo" });
            }
            catch (Exception ex)
            {
                _emit(new EngineMessage { Op = "error", Message = "download_failed:" + ex.Message });
            }
        });

        return [new EngineMessage { Op = "status", Text = "download_started", Kind = "asr" }];
    }

    private void StartJob(EngineMessage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Media))
            return;
        if (msg.Live == true)
        {
            _emit(new EngineMessage { Op = "status", Text = "live_asr_queued", Media = msg.Media });
            // Live rolling uses same runner with short windows starting at playhead; for MVP run VOD path.
        }

        CancelJob();
        if (!string.IsNullOrWhiteSpace(msg.DataRoot))
            _dataRoot = msg.DataRoot!;
        if (!string.IsNullOrWhiteSpace(msg.LlmBaseUrl))
            _llmBaseUrl = msg.LlmBaseUrl;

        var cts = new CancellationTokenSource();
        _jobCts = cts;
        var media = msg.Media!;
        var translate = msg.Translate != false;
        var lang = msg.Src ?? "auto";
        var tgt = msg.Tgt;
        var start = msg.StartFrom ?? 0;
        var duration = msg.Duration;

        _jobTask = Task.Run(async () =>
        {
            try
            {
                _asr ??= new WhisperAsrRunner(_dataRoot, _emit);
                await _asr.RunVodAsync(
                    media,
                    lang,
                    translate,
                    tgt,
                    _llmBaseUrl,
                    start,
                    duration,
                    cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _emit(new EngineMessage { Op = "status", Text = "cancelled", Media = media });
            }
            catch (Exception ex)
            {
                _emit(new EngineMessage { Op = "error", Message = ex.Message, Media = media });
            }
        }, cts.Token);
    }

    private void CancelJob()
    {
        try { _jobCts?.Cancel(); } catch { /* ignore */ }
        lock (_gate)
        {
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancelJob();
        var t = _jobTask;
        if (t is not null)
        {
            try { await Task.WhenAny(t, Task.Delay(2000)).ConfigureAwait(false); } catch { /* ignore */ }
        }
        if (_asr is not null)
            await _asr.DisposeAsync().ConfigureAwait(false);
    }
}
