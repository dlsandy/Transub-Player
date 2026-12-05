using System.IO.Compression;

namespace TransubPlayer.Services;

internal sealed record ManagedGgufSpec(
    string Id,
    string DisplayName,
    string FileName,
    string GgufUrl,
    string SizeHint,
    int SizeHintMb);

/// <summary>Lightweight GGUF + llama-server catalog (Player default: TranslateGemma 4B Q4).</summary>
internal static class ManagedLlmCatalog
{
    /// <summary>Pinned llama.cpp release for fresh installs (win-vulkan-x64). Existing installs are kept.</summary>
    public const string LlamaCppTag = "b12921";

    /// <summary>Written beside llama-server.exe so <see cref="ManagedLlmInstaller"/> can detect stale runtimes.</summary>
    public const string LlamaRuntimeTagFileName = "llama-cpp.tag";

    /// <summary>GGUF must reach this fraction of <see cref="ManagedGgufSpec.SizeHintMb"/> to count as complete.</summary>
    public const double GgufCompleteSizeRatio = 0.7;

    public static readonly ManagedGgufSpec TranslateGemma4B = new(
        TranslateModels.TranslateGemma4B,
        "TranslateGemma 4B Q4",
        "translategemma-4b-it-Q4_K_M.gguf",
        "https://huggingface.co/bullerwins/translategemma-4b-it-GGUF/resolve/main/translategemma-4b-it-Q4_K_M.gguf",
        "约 2.5 GB",
        SizeHintMb: 2490);

    /// <summary>
    /// Optional JA→ZH ACGN model (CoT off for live subtitles).
    /// Uses mradermacher quant — official Murasaki-Project GGUF often 404s on hf-mirror.
    /// </summary>
    public static readonly ManagedGgufSpec Murasaki4B = new(
        TranslateModels.Murasaki4B,
        "Murasaki 4B IQ4_XS",
        "Murasaki-4B-v0.3.IQ4_XS.gguf",
        "https://huggingface.co/mradermacher/Murasaki-4B-v0.3-GGUF/resolve/main/Murasaki-4B-v0.3.IQ4_XS.gguf",
        "约 2.5 GB",
        SizeHintMb: 2490);

    /// <summary>Default download for wizard / one-click.</summary>
    public static ManagedGgufSpec PreferDefault() => TranslateGemma4B;

    public static long MinGgufBytes(ManagedGgufSpec spec)
        => (long)(spec.SizeHintMb * 1024L * 1024L * GgufCompleteSizeRatio);

    /// <summary>Fallback floor when accepting any *.gguf (unknown name).</summary>
    public static long AnyGgufMinBytes => MinGgufBytes(TranslateGemma4B);

    public static string LlamaServerZipUrl =>
        $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaCppTag}/llama-{LlamaCppTag}-bin-win-vulkan-x64.zip";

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
}

/// <summary>Downloads llama-server runtime and GGUF into the resolved advanced-llm dirs.</summary>
internal static class ManagedLlmInstaller
{
    /// <summary>
    /// True when a usable <c>llama-server.exe</c> is on disk.
    /// Presence only — do not require <see cref="ManagedLlmCatalog.LlamaCppTag"/> match,
    /// otherwise every Player release that bumps the pin falsely reports「缺少运行库」and forces a re-download.
    /// </summary>
    public static bool HasLlamaRuntime(AppSettings? settings)
    {
        var installRoot = AppPaths.ResolveAdvancedLlmInstallRoot(settings);
        if (HasLlamaRuntime(installRoot))
            return true;

        // Custom dir: only that tree counts so an empty chosen folder still gets installed.
        if (!string.IsNullOrWhiteSpace(settings?.AdvancedLlmPath))
            return false;

        // Shared / Transub trees: any llama-server is enough (do not overwrite foreign installs).
        return HasLlamaRuntime(AppPaths.ResolveAdvancedLlmRoot(settings));
    }

    /// <summary>Player-managed runtime exists but is not the pinned download tag (optional upgrade).</summary>
    public static bool NeedsLlamaRuntimeUpgrade(AppSettings? settings)
    {
        var installRoot = AppPaths.ResolveAdvancedLlmInstallRoot(settings);
        if (!HasLlamaRuntime(installRoot))
            return false;
        return !IsCurrentLlamaRuntimeTag(Path.Combine(installRoot, "runtime"));
    }

