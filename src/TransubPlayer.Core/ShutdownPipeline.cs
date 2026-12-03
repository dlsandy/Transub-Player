namespace TransubPlayer.Core;

/// <summary>
/// Ordered teardown: stop playback host → cancel jobs → ReleaseGpu → kill tracked children.
/// Shells await this before closing the window.
/// </summary>
public sealed class ShutdownPipeline
{
    private readonly Func<CancellationToken, Task>? _stopPlayback;
    private readonly Func<CancellationToken, Task>? _cancelJobs;
    private readonly Func<CancellationToken, Task>? _releaseGpu;
    private readonly Func<CancellationToken, Task>? _killChildren;

    public ShutdownPipeline(
        Func<CancellationToken, Task>? stopPlayback = null,
        Func<CancellationToken, Task>? cancelJobs = null,
        Func<CancellationToken, Task>? releaseGpu = null,
        Func<CancellationToken, Task>? killChildren = null)
    {
        _stopPlayback = stopPlayback;
        _cancelJobs = cancelJobs;
        _releaseGpu = releaseGpu;
        _killChildren = killChildren;
    }

    public async Task RunAsync(CancellationToken ct, TimeSpan? budget = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (budget is { } b)
            linked.CancelAfter(b);

        var token = linked.Token;
        if (_stopPlayback is not null)
            await Safe(_stopPlayback, token).ConfigureAwait(false);
        if (_cancelJobs is not null)
            await Safe(_cancelJobs, token).ConfigureAwait(false);
        if (_releaseGpu is not null)
            await Safe(_releaseGpu, token).ConfigureAwait(false);
        if (_killChildren is not null)
            await Safe(_killChildren, token).ConfigureAwait(false);
    }

    private static async Task Safe(Func<CancellationToken, Task> step, CancellationToken ct)
    {
        try
        {
            await step(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Best-effort teardown; later steps still run.
        }
    }
}
