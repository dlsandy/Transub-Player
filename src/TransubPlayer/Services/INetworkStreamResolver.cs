namespace TransubPlayer.Services;

/// <summary>Optional page→HLS resolve (release-only live-cam). OSS: direct URLs only.</summary>
internal interface INetworkStreamResolver
{
    bool MayNeedResolve(string? url);
    bool IsLivePage(string? url);
    bool TryNormalizeBareHandle(string input, out string pageUrl);
    bool TryParseLiveUsername(string url, out string username);
    Task<ResolvedNetworkStream> ResolveAsync(string input, CancellationToken ct);
}

internal sealed class NoopNetworkStreamResolver : INetworkStreamResolver
{
    public static NoopNetworkStreamResolver Instance { get; } = new();

    public bool MayNeedResolve(string? url) => false;

    public bool IsLivePage(string? url) => false;

    public bool TryNormalizeBareHandle(string input, out string pageUrl)
    {
        pageUrl = "";
        return false;
    }

    public bool TryParseLiveUsername(string url, out string username)
    {
        username = "";
        return false;
    }

    public Task<ResolvedNetworkStream> ResolveAsync(string input, CancellationToken ct)
        => throw new StreamResolveException("Stream resolve is not available in this build.");
}
