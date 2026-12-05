using System.Text.Json;
using TransubPlayer.Core;
using TransubPlayer.Core.Asr;
using TransubPlayer.Core.Subtitles;
using TransubPlayer.Localization;
using Whisper.net;
using Whisper.net.Ggml;

namespace TransubPlayer.Services;

/// <summary>
/// In-process ASR via Whisper.net (whisper.cpp). Replaces the former Python engine-lite HTTP session.
/// </summary>
internal sealed class AsrPipeline : IDisposable
{
    /// <summary>Steady-state window length (seconds). Delegates to <see cref="AdaptiveChunkPolicy"/>.</summary>
    internal static double ChunkSec => AdaptiveChunkPolicy.SteadyChunkSec;
    internal static double ChunkOverlapSec => AdaptiveChunkPolicy.OverlapSec;
    /// <summary>Shorter first window so the first on-screen cue arrives sooner.</summary>
    internal static double FirstChunkSec => AdaptiveChunkPolicy.FirstChunkSec;
    internal static double ChunkStepSec => AdaptiveChunkPolicy.ChunkStepSec;

    private readonly AppSettings _settings;
    private readonly Action<string> _status;
    private readonly Action<string> _log;
    private readonly SemaphoreSlim _jobGate = new(1, 1);
    private readonly SemaphoreSlim _factoryGate = new(1, 1);

    private WhisperFactory? _factory;
    private string? _loadedModelPath;
    private bool _factoryGpu;
    private CancellationTokenSource? _jobCts;
    private Task? _runTask;
    private string? _jobId;
    private string _modelsRoot = "";
    private bool _tenVadMissingLogged;

    public string EngineLabel => Loc.Get("Settings.Engine.Embedded");
    public string ModelsRoot => _modelsRoot;
    public EngineCapabilities? Capabilities { get; private set; }
    public string? JobId => _jobId;
    public bool IsConnected { get; private set; }
    /// <summary>
    /// True while a job is booked or its run task is still winding down after cancel.
    /// Must stay true until native Whisper releases the factory — otherwise ReleaseGpu /
    /// a second job can dispose Vulkan mid-<c>ProcessAsync</c> and freeze the GPU driver.
    /// </summary>
    public bool HasActiveJob => _jobId is not null || IsRunTaskAlive;

    private bool IsRunTaskAlive
    {
        get
        {
            var t = _runTask;
            return t is { IsCompleted: false };
        }
    }

    public AsrPipeline(AppSettings settings, Action<string> status, Action<string> log)
    {
        _settings = settings;
        _status = status;
        _log = log;
    }

    public Task EnsureReadyAsync(CancellationToken ct)
    {
        _modelsRoot = AsrModelStore.ResolveModelsRoot(_settings);
        IsConnected = true;
        Capabilities = AsrRuntime.EnrichCapabilities(
            EngineCapabilities.ForEmbedded(_modelsRoot), _settings);
        return Task.CompletedTask;
    }

    public Task RefreshCapabilitiesAsync(CancellationToken ct)
    {
        Capabilities = AsrRuntime.EnrichCapabilities(
            EngineCapabilities.ForEmbedded(_modelsRoot), _settings);
        return Task.CompletedTask;
    }

    public Task RebindAfterSettingsAsync(CancellationToken ct)
    {
        _modelsRoot = AsrModelStore.ResolveModelsRoot(_settings);
        // Never dispose the factory between ASR chunks — ProcessAsync may still need it.
        if (!HasActiveJob && _factoryGate.Wait(0))
        {
            try { ReleaseModel(); }
            finally { _factoryGate.Release(); }
        }

        Capabilities = AsrRuntime.EnrichCapabilities(
            EngineCapabilities.ForEmbedded(_modelsRoot), _settings);
        return Task.CompletedTask;
    }

    public async Task<RuntimePacks> EnsureAsrModelAsync(CancellationToken ct)
    {
        await EnsureReadyAsync(ct).ConfigureAwait(false);
        var preferred = ModelPicker.InstallTarget(_settings.AsrModel);
        var packs = RuntimePacks.FromDisk(_modelsRoot);
        if (AsrQualities.IsUsable(preferred, packs) || AsrModelStore.IsInstalled(_modelsRoot, preferred))
            return RuntimePacks.FromDisk(_modelsRoot);

        await AsrModelStore.EnsureTurboAsync(_modelsRoot, _settings.HfEndpoint, _status, _log, ct).ConfigureAwait(false);
        return RuntimePacks.FromDisk(_modelsRoot);
    }

