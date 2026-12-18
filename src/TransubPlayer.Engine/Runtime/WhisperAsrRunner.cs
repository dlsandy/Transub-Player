using TransubPlayer.Core;
using TransubPlayer.Core.Asr;
using TransubPlayer.Core.Mt;
using TransubPlayer.Core.Preview;
using TransubPlayer.Core.Subtitles;
using TransubPlayer.Core.Timing;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace TransubPlayer.Engine.Runtime;

internal sealed class WhisperAsrRunner : IAsyncDisposable
{
    private readonly string _dataRoot;
    private readonly Action<EngineMessage> _emit;
    private WhisperFactory? _factory;
    private readonly SemaphoreSlim _factoryGate = new(1, 1);
    private bool _disposed;
    /// <summary>True when the active managed GGUF is Murasaki (JA→ZH ACGN prompt).</summary>
    private bool _mtMurasaki;

    public WhisperAsrRunner(string dataRoot, Action<EngineMessage> emit)
    {
        _dataRoot = dataRoot;
        _emit = emit;
    }

    public async Task RunVodAsync(
        string mediaPath,
        string language,
        bool translate,
        string? translateTarget,
        string? llmBaseUrl,
        double startFrom,
        double? knownDuration,
        CancellationToken ct,
        string? translateModelId = null)
    {
        var tgt = TranslateTargetCodes.Normalize(translateTarget);
        Directory.CreateDirectory(PreviewLayout.OutDir(_dataRoot, mediaPath));
        var sourceSrt = PreviewLayout.SourceSrt(_dataRoot, mediaPath);
        var zhSrt = PreviewLayout.TranslatedPreviewSrt(_dataRoot, mediaPath, tgt);

        // Win LoadCachedPreview: asr.done + source SRT → emit frontiers, skip Whisper.
        if (startFrom <= 0.5 && PreviewLayout.HasReadyAsr(_dataRoot, mediaPath))
        {
            await EmitCachedPreviewAsync(mediaPath, sourceSrt, zhSrt, translate, llmBaseUrl, translateModelId, ct)
                .ConfigureAwait(false);
            return;
        }

        if (!AsrModelDownloader.IsTurboInstalled(_dataRoot))
        {
            _emit(new EngineMessage { Op = "need_model", Kind = "asr", Id = "ggml-large-v3-turbo" });
            return;
        }

        var modelPath = EnginePaths.TurboModelPath(_dataRoot);
        await EnsureFactoryAsync(modelPath, ct).ConfigureAwait(false);

        // Seed cues before playhead so restart/open with start_from does not wipe earlier subs.
        var cues = LoadSeedCuesBefore(sourceSrt, startFrom);
        var duration = knownDuration is > 1
            ? knownDuration.Value
            : await EngineMpv.ProbeDurationAsync(mediaPath, ct).ConfigureAwait(false);

        _mtMurasaki = ManagedLlmCatalog.IsMurasaki(translateModelId);
        OpenAiNumberedMtClient? mt = translate ? new OpenAiNumberedMtClient(llmBaseUrl) : null;
        var mtReady = false;
        if (mt is not null)
        {
            mtReady = await mt.IsReadyAsync(ct).ConfigureAwait(false);
            if (mtReady)
            {
                var model = await mt.ResolveModelAsync(ct).ConfigureAwait(false);
                _emit(new EngineMessage
                {
                    Op = "status",
                    Text = "mt_ready:" + (model ?? mt.ModelId),
                    Media = mediaPath,
                    Path = mt.BaseUrl,
                });
            }
            else
            {
                _emit(new EngineMessage { Op = "degraded", Reason = "mt_unavailable", Media = mediaPath, Path = mt.BaseUrl });
            }
        }

        var whisperLang = WhisperLanguageCodes.MapToWhisper(language);
        var session = new VodAsrSessionCursor(startFrom, duration);
        var completed = false;
        var aborted = false;

        try
        {
            while (!ct.IsCancellationRequested && session.TryPeek(duration, out var chunk))
            {
                // Skip a pure-overlap stall window except when it is the only window (short media).
                if (session.WouldStall(chunk) && session.WindowIndex > 0)
                {
                    completed = true;
                    break;
                }

                var start = chunk.Start;
                var len = chunk.Length;
                _emit(new EngineMessage
                {
                    Op = "status",
                    Text = $"asr:{start:0}s+{len:0.#}s",
                    Media = mediaPath,
                    Seconds = start,
                });

                string? wav = null;
                var cueFrom = cues.Count;
                try
                {
                    wav = await EngineMpv.ExtractWavAsync(mediaPath, start, len, ct).ConfigureAwait(false);
                    await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        await using var stream = File.OpenRead(wav);
                        await using var processor = BuildProcessor(whisperLang);
                        // When restarting with seeds, drop re-decoded cues already covered by seed frontier.
                        var seedFloor = cues.Count > 0 ? cues.Max(c => c.End) : double.NegativeInfinity;
                        var overlapFloor = Math.Max(chunk.OverlapFloor, seedFloor);
                        await foreach (var seg in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
                        {
                            var text = (seg.Text ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(text)) continue;
                            var cueStart = start + seg.Start.TotalSeconds;
                            if (cueStart < overlapFloor - 0.05) continue;
                            var cueEnd = start + seg.End.TotalSeconds;
                            if (cueEnd <= cueStart + 0.04) cueEnd = cueStart + 0.2;
                            cues.Add(new SubtitleCue
                            {
                                Index = cues.Count + 1,
                                Start = cueStart,
                                End = cueEnd,
                                Text = text,
                            });
                        }
                    }
                    finally
                    {
                        _factoryGate.Release();
                    }

                    WavWindowTimingPolish.TryPolishSubtitleCues(
                        cues,
                        cueFrom,
                        wav,
                        start,
                        len,
                        mode: "auto",
                        contentProfile: null,
                        log: s => _emit(new EngineMessage { Op = "status", Text = s, Media = mediaPath }));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    aborted = true;
                    _emit(new EngineMessage { Op = "error", Message = "asr_window:" + ex.Message, Media = mediaPath });
                    break;
                }
                finally
                {
                    EngineMpv.TryDelete(wav);
                }

                // Re-probe each window so starting llama-server mid-job can recover without reopen.
                if (translate && mt is not null && !mtReady)
                {
                    mtReady = await mt.IsReadyAsync(ct).ConfigureAwait(false);
                    if (mtReady)
                    {
                        var model = await mt.ResolveModelAsync(ct).ConfigureAwait(false);
                        _emit(new EngineMessage
                        {
                            Op = "status",
                            Text = "mt_ready:" + (model ?? mt.ModelId),
                            Media = mediaPath,
                            Path = mt.BaseUrl,
                        });
                    }
                }

                if (mtReady && mt is not null)
                {
                    try
                    {
                        // Drain oldest-first until backlog is empty or a soft time budget.
                        var drainDeadline = DateTime.UtcNow.AddSeconds(45);
                        while (DateTime.UtcNow < drainDeadline)
                        {
                            var batch = MtPendingBatch.TakeUntranslated(cues, 16);
                            if (batch.Count == 0) break;
                            var lines = batch.Select(c => c.Text).ToList();
                            var prompt = NumberedMtSystemPrompt.ForRoute(whisperLang, tgt, murasaki: _mtMurasaki);
                            var zh = await mt.TranslateLinesAsync(lines, whisperLang, tgt, ct, systemPrompt: prompt)
                                .ConfigureAwait(false);
                            for (var i = 0; i < batch.Count && i < zh.Count; i++)
                                batch[i].Zh = zh[i];
                            // Empty batch response: keep trying later windows, don't permanently kill MT.
                            if (zh.All(string.IsNullOrWhiteSpace))
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        mtReady = false;
                        _emit(new EngineMessage
                        {
                            Op = "degraded",
                            Reason = "mt_failed",
                            Media = mediaPath,
                            Message = ex.Message,
                            Path = mt.BaseUrl,
                        });
                    }
                }

                PreviewArtifactFlusher.FlushAll(_dataRoot, mediaPath, tgt, cues, atomicReplace: true);

                var covered = SubtitleFrontier.SourceCoveredThrough(cues, start + len);
                _emit(new EngineMessage { Op = "src_frontier", Seconds = covered, Media = mediaPath, Path = sourceSrt });
                if (SubtitleFrontier.TranslatedCoveredThrough(cues) is { } zhCovered)
                {
                    _emit(new EngineMessage { Op = "zh_frontier", Seconds = zhCovered, Media = mediaPath, Path = zhSrt });
                }

                if (session.WouldStall(chunk))
                {
                    completed = !aborted;
                    break;
                }
                session.Commit(chunk);
            }

            if (!aborted && !ct.IsCancellationRequested && !session.TryPeek(duration, out _))
                completed = true;
        }
        finally
        {
            if (mt is not null)
                await mt.DisposeAsync().ConfigureAwait(false);
        }

        if (completed)
        {
            PreviewLayout.MarkAsrDone(_dataRoot, mediaPath);
            _emit(new EngineMessage { Op = "done", Media = mediaPath, Path = sourceSrt });
        }
        else if (!ct.IsCancellationRequested && aborted)
        {
            _emit(new EngineMessage { Op = "status", Text = "asr_incomplete", Media = mediaPath, Path = sourceSrt });
        }
    }

    /// <summary>Reuse finished preview artifacts (Win HasReadyAsr / LoadCachedPreview parity).</summary>
    private async Task EmitCachedPreviewAsync(
        string mediaPath,
        string sourceSrt,
        string zhSrt,
        bool translate,
        string? llmBaseUrl,
        string? translateModelId,
        CancellationToken ct)
    {
        _emit(new EngineMessage { Op = "status", Text = "loading_cache", Media = mediaPath, Path = sourceSrt });

        OpenAiNumberedMtClient? mt = null;
        try
        {
            if (translate)
            {
                mt = new OpenAiNumberedMtClient(llmBaseUrl);
                _mtMurasaki = ManagedLlmCatalog.IsMurasaki(translateModelId);
                if (await mt.IsReadyAsync(ct).ConfigureAwait(false))
                {
                    var model = await mt.ResolveModelAsync(ct).ConfigureAwait(false);
                    _emit(new EngineMessage
                    {
                        Op = "status",
                        Text = "mt_ready:" + (model ?? mt.ModelId),
                        Media = mediaPath,
                        Path = mt.BaseUrl,
                        Id = "job_bind",
                    });
                }
                else
                {
                    _emit(new EngineMessage
                    {
                        Op = "degraded",
                        Reason = "mt_unavailable",
                        Media = mediaPath,
                        Path = mt.BaseUrl,
                    });
                }
            }

            var cues = ParseSimpleSrt(sourceSrt);
            for (var i = 0; i < cues.Count; i++)
                cues[i].Index = i + 1;

            // Attach Zh from translated preview when present so frontiers/UI stay consistent.
            if (File.Exists(zhSrt))
            {
                var zhCues = ParseSimpleSrt(zhSrt);
                var byStart = zhCues
                    .GroupBy(c => Math.Round(c.Start, 2))
                    .ToDictionary(g => g.Key, g => g.First().Text);
                foreach (var c in cues)
                {
                    if (byStart.TryGetValue(Math.Round(c.Start, 2), out var zh) && !string.IsNullOrWhiteSpace(zh))
                        c.Zh = zh;
                }
            }

            var covered = SubtitleFrontier.SourceCoveredThrough(cues, 0);
            _emit(new EngineMessage { Op = "src_frontier", Seconds = covered, Media = mediaPath, Path = sourceSrt });
            if (SubtitleFrontier.TranslatedCoveredThrough(cues) is { } zhCovered)
            {
                _emit(new EngineMessage { Op = "zh_frontier", Seconds = zhCovered, Media = mediaPath, Path = zhSrt });
            }
            else if (File.Exists(zhSrt))
            {
                var zhOnly = ParseSimpleSrt(zhSrt);
                if (zhOnly.Count > 0)
                {
                    var zhEnd = zhOnly.Max(c => c.End);
                    _emit(new EngineMessage { Op = "zh_frontier", Seconds = zhEnd, Media = mediaPath, Path = zhSrt });
                }
            }

            var dual = PreviewLayout.DualSrt(_dataRoot, mediaPath);
            if (File.Exists(dual))
                _emit(new EngineMessage { Op = "path", Kind = "dual", Media = mediaPath, Path = dual });

            _emit(new EngineMessage { Op = "done", Media = mediaPath, Path = sourceSrt });
        }
        finally
        {
            if (mt is not null)
                await mt.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static List<SubtitleCue> LoadSeedCuesBefore(string sourceSrt, double startFrom)
    {
        var list = new List<SubtitleCue>();
        if (startFrom <= 0.5 || !File.Exists(sourceSrt))
            return list;
        try
        {
            var cut = AdaptiveChunkPolicy.AlignRestartStart(startFrom);
            foreach (var c in ParseSimpleSrt(sourceSrt))
            {
                if (c.End <= cut + 0.05)
                    list.Add(c);
            }
            for (var i = 0; i < list.Count; i++)
                list[i].Index = i + 1;
        }
        catch
        {
            list.Clear();
        }
        return list;
    }

    private static List<SubtitleCue> ParseSimpleSrt(string path)
    {
        var text = File.ReadAllText(path);
        var cues = new List<SubtitleCue>();
        var blocks = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length < 3) continue;
            var arrow = lines[1].IndexOf("-->", StringComparison.Ordinal);
            if (arrow < 0) continue;
            if (!TryParseTs(lines[1][..arrow].Trim(), out var start)) continue;
            if (!TryParseTs(lines[1][(arrow + 3)..].Trim(), out var end)) continue;
            var body = string.Join("\n", lines.Skip(2));
            if (string.IsNullOrWhiteSpace(body)) continue;
            cues.Add(new SubtitleCue { Start = start, End = end, Text = body });
        }
        return cues;
    }

    private static bool TryParseTs(string raw, out double seconds)
    {
        seconds = 0;
        raw = raw.Replace(',', '.');
        if (!TimeSpan.TryParseExact(raw, @"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture, out var ts))
            return false;
        seconds = ts.TotalSeconds;
        return true;
    }

    private async Task EnsureFactoryAsync(string modelPath, CancellationToken ct)
    {
        await _factoryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_factory is not null) return;
            if (OperatingSystem.IsMacOS())
            {
                RuntimeOptions.RuntimeLibraryOrder =
                [
                    RuntimeLibrary.CoreML,
                    RuntimeLibrary.Cpu,
                ];
            }
            else
            {
                RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
            }

            _factory = WhisperFactory.FromPath(modelPath);
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    private WhisperProcessor BuildProcessor(string whisperLang)
    {
        var builder = _factory!.CreateBuilder();
        builder = string.Equals(whisperLang, "auto", StringComparison.OrdinalIgnoreCase)
            ? builder.WithLanguageDetection()
            : builder.WithLanguage(whisperLang);
        builder = builder.WithNoContext();
        return builder.Build();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            // Timed wait — never block shutdown forever if a ProcessAsync holds the gate.
            var entered = await _factoryGate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            try
            {
                if (entered)
                {
                    _factory?.Dispose();
                    _factory = null;
                }
            }
            finally
            {
                if (entered)
                    _factoryGate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }
        finally
        {
            try { _factoryGate.Dispose(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }
}
