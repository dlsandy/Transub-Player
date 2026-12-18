using TransubPlayer.Core;
using TransubPlayer.Core.Mt;

namespace TransubPlayer.Engine.Runtime;

/// <summary>Owns ASR/MT work for the headless host; emits protocol events on the UI thread of Program.</summary>
internal sealed class EngineRuntime : IAsyncDisposable
{
    private readonly EngineHostSession _session;
    private readonly Action<EngineMessage> _emit;
    private readonly object _gate = new();
    private readonly ManagedLlamaServer _llama = new();
    private CancellationTokenSource? _jobCts;
    private Task? _jobTask;
    private WhisperAsrRunner? _asr;
    private string _dataRoot = EnginePaths.DefaultDataRoot();
    private string? _llmBaseUrl = Environment.GetEnvironmentVariable("TRANSUB_PRO_LLM_BASE_URL");
    private bool _managedMt = true;
    private string _translateModelId = ManagedLlmCatalog.TranslateGemma4BId;
    private int _mtDownloadGeneration;

    private void ApplyTranslateModelId(EngineMessage msg)
    {
        var raw = msg.TranslateModelId ?? msg.Id;
        if (string.IsNullOrWhiteSpace(raw)) return;
        // download_model kind=asr uses Id for whisper — ignore non-MT ids here when kind is set.
        var kind = (msg.Kind ?? "").Trim().ToLowerInvariant();
        if (kind is "asr" or "whisper" or "turbo") return;
        _translateModelId = ManagedLlmCatalog.Normalize(raw);
    }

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
            case "ensure_mt":
                return HandleEnsureMt(msg);
            case "open":
                var opened = _session.Handle(msg);
                StartJob(msg);
                return opened;
            case "seek":
                // Protocol ack only. Client sends a fresh `open` with start_from for hard restart.
                return _session.Handle(msg);
            case "cancel":
                CancelJobAndWait(TimeSpan.FromSeconds(2));
                return _session.Handle(msg);
            case "shutdown":
                CancelJobAndWait(TimeSpan.FromSeconds(2));
                _llama.Stop();
                return _session.Handle(msg);
            case "configure":
                if (!string.IsNullOrWhiteSpace(msg.DataRoot))
                    _dataRoot = msg.DataRoot!;
                if (!string.IsNullOrWhiteSpace(msg.LlmBaseUrl))
                    _llmBaseUrl = msg.LlmBaseUrl;
                if (msg.ManagedMt is { } managedCfg)
                    _managedMt = managedCfg;
                ApplyTranslateModelId(msg);
                return [new EngineMessage { Op = "status", Text = "configured", Path = _dataRoot }];
            default:
                return _session.Handle(msg);
        }
    }

    private IReadOnlyList<EngineMessage> HandleDownload(EngineMessage msg)
    {
        var kind = (msg.Kind ?? "asr").Trim().ToLowerInvariant();
        if (kind is "asr" or "whisper" or "turbo")
        {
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

        if (kind is "mt" or "llm" or "gguf" or "llama")
        {
            if (!_managedMt)
                return [new EngineMessage { Op = "error", Message = "managed_mt_disabled", Kind = "mt" }];
            ApplyTranslateModelId(msg);
            var modelId = _translateModelId;
            var gen = Interlocked.Increment(ref _mtDownloadGeneration);
            _ = Task.Run(async () =>
            {
                try
                {
                    await ManagedLlmInstaller.EnsureAllAsync(
                        _dataRoot,
                        s => _emit(new EngineMessage { Op = "status", Text = s, Kind = "mt", Id = modelId }),
                        CancellationToken.None,
                        modelId).ConfigureAwait(false);
                    if (gen != _mtDownloadGeneration) return;
                    _emit(new EngineMessage
                    {
                        Op = "status",
                        Text = "mt_runtime_ready",
                        Kind = "mt",
                        Id = modelId,
                    });
                    // Auto-spawn after install — Mac restarts ASR on id=spawned.
                    await TryEnsureMtAsync(forceSpawn: true, preferCpu: true, recoverySignal: true, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _emit(new EngineMessage { Op = "error", Message = "download_failed:" + ex.Message, Kind = "mt", Id = modelId });
                }
            });
            return [new EngineMessage { Op = "status", Text = "download_started", Kind = "mt", Id = modelId }];
        }

        return [new EngineMessage { Op = "error", Message = "unsupported_model_kind:" + kind }];
    }

    private IReadOnlyList<EngineMessage> HandleEnsureMt(EngineMessage msg)
    {
        if (!string.IsNullOrWhiteSpace(msg.DataRoot))
            _dataRoot = msg.DataRoot!;
        if (!string.IsNullOrWhiteSpace(msg.LlmBaseUrl))
            _llmBaseUrl = msg.LlmBaseUrl;
        if (msg.ManagedMt is { } managedEnsure)
            _managedMt = managedEnsure;
        ApplyTranslateModelId(msg);
        if (!_managedMt)
            return [new EngineMessage { Op = "error", Message = "managed_mt_disabled", Kind = "mt" }];

        _ = Task.Run(async () =>
        {
            try
            {
                await TryEnsureMtAsync(forceSpawn: true, preferCpu: false, recoverySignal: true, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _emit(new EngineMessage { Op = "error", Message = "ensure_mt_failed:" + ex.Message, Kind = "mt" });
            }
        });
        return [new EngineMessage { Op = "status", Text = "ensure_mt_started", Kind = "mt" }];
    }

    private void StartJob(EngineMessage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Media))
            return;
        if (msg.Live == true)
        {
            _emit(new EngineMessage { Op = "status", Text = "live_asr_queued", Media = msg.Media });
        }

        // Wait for prior job to leave Whisper gate before starting another on the same runner.
        CancelJobAndWait(TimeSpan.FromSeconds(3));
        if (!string.IsNullOrWhiteSpace(msg.DataRoot))
            _dataRoot = msg.DataRoot!;
        if (!string.IsNullOrWhiteSpace(msg.LlmBaseUrl))
            _llmBaseUrl = msg.LlmBaseUrl;
        if (msg.ManagedMt is { } managedOpen)
            _managedMt = managedOpen;
        ApplyTranslateModelId(msg);

        // Recreate runner when data root changes so paths stay consistent.
        if (_asr is null)
            _asr = new WhisperAsrRunner(_dataRoot, _emit);

        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _jobCts = cts;
        }

        var media = msg.Media!;
        var translate = msg.Translate != false;
        var lang = msg.Src ?? "auto";
        var tgt = msg.Tgt;
        var start = msg.StartFrom ?? 0;
        var duration = msg.Duration;
        var llm = _llmBaseUrl;
        var allowManaged = _managedMt;
        var mtModel = _translateModelId;
        var runner = _asr;

        _jobTask = Task.Run(async () =>
        {
            try
            {
                if (translate)
                    llm = await ResolveLlmForJobAsync(llm, allowManaged, cts.Token).ConfigureAwait(false);

                await runner.RunVodAsync(
                    media,
                    lang,
                    translate,
                    tgt,
                    llm,
                    start,
                    duration,
                    cts.Token,
                    translateModelId: mtModel).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _emit(new EngineMessage { Op = "status", Text = "cancelled", Media = media });
            }
            catch (ObjectDisposedException)
            {
                _emit(new EngineMessage { Op = "status", Text = "cancelled", Media = media });
            }
            catch (Exception ex)
            {
                _emit(new EngineMessage { Op = "error", Message = ex.Message, Media = media });
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Prefer a healthy configured URL; otherwise spawn managed llama if installed;
    /// otherwise emit need_model and continue (ASR still runs; MT recovers later).
    /// </summary>
    private async Task<string?> ResolveLlmForJobAsync(string? configured, bool allowManaged, CancellationToken ct)
    {
        // Managed path: EnsureRunning owns adopt-vs-spawn (wrong model → free port), Win parity.
        if (allowManaged && PrefersManagedMt(configured) && ManagedLlmInstaller.IsReady(_dataRoot, _translateModelId))
        {
            try
            {
                return await TryEnsureMtAsync(forceSpawn: true, preferCpu: true, recoverySignal: false, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _emit(new EngineMessage { Op = "degraded", Reason = "mt_start_failed:" + ex.Message });
                return configured ?? ManagedLlmCatalog.DefaultV1Url;
            }
        }

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured))
            candidates.Add(configured!);
        if (allowManaged)
            candidates.Add(ManagedLlmCatalog.DefaultV1Url);

        foreach (var c in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await ManagedLlamaServer.IsHealthyAsync(c, ct).ConfigureAwait(false))
            {
                _llmBaseUrl = OpenAiNumberedMtClient.NormalizeV1BaseUrl(c);
                _emit(new EngineMessage
                {
                    Op = "status",
                    Text = "mt_ready",
                    Kind = "mt",
                    LlmBaseUrl = _llmBaseUrl,
                    Id = "job_bind",
                });
                return _llmBaseUrl;
            }
        }

        if (!allowManaged || !PrefersManagedMt(configured))
            return configured ?? ManagedLlmCatalog.DefaultV1Url;

        var spec = ManagedLlmCatalog.ResolveSpec(_translateModelId);
        _emit(new EngineMessage
        {
            Op = "need_model",
            Kind = "mt",
            Id = spec.Id,
            Message = spec.DisplayName + " + llama-server",
        });
        return configured ?? ManagedLlmCatalog.DefaultV1Url;
    }

    /// <summary>
    /// Win always tries local advanced-llm when the configured URL is loopback.
    /// Remote OpenAI-compatible hosts stay external-only (no spawn / need_model).
    /// </summary>
    private static bool PrefersManagedMt(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured)) return true;
        try
        {
            var root = OpenAiNumberedMtClient.ServerRootFromV1(
                OpenAiNumberedMtClient.NormalizeV1BaseUrl(configured));
            var host = new Uri(root).Host;
            return host is "127.0.0.1" or "localhost" or "::1";
        }
        catch
        {
            return true;
        }
    }

    private async Task<string?> TryEnsureMtAsync(
        bool forceSpawn,
        bool preferCpu,
        bool recoverySignal,
        CancellationToken ct)
    {
        if (!forceSpawn
            && !string.IsNullOrWhiteSpace(_llmBaseUrl)
            && await ManagedLlamaServer.IsHealthyAsync(_llmBaseUrl, ct).ConfigureAwait(false))
        {
            return OpenAiNumberedMtClient.NormalizeV1BaseUrl(_llmBaseUrl);
        }

        if (!ManagedLlmInstaller.IsReady(_dataRoot, _translateModelId))
        {
            var missing = ManagedLlmCatalog.ResolveSpec(_translateModelId);
            _emit(new EngineMessage
            {
                Op = "need_model",
                Kind = "mt",
                Id = missing.Id,
            });
            return _llmBaseUrl;
        }

        _emit(new EngineMessage { Op = "status", Text = "starting_mt", Kind = "mt", Id = _translateModelId });
        var v1 = await _llama.EnsureRunningAsync(
            _dataRoot,
            preferredBaseOrV1: _llmBaseUrl ?? ManagedLlmCatalog.DefaultV1Url,
            log: s =>
            {
                // Keep chatty llama logs off the status bar; surface milestones only.
                if (s.StartsWith("mt_", StringComparison.Ordinal)
                    || s.StartsWith("[llama]", StringComparison.Ordinal)
                       && s.Contains("error", StringComparison.OrdinalIgnoreCase))
                {
                    _emit(new EngineMessage { Op = "status", Text = s, Kind = "mt", LlmBaseUrl = _llama.V1Url, Id = _translateModelId });
                }
            },
            ct,
            preferCpu: preferCpu,
            modelId: _translateModelId).ConfigureAwait(false);
        _llmBaseUrl = v1;
        // job_bind = URL consumed by the in-flight open; spawned = Mac should recover ASR.
        _emit(new EngineMessage
        {
            Op = "status",
            Text = "mt_ready",
            Kind = "mt",
            LlmBaseUrl = v1,
            Id = recoverySignal ? "spawned" : "job_bind",
        });
        return v1;
    }

    private void CancelJobAndWait(TimeSpan timeout)
    {
        CancellationTokenSource? cts;
        Task? job;
        lock (_gate)
        {
            cts = _jobCts;
            job = _jobTask;
        }

        try { cts?.Cancel(); } catch { /* ignore */ }

        if (job is not null)
        {
            try { job.Wait(timeout); } catch { /* ignore */ }
        }

        lock (_gate)
        {
            if (ReferenceEquals(_jobCts, cts))
            {
                try { cts?.Dispose(); } catch { /* ignore */ }
                _jobCts = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancelJobAndWait(TimeSpan.FromSeconds(2));
        _llama.Dispose();
        if (_asr is not null)
            await _asr.DisposeAsync().ConfigureAwait(false);
        _asr = null;
    }
}
