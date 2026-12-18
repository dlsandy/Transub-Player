using System.Runtime.InteropServices;

namespace TransubPlayer.Engine.Runtime;

internal sealed record ManagedGgufSpec(
    string Id,
    string DisplayName,
    string FileName,
    string GgufUrl,
    string SizeHint,
    int SizeHintMb);

/// <summary>GGUF + llama-server catalog for Engine-managed MT (Win TranslateModels parity).</summary>
internal static class ManagedLlmCatalog
{
    /// <summary>Pinned llama.cpp release with macos-arm64 Metal builds.</summary>
    public const string LlamaCppTag = "b13002";

    public const string LlamaRuntimeTagFileName = "llama-cpp.tag";
    public const double GgufCompleteSizeRatio = 0.7;
    public const int DefaultPort = 39281;
    public static readonly string DefaultBaseUrl = $"http://127.0.0.1:{DefaultPort}";
    public static readonly string DefaultV1Url = $"{DefaultBaseUrl}/v1";

    public const string TranslateGemma4BId = "translategemma-4b-q4";
    public const string Murasaki4BId = "murasaki-4b-iq4xs";

    public static readonly ManagedGgufSpec TranslateGemma4B = new(
        TranslateGemma4BId,
        "TranslateGemma 4B Q4",
        "translategemma-4b-it-Q4_K_M.gguf",
        "https://huggingface.co/bullerwins/translategemma-4b-it-GGUF/resolve/main/translategemma-4b-it-Q4_K_M.gguf",
        "约 2.5 GB",
        SizeHintMb: 2490);

    /// <summary>JA→ZH ACGN model (Win parity).</summary>
    public static readonly ManagedGgufSpec Murasaki4B = new(
        Murasaki4BId,
        "Murasaki 4B IQ4_XS",
        "Murasaki-4B-v0.3.IQ4_XS.gguf",
        "https://huggingface.co/mradermacher/Murasaki-4B-v0.3-GGUF/resolve/main/Murasaki-4B-v0.3.IQ4_XS.gguf",
        "约 2.5 GB",
        SizeHintMb: 2490);

    public static IReadOnlyList<string> Selectable { get; } = [TranslateGemma4BId, Murasaki4BId];

    private static readonly string[] TranslateGemmaFilenames =
    [
        "translategemma-4b-it-Q4_K_M.gguf",
        "translategemma-4b-it.Q4_K_M.gguf",
        "translategemma-4b-it-q4_k_m.gguf",
        "translategemma-4b-it-Q4_K_S.gguf",
        "translategemma-4b-it-Q5_K_M.gguf",
    ];

    private static readonly string[] MurasakiFilenames =
    [
        "Murasaki-4B-v0.3.IQ4_XS.gguf",
        "Murasaki-4B-v0.3-IQ4_XS.gguf",
        "murasaki-4b-v0.3.iq4_xs.gguf",
        "murasaki-4b-v0.3-iq4_xs.gguf",
    ];

    public static ManagedGgufSpec PreferDefault() => TranslateGemma4B;

    public static string Normalize(string? raw)
    {
        var id = (raw ?? "").Trim();
        if (id.Length == 0) return TranslateGemma4BId;
        if (string.Equals(id, Murasaki4BId, StringComparison.OrdinalIgnoreCase)
            || id.Contains("murasaki", StringComparison.OrdinalIgnoreCase))
            return Murasaki4BId;
        return TranslateGemma4BId;
    }

    public static bool IsMurasaki(string? raw) => Normalize(raw) == Murasaki4BId;

    public static ManagedGgufSpec ResolveSpec(string? raw)
        => IsMurasaki(raw) ? Murasaki4B : TranslateGemma4B;

    public static IReadOnlyList<string> PreferredFilenamesFor(string? raw)
        => IsMurasaki(raw) ? MurasakiFilenames : TranslateGemmaFilenames;

    public static bool MatchesFamily(string pathOrName, string? modelId)
    {
        var name = Path.GetFileName(pathOrName);
        if (string.IsNullOrWhiteSpace(name)) return false;
        return IsMurasaki(modelId)
            ? name.Contains("murasaki", StringComparison.OrdinalIgnoreCase)
            : name.Contains("translategemma", StringComparison.OrdinalIgnoreCase);
    }

    public static long MinGgufBytes(ManagedGgufSpec spec)
        => (long)(spec.SizeHintMb * 1024L * 1024L * GgufCompleteSizeRatio);

    public static string LlamaServerArchiveUrl()
    {
        var tag = LlamaCppTag;
        if (OperatingSystem.IsMacOS())
        {
            var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            return $"https://github.com/ggml-org/llama.cpp/releases/download/{tag}/llama-{tag}-bin-macos-{arch}.tar.gz";
        }
        if (OperatingSystem.IsWindows())
            return $"https://github.com/ggml-org/llama.cpp/releases/download/{tag}/llama-{tag}-bin-win-vulkan-x64.zip";
        throw new PlatformNotSupportedException("managed_llama_unsupported_os");
    }

    public static string LlamaServerBinaryName()
        => OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";

    public static bool ArchiveIsTarGz()
        => !OperatingSystem.IsWindows();

    public static string ApplyHfMirror(string url, string? hfEndpoint)
    {
        if (string.IsNullOrWhiteSpace(hfEndpoint)) return url;
        var ep = hfEndpoint.Trim().TrimEnd('/');
        if (url.StartsWith("https://huggingface.co/", StringComparison.OrdinalIgnoreCase))
            return ep + url["https://huggingface.co".Length..];
        if (url.StartsWith("http://huggingface.co/", StringComparison.OrdinalIgnoreCase))
            return ep + url["http://huggingface.co".Length..];
        return url;
    }

    public static bool IsTranslationGguf(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Contains("translategemma", StringComparison.OrdinalIgnoreCase)
               || name.Contains("murasaki", StringComparison.OrdinalIgnoreCase);
    }
}
