namespace TransubPlayer.Services;

/// <summary>JA / AV domain lexicons. OSS applies public general JA ASR only.</summary>
internal interface IAvLexiconHooks
{
    void Invalidate();
    string ApplyJaAsr(string text);
    string ApplyAvGlossary(string text, string? contentProfile);
    string ApplyMtRemap(string zh, string source, string? contentProfile);
    int JaAsrPairCount { get; }
    int MtRemapRuleCount { get; }
    int AvGlossaryPairCount { get; }
    string? JaAsrLoadedFromPath { get; }
}

/// <summary>OSS default: public general JA ASR + name ZH fixes; no AV glossary.</summary>
internal sealed class OssAvLexiconHooks : IAvLexiconHooks
{
    public static OssAvLexiconHooks Instance { get; } = new();

    public void Invalidate()
    {
        JaAsrGeneralLexicon.Invalidate();
        JaNameZhLexicon.Invalidate();
    }

    public string ApplyJaAsr(string text) => JaAsrGeneralLexicon.Apply(text);
    public string ApplyAvGlossary(string text, string? contentProfile) => text ?? "";
    public string ApplyMtRemap(string zh, string source, string? contentProfile)
        => JaNameZhLexicon.Apply(zh, source);
    public int JaAsrPairCount => JaAsrGeneralLexicon.PairCount;
    public int MtRemapRuleCount => JaNameZhLexicon.RuleCount;
    public int AvGlossaryPairCount => 0;
    public string? JaAsrLoadedFromPath => JaAsrGeneralLexicon.LoadedFromPath;
}
