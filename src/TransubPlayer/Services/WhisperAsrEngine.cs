using TransubPlayer.Core.Engines;

namespace TransubPlayer.Services;

/// <summary>Windows default <see cref="IAsrEngine"/> — in-process Whisper.net via <see cref="AsrPipeline"/>.</summary>
internal sealed class WhisperAsrEngine : IAsrEngine
{
    private readonly AsrPipeline _pipeline;

    public WhisperAsrEngine(AsrPipeline pipeline) => _pipeline = pipeline;

    public string EngineLabel => _pipeline.EngineLabel;
    public bool HasActiveJob => _pipeline.HasActiveJob;

    public Task EnsureReadyAsync(CancellationToken ct) => _pipeline.EnsureReadyAsync(ct);
    public Task ReleaseGpuAsync(CancellationToken ct) => _pipeline.ReleaseGpuAsync(ct);
    public Task PrepareShutdownAsync(CancellationToken ct) => _pipeline.PrepareShutdownAsync(ct);
    public Task CancelJobAsync(CancellationToken ct) => _pipeline.CancelJobAsync(ct);

    public ValueTask DisposeAsync()
    {
        _pipeline.Dispose();
        return ValueTask.CompletedTask;
    }
}
