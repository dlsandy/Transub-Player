namespace TransubPlayer.Core.Engines;

/// <summary>Pluggable MT backend (llama-server HTTP, URL override, etc.).</summary>
public interface ITranslateEngine : IAsyncDisposable
{
    string EngineLabel { get; }
    bool IsReady { get; }

    Task EnsureReadyAsync(bool preferCpu, CancellationToken ct);
    Task ReleaseGpuAsync(CancellationToken ct);

    /// <summary>Translate numbered source lines; empty list on soft failure (caller degrades).</summary>
    Task<IReadOnlyList<string>> TranslateLinesAsync(
        IReadOnlyList<string> lines,
        string sourceLang,
        string targetLang,
        string? contentProfile,
        CancellationToken ct);
}