    public Task<RuntimePacks> ProbePacksAsync(CancellationToken ct)
        => Task.FromResult(RuntimePacks.FromDisk(_modelsRoot));

    public Task DownloadModelsAsync(IReadOnlyList<string> modelIds, CancellationToken ct)
    {
        foreach (var id in modelIds)
        {
            ct.ThrowIfCancellationRequested();
            if (string.Equals(ModelPicker.InstallTarget(id), ModelPicker.Turbo, StringComparison.OrdinalIgnoreCase))
                return AsrModelStore.EnsureTurboAsync(_modelsRoot, _settings.HfEndpoint, _status, _log, ct);
        }

        return Task.CompletedTask;
    }

    public Task EnsureGpuAsync(CancellationToken ct) => Task.CompletedTask;

    public Task ReleaseGpuAsync(CancellationToken ct)
    {
        // Only release when idle — mid-job ReleaseModel would dispose under ProcessAsync
        // (factory gate is free between chunks during WAV extract).
        if (HasActiveJob) return Task.CompletedTask;
        if (!_factoryGate.Wait(0))
            return Task.CompletedTask;
        try
        {
            if (HasActiveJob) return Task.CompletedTask;
            ReleaseModel();
        }
        finally
        {
            _factoryGate.Release();
        }

        return Task.CompletedTask;
    }

    public async Task StartJobAsync(
        AsrJobRequest job,
        CancellationToken outerCt,
        Func<Task> onDone,
        Action<string> onFinished,
        Func<Task>? onSourceFlushed = null)
    {
        await _jobGate.WaitAsync(outerCt).ConfigureAwait(false);
        try
        {
            await CancelJobCoreAsync(CancellationToken.None).ConfigureAwait(false);
            await WaitForRunTaskIdleAsync(outerCt).ConfigureAwait(false);
            _jobCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            var token = _jobCts.Token;
            _jobId = Guid.NewGuid().ToString("N")[..8];
            var id = _jobId;
            _log(Loc.Format("Main.Status.AsrJobCreated", id));
            _runTask = RunJobAsync(job, id, token, onDone, onFinished, onSourceFlushed);
        }
        finally
        {
            _jobGate.Release();
        }
    }

    public async Task<bool> RunJobAndWaitAsync(
        AsrJobRequest job,
        CancellationToken ct,
        Func<bool>? shouldAbort = null)
    {
        // Hold the gate only for bookkeeping (same as StartJobAsync) so CancelJobAsync
        // can interrupt a long prefetch without waiting for the whole job to finish.
        Task run;
        await _jobGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (shouldAbort?.Invoke() == true)
                throw new OperationCanceledException(ct);

            await CancelJobCoreAsync(CancellationToken.None).ConfigureAwait(false);
            await WaitForRunTaskIdleAsync(ct).ConfigureAwait(false);
            if (shouldAbort?.Invoke() == true)
                throw new OperationCanceledException(ct);

            _jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = _jobCts.Token;
            _jobId = Guid.NewGuid().ToString("N")[..8];
            var id = _jobId;
            _log(Loc.Format("Main.Status.AsrPrefetchJobCreated", id));
            _runTask = RunJobAsync(job, id, token, onDone: () => Task.CompletedTask, _ => { }, onSourceFlushed: null, shouldAbort);
            run = _runTask;
        }
        finally
        {
            _jobGate.Release();
        }

