namespace TransubPlayer.Services;

/// <summary>Optional AV-tone MT prompt suffix (release-only).</summary>
internal interface IAvTranslatePrompt
{
    string SoftSuffix(string? contentProfile, bool murasaki);
}

internal sealed class NoopAvTranslatePrompt : IAvTranslatePrompt
{
    public static NoopAvTranslatePrompt Instance { get; } = new();

    public string SoftSuffix(string? contentProfile, bool murasaki) => "";
}
