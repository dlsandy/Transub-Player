namespace TransubPlayer.Services;

/// <summary>Resolved remote stream ready for mpv (generic; site-specific resolvers live in release-only).</summary>
internal sealed record ResolvedNetworkStream(
    string StreamUrl,
    string PageUrl,
    string DisplayName,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyList<StreamQualityOption> Qualities,
    string SelectedQualityId,
    string? MasterPlaylistUrl = null);

internal sealed record StreamQualityOption(
    string Id,
    string Label,
    string Url,
    string Kind,
    int Rank);

internal enum StreamResolveKind
{
    Generic,
    Offline,
    Private,
    Restricted,
    NotFound,
}

internal sealed class StreamResolveException : Exception
{
    public StreamResolveKind Kind { get; }

    public StreamResolveException(string message, StreamResolveKind kind = StreamResolveKind.Generic)
        : base(message)
    {
        Kind = kind;
    }
}
