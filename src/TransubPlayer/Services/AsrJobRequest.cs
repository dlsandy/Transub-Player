namespace TransubPlayer.Services;

/// <summary>Parameters for one preview / prefetch ASR run.</summary>
internal sealed record AsrJobRequest(
    string MediaPath,
    string OutputDir,
    string Language,
    string AsrModel,
    string ContentProfile,
    double StartFromSeconds = 0,
    /// <summary>Optional duration from the playing mpv instance; used if CLI probe fails.</summary>
    double KnownDurationSec = 0,
    IReadOnlyList<Cue>? SeedCues = null,
    /// <summary>
    /// Live player duration while the job runs. mpv often revises length after open;
    /// ASR extends the chunk plan when this reports a longer value.
    /// </summary>
    Func<double>? GetLiveDurationSec = null,
    /// <summary>Resolved play URL when <see cref="MediaPath"/> is a page / handle; defaults to MediaPath.</summary>
    string? ExtractMediaPath = null,
    /// <summary>HTTP headers for headless mpv extract (Referer / UA / Cookie).</summary>
    IReadOnlyDictionary<string, string>? HttpHeaders = null,
    /// <summary>VOD restarts step back one overlap. Live slices already pass the exact window start.</summary>
    bool AlignRestart = true,
    /// <summary>Playing clock. Null keeps the batch schedule (short first window, then steady).</summary>
    Func<double>? GetPlayheadSec = null,
    /// <summary>
    /// Called with true before warmup / Whisper inference so the host can move MT off the GPU.
    /// Not called on the way back down — MT stays on CPU until the job ends, to avoid restarting llama every window.
    /// </summary>
    Func<bool, CancellationToken, Task>? OnWhisperGpuHold = null);
