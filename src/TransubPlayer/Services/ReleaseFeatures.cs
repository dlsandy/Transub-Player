namespace TransubPlayer.Services;

/// <summary>
/// Optional release-only capabilities (live-cam resolve, AV lexicons).
/// OSS defaults are no-ops; <c>release-only/</c> registers real implementations at startup.
/// </summary>
internal static class ReleaseFeatures
{
    public static INetworkStreamResolver Streams { get; set; } = NoopNetworkStreamResolver.Instance;
    public static ILivePlaybackBridge LivePlayback { get; set; } = NoopLivePlaybackBridge.Instance;
    public static IAvLexiconHooks Lexicon { get; set; } = OssAvLexiconHooks.Instance;
    public static IAvSceneHooks Scene { get; set; } = NoopAvSceneHooks.Instance;
    public static IAvTranslatePrompt TranslatePrompt { get; set; } = NoopAvTranslatePrompt.Instance;
    public static ISanitizeNameTable NameTable { get; set; } = NoopSanitizeNameTable.Instance;

    public static bool IsReleaseBuild
#if TRANSUB_RELEASE
        => true;
#else
        => false;
#endif
}
