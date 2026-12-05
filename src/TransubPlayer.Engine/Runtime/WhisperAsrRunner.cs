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
        CancellationToken ct)
    {
        if (!AsrModelDownloader.IsTurboInstalled(_dataRoot))
        {
            _emit(new EngineMessage { Op = "need_model", Kind = "asr", Id = "ggml-large-v3-turbo" });
            return;
        }

        var modelPath = EnginePaths.TurboModelPath(_dataRoot);
        await EnsureFactoryAsync(modelPath, ct).ConfigureAwait(false);

        var tgt = TranslateTargetCodes.Normalize(translateTarget);
        Directory.CreateDirectory(PreviewLayout.OutDir(_dataRoot, mediaPath));
        var sourceSrt = PreviewLayout.SourceSrt(_dataRoot, mediaPath);
        var zhSrt = PreviewLayout.TranslatedPreviewSrt(_dataRoot, mediaPath, tgt);

        var cues = new List<SubtitleCue>();
        var duration = knownDuration is > 1
            ? knownDuration.Value
            : await EngineMpv.ProbeDurationAsync(mediaPath, ct).ConfigureAwait(false);

        OpenAiNumberedMtClient? mt = translate ? new OpenAiNumberedMtClient(llmBaseUrl) : null;
        var mtReady = mt is not null && await mt.IsReadyAsync(ct).ConfigureAwait(false);
        if (translate && !mtReady)
            _emit(new EngineMessage { Op = "degraded", Reason = "mt_unavailable", Media = mediaPath });

        var whisperLang = WhisperLanguageCodes.MapToWhisper(language);
        var session = new VodAsrSessionCursor(startFrom, duration);

        try
        {
            while (!ct.IsCancellationRequested && session.TryPeek(duration, out var chunk))
            {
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
                        await foreach (var seg in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
                        {
                            var text = (seg.Text ?? "").Trim();
                            if (string.IsNullOrWhiteSpace(text)) continue;
                            var cueStart = start + seg.Start.TotalSeconds;
                            if (cueStart < chunk.OverlapFloor - 0.05) continue;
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

                    // Same Core polish path as Windows CueTimingPolishBridge (auto mode).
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
                    _emit(new EngineMessage { Op = "error", Message = "asr_window:" + ex.Message, Media = mediaPath });
                    break;
                }
                finally
                {
                    EngineMpv.TryDelete(wav);
                }

                if (mtReady && mt is not null)
                {
                    try
                    {
                        var batch = MtPendingBatch.TakeUntranslated(cues, 24);
                        if (batch.Count > 0)
                        {
                            var lines = batch.Select(c => c.Text).ToList();
                            var zh = await mt.TranslateLinesAsync(lines, whisperLang, tgt, ct).ConfigureAwait(false);
                            for (var i = 0; i < batch.Count && i < zh.Count; i++)
                                batch[i].Zh = zh[i];
                        }
                    }
                    catch
                    {
                        mtReady = false;
                        _emit(new EngineMessage { Op = "degraded", Reason = "mt_failed", Media = mediaPath });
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
                    break;
                session.Commit(chunk);
            }
        }
        finally
        {
            if (mt is not null)
                await mt.DisposeAsync().ConfigureAwait(false);
        }

        PreviewLayout.MarkAsrDone(_dataRoot, mediaPath);
        _emit(new EngineMessage { Op = "done", Media = mediaPath, Path = sourceSrt });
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
        try
        {
            await _factoryGate.WaitAsync().ConfigureAwait(false);
            try
            {
                _factory?.Dispose();
                _factory = null;
            }
            finally
            {
                _factoryGate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Already disposed (double-shutdown from host).
        }
        finally
        {
            try { _factoryGate.Dispose(); } catch (ObjectDisposedException) { /* ignore */ }
        }
    }
}
