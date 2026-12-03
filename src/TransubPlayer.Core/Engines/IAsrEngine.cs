namespace TransubPlayer.Core.Engines;

/// <summary>Pluggable speech recognition backend (Whisper in-proc, future HTTP, etc.).</summary>
public interface IAsrEngine : IAsyncDisposable
{
    string EngineLabel { get; }
    bool HasActiveJob { get; }

    Task EnsureReadyAsync(CancellationToken ct);
    Task ReleaseGpuAsync(CancellationToken ct);
    Task PrepareShutdownAsync(CancellationToken ct);

    /// <summary>Cancel the active recognition job if any.</summary>
    Task CancelJobAsync(CancellationToken ct);
}

/// <summary>VOD / file chunked recognition request (host maps to concrete job types).</summary>
public sealed record AsrEngineJob(
    string MediaPath,
    string OutputDirectory,
    string Language,
    double StartFromSeconds = 0,
    bool LiveRolling = false,
    IReadOnlyDictionary<string, string>? HttpHeaders = null);
