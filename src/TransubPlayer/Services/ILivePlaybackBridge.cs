namespace TransubPlayer.Services;

/// <summary>CDN rewrite, HLS proxy, and live HTTP headers (release-only).</summary>
internal interface ILivePlaybackBridge
{
    bool NeedsLiveLightIpc(string? mediaPath);
    string PreferPlayableCdn(string url);
    bool IsSecondaryEdgeUrl(string? url);
    Task<string?> ResolveSecondaryEdgeForMpvAsync(string url, CancellationToken ct);
    Task<string> EnsureProxiedPlayUrlAsync(string url, string referer, CancellationToken ct, string? masterUrl = null);
    string DefaultCdnReferer { get; }
    void ApplyStreamHeaders(IDictionary<string, string> headers, string playUrl);
    void StopProxy();
}

internal sealed class NoopLivePlaybackBridge : ILivePlaybackBridge
{
    public static NoopLivePlaybackBridge Instance { get; } = new();

    public bool NeedsLiveLightIpc(string? mediaPath)
        => !string.IsNullOrWhiteSpace(mediaPath)
           && mediaPath.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

    public string PreferPlayableCdn(string url) => url;

    public bool IsSecondaryEdgeUrl(string? url) => false;

    public Task<string?> ResolveSecondaryEdgeForMpvAsync(string url, CancellationToken ct)
        => Task.FromResult<string?>(url);

    public Task<string> EnsureProxiedPlayUrlAsync(string url, string referer, CancellationToken ct, string? masterUrl = null)
        => Task.FromResult(url);

    public string DefaultCdnReferer => "";

    public void ApplyStreamHeaders(IDictionary<string, string> headers, string playUrl)
    {
        // Keep baseline Referer/Origin from resolve when present; no CDN-specific rewrite.
    }

    public void StopProxy()
    {
    }
}