    public static bool HasLlamaRuntime(string? root = null)
    {
        root ??= AppPaths.ResolveAdvancedLlmRoot();
        if (root is null) return false;
        var runtime = Path.Combine(root, "runtime");
        if (!Directory.Exists(runtime)) return false;
        if (File.Exists(Path.Combine(runtime, "llama-server.exe"))) return true;
        try
        {
            return Directory.EnumerateFiles(runtime, "llama-server.exe", SearchOption.AllDirectories).Any();
        }
        catch
        {
            return false;
        }
    }

    public static bool IsCurrentLlamaRuntimeTag(string runtimeDir)
    {
        try
        {
            var path = Path.Combine(runtimeDir, ManagedLlmCatalog.LlamaRuntimeTagFileName);
            if (!File.Exists(path)) return false;
            var tag = File.ReadAllText(path).Trim();
            return string.Equals(tag, ManagedLlmCatalog.LlamaCppTag, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void WriteLlamaRuntimeTag(string runtimeDir)
        => WriteLlamaRuntimeTag(runtimeDir, ManagedLlmCatalog.LlamaCppTag);

    public static bool HasPreferredGguf(AppSettings settings)
        => HasSelectedGguf(settings);

    /// <summary>
    /// True when the user-selected MT family GGUF is present.
    /// Checks the install root first; when no custom path is set, also accepts a scored Transub tree.
    /// </summary>
    public static bool HasSelectedGguf(AppSettings settings)
    {
        var modelId = settings.TranslateModelId;
        var installRoot = AppPaths.ResolveAdvancedLlmInstallRoot(settings);
        if (HasGgufForModel(installRoot, modelId))
            return true;

        if (!string.IsNullOrWhiteSpace(settings.AdvancedLlmPath))
            return false;

        var root = AppPaths.ResolveAdvancedLlmRoot(settings);
        if (root is null) return false;
        try
        {
            if (string.Equals(
                    Path.GetFullPath(root),
                    Path.GetFullPath(installRoot),
                    StringComparison.OrdinalIgnoreCase))
                return false;
        }
        catch
        {
            // fall through
        }

        return HasGgufForModel(root, modelId);
    }

    /// <summary>
    /// True when any managed translation GGUF (TranslateGemma / Murasaki) is present.
    /// Used by wizard completion when the default MT path still applies.
    /// </summary>
    public static bool HasAnyTranslationGguf(string? root = null)
    {
        root ??= AppPaths.ResolveAdvancedLlmRoot();
        if (root is null) return false;
        var models = Path.Combine(root, "models");
        if (!Directory.Exists(models)) return false;
        var minPreferred = ManagedLlmCatalog.MinGgufBytes(ManagedLlmCatalog.PreferDefault());
        foreach (var name in TranslateModels.PreferredFilenames)
        {
            var p = Path.Combine(models, name);
            if (IsCompleteGguf(p, minPreferred) && IsTranslationGguf(p))
                return true;
        }

        try
        {
            return Directory.EnumerateFiles(models, "*.gguf", SearchOption.TopDirectoryOnly)
                .Any(f => IsCompleteGguf(f, ManagedLlmCatalog.AnyGgufMinBytes) && IsTranslationGguf(f));
        }
        catch
        {
            return false;
        }
    }

    public static bool HasPreferredGguf(string? root = null)
        => HasAnyTranslationGguf(root);

    public static bool HasGgufForModel(string root, string? modelId)
    {
        var models = Path.Combine(root, "models");
        if (!Directory.Exists(models)) return false;
        var spec = TranslateModels.ResolveSpec(modelId);
        var minBytes = ManagedLlmCatalog.MinGgufBytes(spec);
        foreach (var name in TranslateModels.PreferredFilenamesFor(modelId))
        {
            var p = Path.Combine(models, name);
            if (IsCompleteGguf(p, minBytes) && TranslateModels.MatchesFamily(p, modelId))
                return true;
        }

        try
        {
            return Directory.EnumerateFiles(models, "*.gguf", SearchOption.TopDirectoryOnly)
                .Any(f => IsCompleteGguf(f, minBytes) && TranslateModels.MatchesFamily(f, modelId));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Managed MT GGUFs only — not bare chat Instruct weights.</summary>
    public static bool IsTranslationGguf(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return name.Contains("translategemma", StringComparison.OrdinalIgnoreCase)
               || name.Contains("murasaki", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCompleteGguf(string path, long minBytes)
    {
        // Hub / installer leftovers (*.partial, *.incomplete) must not count as installed.
        if (string.IsNullOrWhiteSpace(path) || AsrModelIntegrity.IsIncompletePath(path))
            return false;
        return MeetsMinGgufSize(path, minBytes);
    }

    /// <summary>Size check only — used on the in-progress <c>.partial</c> file before rename.</summary>
    public static bool MeetsMinGgufSize(string path, long minBytes)
    {
        if (!File.Exists(path)) return false;
        try
        {
            return new FileInfo(path).Length >= Math.Max(minBytes, 1024L * 1024);
        }
        catch
        {
            return false;
        }
    }

    public static Task EnsureLlamaRuntimeAsync(
        Action<string> status,
        Action<string> log,
        CancellationToken ct)
        => EnsureLlamaRuntimeAsync(settings: null, status, log, ct);

    public static async Task EnsureLlamaRuntimeAsync(
        AppSettings? settings,
        Action<string> status,
        Action<string> log,
        CancellationToken ct)
    {
        // Already usable → keep it. Tag bumps must not force a ~37 MB re-download on every Player upgrade.
        if (HasLlamaRuntime(settings))
        {
            status(Localization.Loc.Get("Settings.PackStatus.LlamaReady"));
            return;
        }

        var installRoot = AppPaths.ResolveAdvancedLlmInstallRoot(settings);

        await ModelDownloadActivity.RunAsync(async token =>
        {
            var root = installRoot;
            Directory.CreateDirectory(root);
            var zipPath = Path.Combine(root, "llama-server-vulkan.zip");
            status(Localization.Loc.Get("Settings.Status.LlamaDownloading"));
            log("下载 " + ManagedLlmCatalog.LlamaServerZipUrl);
            await DownloadFileAsync(ManagedLlmCatalog.LlamaServerZipUrl, zipPath, status, token, minCompleteBytes: 20_000_000)
                .ConfigureAwait(false);

            status(Localization.Loc.Get("Settings.Status.LlamaExtracting"));
            var runtimeDir = InstallLlamaRuntimeFromZip(
                zipPath,
                settings,
                tagOverride: ManagedLlmCatalog.LlamaCppTag,
                deleteZip: true);
            status(Localization.Loc.Get("Settings.Status.LlamaInstalled"));
            log($"llama-server {ManagedLlmCatalog.LlamaCppTag} → " + runtimeDir);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Install from a local llama.cpp Windows zip (same flatten as auto-download).
    /// Official releases do not ship <c>llama-cpp.tag</c> — Player writes that marker after install.
    /// </summary>
    public static string InstallLlamaRuntimeFromZip(
        string zipPath,
        AppSettings? settings = null,
        string? tagOverride = null,
        bool deleteZip = false)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new InvalidOperationException(Localization.Loc.Get("Settings.ManualInstall.LlamaZipMissing"));

        var root = AppPaths.ResolveAdvancedLlmInstallRoot(settings);
        var runtimeDir = AppPaths.ResolveAdvancedLlmRuntimeDir(settings);
        Directory.CreateDirectory(runtimeDir);

        var extractTemp = Path.Combine(root, "runtime-extract");
        if (Directory.Exists(extractTemp))
            Directory.Delete(extractTemp, recursive: true);
        Directory.CreateDirectory(extractTemp);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, extractTemp, overwriteFiles: true);

            var exe = Directory.EnumerateFiles(extractTemp, "llama-server.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidOperationException(Localization.Loc.Get("Settings.ManualInstall.LlamaZipNoExe"));
            var exeDir = Path.GetDirectoryName(exe)
                ?? throw new InvalidOperationException(Localization.Loc.Get("Settings.ManualInstall.LlamaZipNoExe"));

            // Vulkan package needs sibling DLLs next to llama-server.exe — not the exe alone.
            foreach (var file in Directory.EnumerateFiles(exeDir, "*", SearchOption.TopDirectoryOnly))
            {
                var dest = Path.Combine(runtimeDir, Path.GetFileName(file));
                File.Copy(file, dest, overwrite: true);
            }

            if (!File.Exists(Path.Combine(runtimeDir, "llama-server.exe")))
                throw new InvalidOperationException(Localization.Loc.Get("Settings.ManualInstall.LlamaZipInstallFailed"));

            var tag = tagOverride
                ?? TryParseLlamaCppTagFromName(Path.GetFileName(zipPath))
                ?? TryParseLlamaCppTagFromName(Path.GetFileName(exeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            if (!string.IsNullOrWhiteSpace(tag))
                WriteLlamaRuntimeTag(runtimeDir, tag);
            else
                WriteLlamaRuntimeTag(runtimeDir);

            return runtimeDir;
        }
        finally
        {
            try { Directory.Delete(extractTemp, recursive: true); } catch { /* ignore */ }
            if (deleteZip)
            {
                try { File.Delete(zipPath); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>Parse <c>b12921</c> from names like <c>llama-b12921-bin-win-vulkan-x64.zip</c>.</summary>
    public static string? TryParseLlamaCppTagFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        // llama-b12921-… or bare b12921
        var m = System.Text.RegularExpressions.Regex.Match(
            name.Trim(),
            @"(?:^|[^\w])(?:llama-)?(b\d+)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;
        if (System.Text.RegularExpressions.Regex.IsMatch(name.Trim(), @"^b\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return name.Trim();
        return null;
    }

    public static void WriteLlamaRuntimeTag(string runtimeDir, string tag)
    {
        Directory.CreateDirectory(runtimeDir);
        File.WriteAllText(
            Path.Combine(runtimeDir, ManagedLlmCatalog.LlamaRuntimeTagFileName),
            tag.Trim() + Environment.NewLine);
    }

    public static Task EnsureGgufAsync(
        string? hfEndpoint,
        Action<string> status,
        Action<string> log,
        CancellationToken ct)
        => EnsureGgufAsync(hfEndpoint, status, log, ct, modelId: null, settings: null);

    public static Task EnsureGgufAsync(
        string? hfEndpoint,
        Action<string> status,
        Action<string> log,
        CancellationToken ct,
        string? modelId)
        => EnsureGgufAsync(hfEndpoint, status, log, ct, modelId, settings: null);

    public static async Task EnsureGgufAsync(
        string? hfEndpoint,
        Action<string> status,
        Action<string> log,
        CancellationToken ct,
        string? modelId,
        AppSettings? settings)
    {
        var spec = string.IsNullOrWhiteSpace(modelId)
            ? ManagedLlmCatalog.PreferDefault()
            : TranslateModels.ResolveSpec(modelId);
        var root = AppPaths.ResolveAdvancedLlmInstallRoot(settings);
        if (HasGgufForModel(root, spec.Id))
        {
            status(Localization.Loc.Get("Settings.Models.TranslateDone"));
            return;
        }

        var modelsDir = AppPaths.ResolveAdvancedLlmModelsDir(settings);
        Directory.CreateDirectory(modelsDir);
        var dest = Path.Combine(modelsDir, spec.FileName);
        var minBytes = ManagedLlmCatalog.MinGgufBytes(spec);
        if (IsCompleteGguf(dest, minBytes))
        {
            status(Localization.Loc.Get("Settings.Models.TranslateDone"));
            return;
        }

        var url = ManagedLlmCatalog.ApplyHfMirror(spec.GgufUrl, hfEndpoint);
        await ModelDownloadActivity.RunAsync(async token =>
        {
            status(Localization.Loc.Format("Settings.ModelDownload.Starting", spec.DisplayName, spec.SizeHint));
            log("下载 " + url);
            var partial = dest + ".partial";
            try
            {
                await DownloadFileAsync(url, partial, status, token, minCompleteBytes: minBytes).ConfigureAwait(false);
                // Do not call IsCompleteGguf on *.partial — that helper rejects the suffix as Hub residue.
                if (!MeetsMinGgufSize(partial, minBytes))
                {
                    var actual = File.Exists(partial)
                        ? DownloadProgressUi.FormatBytes(new FileInfo(partial).Length)
                        : "0 B";
                    throw new InvalidOperationException(
                        Localization.Loc.Format(
                            "Settings.ModelDownload.Incomplete",
                            spec.DisplayName,
                            actual,
                            spec.SizeHint));
                }

                if (File.Exists(dest)) File.Delete(dest);
                File.Move(partial, dest);
            }
            catch
            {
                try { if (File.Exists(partial)) File.Delete(partial); } catch { /* ignore */ }
                throw;
            }

            status(Localization.Loc.Get("Settings.Status.GgufDownloaded"));
            log("GGUF → " + dest);
        }, ct).ConfigureAwait(false);
    }

    public static void OpenModelsFolder(AppSettings? settings = null)
    {
        var dir = AppPaths.ResolveAdvancedLlmModelsDir(settings);
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true,
        });
    }

    public static void OpenGgufDownloadPage(string? hfEndpoint, string? modelId = null)
    {
        var spec = string.IsNullOrWhiteSpace(modelId)
            ? ManagedLlmCatalog.PreferDefault()
            : TranslateModels.ResolveSpec(modelId);
        var url = ManagedLlmCatalog.ApplyHfMirror(spec.GgufUrl, hfEndpoint);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true,
        });
    }

    internal static Task DownloadFileAsync(
        string url,
        string destPath,
        Action<string>? status,
        CancellationToken ct,
        long? minCompleteBytes = null)
        => RemoteFileDownloader.DownloadAsync(url, destPath, status, ct, minCompleteBytes);
}
