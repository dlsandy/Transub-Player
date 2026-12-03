using TransubPlayer.Core.Engines;

namespace TransubPlayer.Services;

/// <summary>
/// Adapter surface for <see cref="ITranslateEngine"/>. Full line MT remains in PreviewSubtitleSync / TranslateClient;
/// this type documents the 2.0 port and centralizes Ensure/Release for GPU arbitration.
/// </summary>
internal sealed class LlamaTranslateEngine : ITranslateEngine
{
    private readonly Func<bool, CancellationToken, Task<bool>> _ensure;
    private readonly Func<CancellationToken, Task> _releaseGpu;
    private readonly Func<IReadOnlyList<string>, string, string, string?, CancellationToken, Task<IReadOnlyList<string>>> _translate;

    public LlamaTranslateEngine(
        Func<bool, CancellationToken, Task<bool>> ensure,
        Func<CancellationToken, Task> releaseGpu,
        Func<IReadOnlyList<string>, string, string, string?, CancellationToken, Task<IReadOnlyList<string>>> translate)
    {
        _ensure = ensure;
        _releaseGpu = releaseGpu;
        _translate = translate;
    }

    public string EngineLabel => "llama-server";
    public bool IsReady { get; private set; }

    public async Task EnsureReadyAsync(bool preferCpu, CancellationToken ct)
    {
        IsReady = await _ensure(preferCpu, ct).ConfigureAwait(false);
    }

    public Task ReleaseGpuAsync(CancellationToken ct) => _releaseGpu(ct);

    public Task<IReadOnlyList<string>> TranslateLinesAsync(
        IReadOnlyList<string> lines,
        string sourceLang,
        string targetLang,
        string? contentProfile,
        CancellationToken ct)
        => _translate(lines, sourceLang, targetLang, contentProfile, ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