        try
        {
            await run.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public async Task<JsonElement> DetectLanguageAsync(
        string mediaPath,
        string? asrModel,
        double durationSec,
        double startSec,
        CancellationToken ct,
        double knownMediaDurationSec = 0,
        IReadOnlyDictionary<string, string>? httpHeaders = null,
        string? extractMediaPath = null)
    {
        _ = asrModel;
        // Never overlap another Whisper ProcessAsync on the shared factory (Vulkan).
        await WaitUntilIdleAsync(ct).ConfigureAwait(false);
        await EnsureAsrModelAsync(ct).ConfigureAwait(false);
        var modelPath = AsrModelStore.TurboPath(_modelsRoot);
        var extractPath = string.IsNullOrWhiteSpace(extractMediaPath) ? mediaPath : extractMediaPath;

        var mediaDuration = knownMediaDurationSec > 1 ? knownMediaDurationSec : 0.0;
        if (mediaDuration <= 1)
        {
            try
            {
                var probed = await AsrAudioExtract.ProbeDurationAsync(extractPath, ct, httpHeaders)
                    .ConfigureAwait(false);
                if (!AsrAudioExtract.IsFallbackDuration(probed))
                    mediaDuration = probed;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Multi-window still works with unknown duration (offsets used as-is).
            }
        }

        var windowSec = durationSec > 1 ? durationSec : SourceLanguageSense.DurationSec;
        var starts = SourceLanguageSense.ProbeStartsSec.Length > 0
            ? SourceLanguageSense.ProbeStartsSec
            : new[] { startSec > 0 ? startSec : SourceLanguageSense.StartSec };

        await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureFactory(modelPath);
            // LID uses mel + lang_auto_detect only — no full decode (faster, real probs).
            await using var processor = BuildProcessor("auto");
            var (lang, confidence, detail) = await AsrLanguageDetect.ProbeAsync(
                    processor,
                    extractPath,
                    mediaDuration,
                    starts,
                    windowSec,
                    _log,
                    ct,
                    httpHeaders)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(detail))
                _log("语种探测 · " + detail);

            var payload = new
            {
                ok = !SourceLanguages.IsAuto(lang),
                language = lang,
                confidence = SourceLanguages.IsAuto(lang) ? 0.0 : confidence,
            };
            return JsonSerializer.SerializeToElement(payload);
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    public async Task CancelJobAsync(CancellationToken ct)
    {
        await _jobGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await CancelJobCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _jobGate.Release();
        }
    }

    public Task CancelJobAsync() => CancelJobAsync(CancellationToken.None);

