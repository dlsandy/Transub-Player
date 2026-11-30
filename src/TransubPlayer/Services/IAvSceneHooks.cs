namespace TransubPlayer.Services;

/// <summary>Filename → av_soft scene matching (release-only keys).</summary>
internal interface IAvSceneHooks
{
    SceneProfile? TryMatch(string haystack);
}

internal sealed class NoopAvSceneHooks : IAvSceneHooks
{
    public static NoopAvSceneHooks Instance { get; } = new();

    public SceneProfile? TryMatch(string haystack) => null;
}
