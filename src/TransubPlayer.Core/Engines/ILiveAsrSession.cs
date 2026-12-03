namespace TransubPlayer.Core.Engines;

/// <summary>True-live rolling ASR session (no fixed media duration).</summary>
public interface ILiveAsrSession : IAsyncDisposable
{
    bool IsRunning { get; }
    double TipSeconds { get; }

    Task StartAsync(LiveAsrStartRequest request, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
}

public sealed record LiveAsrStartRequest(
    string MediaPath,
    string OutputDirectory,
    string Language,
    string? ExtractMediaPath = null,
    IReadOnlyDictionary<string, string>? HttpHeaders = null,
    LiveAsrOptions? Options = null);