    /// <summary>
    /// After <see cref="CancelJobAsync"/>, wait until native Whisper has fully left the GPU.
    /// Safe to call when already idle. Does not hold the job gate for the whole wait so
    /// concurrent cancel can still run.
    /// </summary>
    public async Task WaitUntilIdleAsync(CancellationToken ct)
    {
        while (true)
        {
            Task? poll;
            await _jobGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                poll = _runTask;
                if (poll is null || poll.IsCompleted)
                {
                    await WaitForRunTaskIdleAsync(ct).ConfigureAwait(false);
                    return;
                }
            }
            finally
            {
                _jobGate.Release();
            }

            try
            {
                await poll.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Still winding down — loop and re-check under the gate.
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Faulted — loop to clear bookkeeping.
            }
        }
    }

    public async Task PrepareShutdownAsync(CancellationToken ct)
    {
        try
        {
            await CancelJobAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Budgeted cancel may time out while the gate is contended — still wait below.
        }

        // Never dispose WhisperFactory while ProcessAsync may still touch it.
        // Honor the same shutdown budget — unbounded None can hang Window_Closing forever.
        try
        {
            await WaitUntilIdleAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            var poll = _runTask;
            if (poll is not null)
            {
                try { await poll.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false); }
                catch { /* best-effort within budget */ }
            }
        }

        try
        {
            await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
            try { ReleaseModel(); }
            finally { _factoryGate.Release(); }
        }
        catch
        {
            // Timed out or cancelled — only release if nothing is still in ProcessAsync.
            if (!IsRunTaskAlive && _factoryGate.Wait(0))
            {
                try { ReleaseModel(); }
                finally { _factoryGate.Release(); }
            }
            else
                _log("ASR shutdown: factory kept (run still active or gate busy)");
        }
    }

    /// <summary>
    /// Drop the Whisper factory only when idle. Prefer <see cref="Dispose"/> for full teardown.
    /// </summary>
    public void Detach()
    {
        if (HasActiveJob || IsRunTaskAlive) return;
        if (!_factoryGate.Wait(0)) return;
        try { ReleaseModel(); }
        finally { _factoryGate.Release(); }
    }

    public void Dispose()
    {
        try { _jobCts?.Cancel(); } catch { /* ignore */ }
        try { _runTask?.Wait(TimeSpan.FromSeconds(8)); } catch { /* ignore */ }
        _jobCts?.Dispose();
        // Never ReleaseModel without the gate — ProcessAsync may still touch WhisperFactory.
        try
        {
            if (_factoryGate.Wait(TimeSpan.FromSeconds(2)))
            {
                try { ReleaseModel(); }
                finally { _factoryGate.Release(); }
            }
            else if (!IsRunTaskAlive && _factoryGate.Wait(0))
            {
                try { ReleaseModel(); }
                finally { _factoryGate.Release(); }
            }
            else
                _log("ASR dispose: factory kept (run still active or gate busy)");
        }
        catch
        {
            if (!IsRunTaskAlive && _factoryGate.Wait(0))
            {
                try { ReleaseModel(); }
                finally { try { _factoryGate.Release(); } catch { /* ignore */ } }
            }
            else
                _log("ASR dispose: factory kept after error");
        }

        try { _jobGate.Dispose(); } catch { /* ignore */ }
        try { _factoryGate.Dispose(); } catch { /* ignore */ }
    }

    private async Task RunJobAsync(
        AsrJobRequest job,
        string jobId,
        CancellationToken ct,
        Func<Task> onDone,
        Action<string> onFinished,
        Func<Task>? onSourceFlushed = null,
        Func<bool>? shouldAbort = null)
    {
        var finished = false;
        void FinishOnce(string status)
        {
            if (finished) return;
            finished = true;
            try { onFinished(status); } catch { /* UI */ }
        }

        var sourceSrt = PreviewPaths.SourceSrt(job.MediaPath);
        Directory.CreateDirectory(job.OutputDir);
        var cues = job.SeedCues?.Select(c => new Cue
        {
            Index = c.Index,
            Start = c.Start,
            End = c.End,
            Text = c.Text,
            Zh = c.Zh,
        }).ToList() ?? [];
        var lastFlush = DateTime.UtcNow;
        var lastIncrementalFlush = DateTime.UtcNow;
        var incrementalSanitizeFrom = 0;
        var cleanFrom = 0;

        async Task FlushSourceAsync(bool incremental)
        {
            if (incremental)
            {
                PreviewTextSanitize.CleanAsrCues(cues, _settings, job.ContentProfile, incrementalSanitizeFrom);
                incrementalSanitizeFrom = cues.Count;
            }
            else
            {
                PreviewTextSanitize.CleanAsrCues(cues, _settings, job.ContentProfile, cleanFrom);
                cleanFrom = cues.Count;
                incrementalSanitizeFrom = cues.Count;
            }

            WriteSourceSrt(sourceSrt, cues);
            if (onSourceFlushed is not null)
            {
                try { await onSourceFlushed().ConfigureAwait(false); }
                catch { /* UI / MT kick */ }
            }
        }

        try
        {
            await EnsureAsrModelAsync(ct).ConfigureAwait(false);
            var modelPath = AsrModelStore.TurboPath(_modelsRoot);
            await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                EnsureFactory(modelPath);
            }
            finally
            {
                _factoryGate.Release();
            }

            // Prefer playing mpv duration — skips a second mpv spawn and avoids the 3600s probe sentinel
            // overrunning short files. Live GetLiveDurationSec can extend if mpv revises length later.
            var duration = await ResolveJobDurationAsync(job, ct).ConfigureAwait(false);
            var whisperLang = WhisperLanguageCodes.MapToWhisper(job.Language);
            // Shared Core planner (AlignRestartStart) — same grid as Engine WhisperAsrRunner.
            var session = new VodAsrSessionCursor(job.StartFromSeconds, duration);
            if (session.Cursor > 0.5)
            {
                _log(Loc.Format("Main.Status.AsrFromPlayhead", MediaTimeFormat.Format(session.Cursor)));
                WriteSourceSrt(sourceSrt, cues);
            }

            var lastExtractRetryStart = double.NaN;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (shouldAbort?.Invoke() == true)
                    throw new OperationCanceledException(ct);

                // mpv often reports a short demux estimate at open, then grows — keep covering the tail.
                TryExtendDuration(job, ref duration);

                if (!session.TryPeek(duration, out var chunk))
                    break;

                var start = chunk.Start;
                var len = chunk.Length;
                var pct = duration > 1
                    ? Math.Clamp((int)Math.Round(100.0 * (start + len) / duration), 1, 99)
                    : 1;
                _status(Loc.Format("Main.Status.AsrProgress", pct, Loc.Get("Main.Status.AsrStageRecognizing")));
                _log(Loc.Format("Main.Status.AsrProgress", pct, $"{start:0}s+{len:0.#}s"));

                string? wav = null;
                cleanFrom = cues.Count;
                incrementalSanitizeFrom = cleanFrom;
                try
                {
                    try
                    {
                        var extractPath = string.IsNullOrWhiteSpace(job.ExtractMediaPath)
                            ? job.MediaPath
                            : job.ExtractMediaPath;
                        wav = await AsrAudioExtract.ExtractWavAsync(
                                extractPath,
                                start,
                                len,
                                ct,
                                job.HttpHeaders)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (!session.IsFirstWindow || cues.Count > 0)
                    {
                        // Overestimated duration / EOF: keep cues already written instead of failing the job.
                        // If the player later reports a longer length, extend once and retry this start.
                        var alreadyRetried = !double.IsNaN(lastExtractRetryStart)
                                             && Math.Abs(lastExtractRetryStart - start) < 0.01;
                        if (!alreadyRetried
                            && TryExtendDuration(job, ref duration)
                            && start + 0.5 < duration)
                        {
                            lastExtractRetryStart = start;
                            _log($"ASR extract miss at {start:0.#}s · retry after duration extend · {ex.Message}");
                            continue;
                        }

                        _log($"ASR extract ended early at {start:0.#}s · {ex.Message}");
                        break;
                    }

                    // TEN VAD: skip Whisper on near-silent windows (live + VOD share this path).
                    if (_settings.TenVadEnabled && ShouldSkipSilentWindow(wav, start, len))
                    {
                        AsrAudioExtract.TryDeleteTemp(wav);
                        wav = null;
                        await FlushSourceAsync(incremental: false).ConfigureAwait(false);
                        if (session.WouldStall(chunk))
                            break;
                        session.Commit(chunk);
                        continue;
                    }

                    await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        await using var stream = File.OpenRead(wav);
                        await using var processor = BuildProcessor(whisperLang);
                        // Later windows re-decode the overlap tail of the previous window — drop those cues.
                        var overlapFloor = chunk.OverlapFloor;
                        await foreach (var seg in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
                        {
                            var text = (seg.Text ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(text)) continue;
                            if (ShouldDropLowConfidenceSegment(seg))
                                continue;
                            if (AsrHallucinationCleanup.IsEndCardHallucination(text))
                                continue;

                            var segStart = seg.Start.TotalSeconds;
                            var segEnd = seg.End.TotalSeconds;
                            List<TransubPlayer.Core.Timing.WordStamp>? words = null;
                            if (TryTokenBounds(seg, start, out var tokStart, out var tokEnd, out words))
                            {
                                // Tighten segment bounds from token stamps (still within the segment).
                                segStart = Math.Clamp(tokStart - start, seg.Start.TotalSeconds, seg.End.TotalSeconds);
                                segEnd = Math.Clamp(tokEnd - start, segStart + 0.05, seg.End.TotalSeconds);
                            }

                            var cueStart = start + segStart;
                            if (cueStart < overlapFloor - 0.05) continue;
                            var cueEnd = start + segEnd;
                            if (cueEnd <= cueStart + 0.04) cueEnd = cueStart + 0.2;
                            cues.Add(new Cue
                            {
                                Index = cues.Count + 1,
                                Start = cueStart,
                                End = cueEnd,
                                Text = text,
                                Words = words,
                            });

                            var now = DateTime.UtcNow;
                            if ((now - lastIncrementalFlush).TotalSeconds >= 4)
                            {
                                lastIncrementalFlush = now;
                                await FlushSourceAsync(incremental: true).ConfigureAwait(false);
                            }
                        }
                    }
                    finally
                    {
                        _factoryGate.Release();
                    }

                    // Cheap PCM timing polish while the extract WAV is still available.
                    CueTimingPolishBridge.TryPolishWindowCues(
                        cues,
                        cleanFrom,
                        wav,
                        start,
                        len,
                        _settings.AsrTimingPolish,
                        job.ContentProfile,
                        _log);
                }
                finally
                {
                    AsrAudioExtract.TryDeleteTemp(wav);
                }

                await FlushSourceAsync(incremental: false).ConfigureAwait(false);

                if (session.WouldStall(chunk))
                    break;
                session.Commit(chunk);

                if ((DateTime.UtcNow - lastFlush).TotalMilliseconds > 800)
                {
                    lastFlush = DateTime.UtcNow;
                    await Task.Delay(1, ct).ConfigureAwait(false);
                }
            }

            PreviewTextSanitize.CleanAsrCues(cues, _settings, job.ContentProfile);
            await FlushSourceAsync(incremental: false).ConfigureAwait(false);

            _log(Loc.Get("Main.Status.AsrJobDone"));
            await onDone().ConfigureAwait(false);
            FinishOnce("done");
        }
        catch (OperationCanceledException)
        {
            FinishOnce("cancelled");
        }
        catch (Exception ex)
        {
            _log(ex.Message);
            _status(Loc.Format("Main.Status.AsrFailed", ex.Message));
            FinishOnce("error");
        }
        finally
        {
            if (string.Equals(_jobId, jobId, StringComparison.Ordinal))
                _jobId = null;
        }
    }

    private async Task<double> ResolveJobDurationAsync(AsrJobRequest job, CancellationToken ct)
    {
        var known = job.KnownDurationSec;
        var live = job.GetLiveDurationSec?.Invoke() ?? 0;
        if (live > known)
            known = live;

        if (known > 1)
        {
            _log($"ASR duration: using player={known:0.#}s");
            return known;
        }

        var probePath = string.IsNullOrWhiteSpace(job.ExtractMediaPath)
            ? job.MediaPath
            : job.ExtractMediaPath;
        var probed = await AsrAudioExtract.ProbeDurationAsync(probePath, ct, job.HttpHeaders)
            .ConfigureAwait(false);
        if (AsrAudioExtract.IsFallbackDuration(probed))
        {
            // Prefetch / no player duration: do not burn ~1h of Whisper on a failed probe.
            throw new InvalidOperationException(
                Loc.Format("Main.Status.AsrFailed", $"duration probe failed (assumed {AsrAudioExtract.FallbackDurationSec:0}s)"));
        }

        _log($"ASR duration: using probe={probed:0.#}s");
        return probed;
    }

    private bool TryExtendDuration(AsrJobRequest job, ref double duration)
    {
        var live = job.GetLiveDurationSec?.Invoke() ?? 0;
        if (live <= duration + 0.5)
            return false;

        _log($"ASR duration: extended player={live:0.#}s (was {duration:0.#}s)");
        duration = live;
        return true;
    }

    private void EnsureFactory(string modelPath)
    {
        AsrRuntime.Apply(_settings);
        var preferGpu = AsrRuntime.PreferGpu(_settings);
        if (_factory is not null
            && string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase)
            && _factoryGpu == preferGpu)
            return;

        if (AsrRuntime.NeedsRestartForGpu(_settings))
        {
            _log(Loc.Get("Main.Status.AsrGpuNeedsRestart"));
            _status(Loc.Get("Main.Status.AsrGpuNeedsRestart"));
        }
        else if (AsrRuntime.NeedsRestartForGpuDevice(_settings))
        {
            _log(Loc.Get("Main.Status.AsrGpuDeviceNeedsRestart"));
            _status(Loc.Get("Main.Status.AsrGpuDeviceNeedsRestart"));
        }

        ReleaseModel();
        // UseGpu must match preference: CPU-only selection keeps weights on host even if a
        // Vulkan-capable DLL was already pinned for this process.
        // Pin one Vulkan device (settings AsrGpuDevice / auto avoids Arc when NVIDIA/AMD exists).
        var gpuDevice = preferGpu
            ? GpuAdapterProbe.PreferredWhisperGpuDevice(_settings.AsrGpuDevice)
            : 0;
        var options = new WhisperFactoryOptions
        {
            UseGpu = preferGpu,
            GpuDevice = gpuDevice,
        };
        _factory = WhisperFactory.FromPath(modelPath, options);
        _loadedModelPath = modelPath;
        _factoryGpu = preferGpu;

        var loaded = AsrRuntime.LoadedLibraryLabel();
        var threads = AsrRuntime.ResolveThreadCount(preferGpu && AsrRuntime.IsGpuLibraryLoaded());
        _log(Loc.Format("Main.Status.AsrRuntimeLoaded", loaded, threads));
        try
        {
            _log(GpuAdapterProbe.DescribeForLog());
            _log(VulkanGpuProbe.DescribeForLog(_settings.AsrGpuDevice));
            var preferName = VulkanGpuProbe.ResolveDevice(_settings.AsrGpuDevice)?.Name
                             ?? GpuAdapterProbe.PreferredDiscrete?.Description
                             ?? "(default)";
            var visible = Environment.GetEnvironmentVariable("GGML_VK_VISIBLE_DEVICES");
            _log($"ASR GPU · adapter={preferName} · GpuDevice={gpuDevice}"
                 + (string.IsNullOrEmpty(visible) ? "" : $" · GGML_VK_VISIBLE_DEVICES={visible}")
                 + $" · lib={loaded}");
            if (preferGpu && VulkanGpuProbe.HasIntelGpu && !VulkanGpuProbe.HasNonIntelGpu)
                _log("ASR GPU · Intel-only Vulkan — avoid concurrent Intel QSV encode (HandBrake)");
            var info = WhisperFactory.GetRuntimeInfo();
            if (!string.IsNullOrWhiteSpace(info))
                _log("whisper runtime: " + info.Trim());
        }
        catch
        {
            // optional diagnostic
        }

        Capabilities = AsrRuntime.EnrichCapabilities(
            EngineCapabilities.ForEmbedded(_modelsRoot), _settings);
    }

    /// <summary>
    /// Build a Whisper processor. <see cref="WhisperProcessorBuilder.WithNoContext"/> turns off
    /// conditioning on previous text (whisper.cpp <c>-mc 0</c>), which otherwise causes
    /// forever-loop hallucinations (same cue every ~2s for minutes).
    /// </summary>
    private WhisperProcessor BuildProcessor(string whisperLang)
    {
        var builder = _factory!.CreateBuilder();
        if (string.Equals(whisperLang, "auto", StringComparison.OrdinalIgnoreCase))
            builder = builder.WithLanguageDetection();
        else
            builder = builder.WithLanguage(whisperLang);

        // Soft / music / silence often triggers stuck phrases; no-context is the standard fix.
        builder = builder.WithNoContext();

        // Probabilities + token stamps: drop soft-silence hallucinations and tighten long sparse cues.
        builder = builder.WithProbabilities();
        builder = builder.WithTokenTimestamps();

        // Cap CPU workers — unset defaults to every logical core and starves the UI/player.
        var useGpu = _factoryGpu && AsrRuntime.IsGpuLibraryLoaded();
        builder = builder.WithThreads(AsrRuntime.ResolveThreadCount(useGpu));
        return builder.Build();
    }

    /// <summary>
    /// Soft / silent windows often emit end-cards and looped moans with high no-speech prob.
    /// </summary>
    private static bool ShouldDropLowConfidenceSegment(SegmentData seg)
    {
        var noSpeech = seg.NoSpeechProbability;
        if (float.IsNaN(noSpeech)) return false;
        if (noSpeech >= 0.85f) return true;
        var p = seg.Probability;
        if (!float.IsNaN(p) && p > 0f && noSpeech >= 0.72f && p < 0.45f)
            return true;
        return false;
    }

    /// <summary>
    /// Map Whisper token centiseconds to media-clock word stamps and a tightened [start,end].
    /// </summary>
    private static bool TryTokenBounds(
        SegmentData seg,
        double windowStartSec,
        out double mediaStartSec,
        out double mediaEndSec,
        out List<TransubPlayer.Core.Timing.WordStamp>? words)
    {
        mediaStartSec = windowStartSec + seg.Start.TotalSeconds;
        mediaEndSec = windowStartSec + seg.End.TotalSeconds;
        words = null;
        var tokens = seg.Tokens;
        if (tokens is null || tokens.Length == 0) return false;

        double? t0 = null;
        double? t1 = null;
        List<TransubPlayer.Core.Timing.WordStamp>? list = null;
        foreach (var tok in tokens)
        {
            var text = tok.Text ?? "";
            if (IsSkippableWhisperToken(text)) continue;
            // whisper.cpp token times are centiseconds (same as segment t0/t1 before TimeSpan).
            var s = tok.Start * 0.01;
            var e = tok.End * 0.01;
            if (!(e > s) || e <= 0) continue;
            // Keep within the segment island.
            var segLo = seg.Start.TotalSeconds;
            var segHi = Math.Max(segLo + 0.05, seg.End.TotalSeconds);
            s = Math.Clamp(s, segLo, segHi);
            e = Math.Clamp(e, s + 0.01, segHi);
            t0 ??= s;
            t1 = e;
            list ??= new List<TransubPlayer.Core.Timing.WordStamp>(Math.Min(tokens.Length, 48));
            if (list.Count < 48)
                list.Add(new TransubPlayer.Core.Timing.WordStamp(windowStartSec + s, windowStartSec + e, text.Trim()));
        }

        if (t0 is null || t1 is null || list is null || list.Count == 0)
            return false;

        var segDur = Math.Max(0.05, seg.End.TotalSeconds - seg.Start.TotalSeconds);
        if (TransubPlayer.Core.Timing.WordStampCollapse.LooksCollapsed(list, segDur, seg.Text))
            return false;

        var tightened = Math.Max(t0.Value + 0.05, t1.Value) - t0.Value;
        // Only accept token bounds when they actually tighten a padded segment.
        if (tightened < 0.18 || tightened > segDur - 0.12)
            return false;

        mediaStartSec = windowStartSec + t0.Value;
        mediaEndSec = windowStartSec + Math.Max(t0.Value + 0.05, t1.Value);
        words = list;
        return mediaEndSec > mediaStartSec;
    }

    private static bool IsSkippableWhisperToken(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return true;
        if (t.StartsWith("<|", StringComparison.Ordinal)) return true;
        if (t.StartsWith("[", StringComparison.Ordinal) && t.EndsWith("]", StringComparison.Ordinal))
            return true;
        // Timestamp-only / special markers.
        if (t is "_" or "▁") return true;
        return false;
    }

    private void ReleaseModel()
    {
        try { _factory?.Dispose(); } catch { /* ignore */ }
        _factory = null;
        _loadedModelPath = null;
        _factoryGpu = false;
    }

    /// <summary>
    /// Request cancel and wait for the run task. Never clears bookkeeping while native
    /// Whisper may still touch the factory — callers that need a free GPU must then
    /// <see cref="WaitForRunTaskIdleAsync"/>.
    /// </summary>
    private async Task CancelJobCoreAsync(CancellationToken ct)
    {
        var jobCts = _jobCts;
        var poll = _runTask;
        try { jobCts?.Cancel(); } catch { /* ignore */ }

        if (poll is not null)
        {
            // Prefer finishing cancel over abandoning: Vulkan whisper.cpp often needs
            // well beyond a few seconds to leave ProcessAsync after Cancel.
            try { await poll.WaitAsync(TimeSpan.FromSeconds(45), ct).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                // Short outer budgets (media switch) may expire first — keep ownership.
            }
            catch
            {
                // Faulted / abandoned wait — still inspect IsCompleted below.
            }
        }

        if (poll is not null && !poll.IsCompleted)
        {
            _log("ASR 取消仍在收尾 · 保持 GPU 占用直至任务结束");
            return;
        }

        if (ReferenceEquals(_runTask, poll))
            _runTask = null;
        if (poll is not null || _jobId is not null)
            _jobId = null;
        if (ReferenceEquals(_jobCts, jobCts))
        {
            _jobCts = null;
            try { jobCts?.Dispose(); } catch { /* ignore */ }
        }
    }

    /// <summary>Block until any prior run task has fully exited (or throw if cancelled).</summary>
    private async Task WaitForRunTaskIdleAsync(CancellationToken ct)
    {
        var poll = _runTask;
        if (poll is null || poll.IsCompleted)
        {
            if (ReferenceEquals(_runTask, poll))
                _runTask = null;
            if (_jobId is not null && (poll is null || poll.IsCompleted))
                _jobId = null;
            return;
        }

        _log("等待上一识别任务释放 GPU…");
        try
        {
            await poll.WaitAsync(TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("上一识别任务超时未释放 GPU，已拒绝启动新任务以免驱动卡死。");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Faulted prior task — GPU should be free.
        }

        if (!poll.IsCompleted)
            throw new InvalidOperationException("上一识别任务仍未结束，已拒绝启动新任务以免驱动卡死。");

        if (ReferenceEquals(_runTask, poll))
            _runTask = null;
        _jobId = null;
        var leftover = _jobCts;
        if (leftover is not null)
        {
            _jobCts = null;
            try { leftover.Dispose(); } catch { /* ignore */ }
        }
    }

    /// <summary>True when TEN VAD reports near-silence (or DLL missing → never skip).</summary>
    private bool ShouldSkipSilentWindow(string? wav, double start, double len)
    {
        if (string.IsNullOrWhiteSpace(wav))
            return false;
        if (!TenVadNative.IsAvailable)
        {
            if (!_tenVadMissingLogged)
            {
                _tenVadMissingLogged = true;
                _log("TEN VAD: " + (TenVadNative.LoadError ?? "unavailable · ASR without silence skip"));
            }

            return false;
        }

        var scan = TenVadScanner.TryScanWav(wav);
        if (scan is null)
            return false;
        if (scan.Value.HasSpeech)
            return false;

        _log($"TEN VAD: skip silent {start:0.#}s+{len:0.#}s · speech={scan.Value.SpeechRatio:P1} ({scan.Value.SpeechSeconds:0.##}s)");
        return true;
    }

    /// <summary>ASR source flush via Core <see cref="SrtWriter"/> (atomic) — shared with Engine.</summary>
    private static void WriteSourceSrt(string path, List<Cue> cues)
    {
        var core = new List<SubtitleCue>(cues.Count);
        foreach (var c in cues)
        {
            core.Add(new SubtitleCue
            {
                Index = c.Index,
                Start = c.Start,
                End = c.End,
                Text = c.Text ?? "",
                Zh = c.Zh ?? "",
            });
        }
        SrtWriter.WriteSource(path, core, atomicReplace: true);
    }
}
