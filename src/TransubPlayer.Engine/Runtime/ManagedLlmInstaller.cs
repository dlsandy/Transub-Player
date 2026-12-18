using System.Formats.Tar;
using System.IO.Compression;

namespace TransubPlayer.Engine.Runtime;

/// <summary>Downloads llama-server + TranslateGemma GGUF into <c>{dataRoot}/advanced-llm</c>.</summary>
internal static class ManagedLlmInstaller
{
    private static readonly string[] GitHubProxyPrefixes =
    [
        "https://ghproxy.net/",
        "https://ghproxy.cn/",
    ];

    public static bool HasLlamaRuntime(string dataRoot)
    {
        var exe = FindLlamaServer(dataRoot);
        return exe is not null && File.Exists(exe);
    }

    public static bool HasPreferredGguf(string dataRoot, string? modelId = null)
        => FindPreferredGguf(dataRoot, modelId) is not null;

    public static bool IsReady(string dataRoot, string? modelId = null)
        => HasLlamaRuntime(dataRoot) && HasPreferredGguf(dataRoot, modelId);

    public static string? FindLlamaServer(string dataRoot)
    {
        var runtime = EnginePaths.AdvancedLlmRuntimeDir(dataRoot);
        var name = ManagedLlmCatalog.LlamaServerBinaryName();
        var direct = Path.Combine(runtime, name);
        if (File.Exists(direct)) return direct;
        try
        {
            if (!Directory.Exists(runtime)) return null;
            return Directory.EnumerateFiles(runtime, name, SearchOption.AllDirectories).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static string? FindPreferredGguf(string dataRoot, string? modelId = null)
    {
        var models = EnginePaths.AdvancedLlmModelsDir(dataRoot);
        if (!Directory.Exists(models)) return null;
        var id = ManagedLlmCatalog.Normalize(modelId);
        var spec = ManagedLlmCatalog.ResolveSpec(id);
        var min = ManagedLlmCatalog.MinGgufBytes(spec);
        foreach (var name in ManagedLlmCatalog.PreferredFilenamesFor(id))
        {
            var p = Path.Combine(models, name);
            if (IsCompleteGguf(p, min) && ManagedLlmCatalog.MatchesFamily(p, id))
                return p;
        }

        try
        {
            return Directory.EnumerateFiles(models, "*.gguf", SearchOption.TopDirectoryOnly)
                .Where(f => IsCompleteGguf(f, min)
                            && ManagedLlmCatalog.MatchesFamily(f, id)
                            && !IsOversizedTranslateGemmaSibling(f))
                .OrderBy(f => new FileInfo(f).Length)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static bool IsCompleteGguf(string path, long minBytes)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".incomplete", StringComparison.OrdinalIgnoreCase))
            return false;
        return MeetsMinSize(path, minBytes);
    }

    public static bool MeetsMinSize(string path, long minBytes)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length >= Math.Max(minBytes, 1024L * 1024);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Win LlamaServerProcess — refuse 9B/12B/27B siblings that OOM the start.</summary>
    public static bool IsOversizedTranslateGemmaSibling(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        if (!name.Contains("translategemma", StringComparison.Ordinal)) return false;
        return name.Contains("12b", StringComparison.Ordinal)
               || name.Contains("9b", StringComparison.Ordinal)
               || name.Contains("27b", StringComparison.Ordinal);
    }

    public static async Task EnsureAllAsync(
        string dataRoot,
        Action<string> status,
        CancellationToken ct,
        string? modelId = null)
    {
        await EnsureLlamaRuntimeAsync(dataRoot, status, ct).ConfigureAwait(false);
        await EnsureGgufAsync(dataRoot, status, ct, modelId).ConfigureAwait(false);
        status("mt_runtime_ready");
    }

    public static async Task EnsureLlamaRuntimeAsync(string dataRoot, Action<string> status, CancellationToken ct)
    {
        if (HasLlamaRuntime(dataRoot))
        {
            status("mt_llama_ready");
            return;
        }

        var root = EnginePaths.AdvancedLlmRoot(dataRoot);
        var runtimeDir = EnginePaths.AdvancedLlmRuntimeDir(dataRoot);
        Directory.CreateDirectory(runtimeDir);

        var url = ManagedLlmCatalog.LlamaServerArchiveUrl();
        var archiveName = ManagedLlmCatalog.ArchiveIsTarGz() ? "llama-server-macos.tar.gz" : "llama-server.zip";
        var archivePath = Path.Combine(root, archiveName);
        status("downloading_mt_runtime:pending");
        await DownloadFileAsync(url, archivePath, token => status("downloading_mt_runtime:" + token), ct, minCompleteBytes: 5_000_000)
            .ConfigureAwait(false);

        status("extracting_mt_runtime");
        var extractTemp = Path.Combine(root, "runtime-extract");
        if (Directory.Exists(extractTemp))
            Directory.Delete(extractTemp, recursive: true);
        Directory.CreateDirectory(extractTemp);

        if (ManagedLlmCatalog.ArchiveIsTarGz())
            ExtractTarGz(archivePath, extractTemp);
        else
            ZipFile.ExtractToDirectory(archivePath, extractTemp, overwriteFiles: true);

        var exeName = ManagedLlmCatalog.LlamaServerBinaryName();
        var exe = Directory.EnumerateFiles(extractTemp, exeName, SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new InvalidOperationException("llama_server_missing_in_archive");
        var exeDir = Path.GetDirectoryName(exe)
            ?? throw new InvalidOperationException("llama_server_dir_missing");

        foreach (var file in Directory.EnumerateFiles(exeDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(runtimeDir, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
        }

        // Copy nested dylibs / frameworks one level if present beside the binary tree.
        foreach (var file in Directory.EnumerateFiles(exeDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(exeDir, file);
            if (rel is "." or "") continue;
            if (!rel.Contains(Path.DirectorySeparatorChar) && !rel.Contains(Path.AltDirectorySeparatorChar))
                continue;
            var dest = Path.Combine(runtimeDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }

        var installed = Path.Combine(runtimeDir, exeName);
        if (!File.Exists(installed))
            throw new InvalidOperationException("llama_server_install_failed");

        ClearQuarantineAndMakeExecutable(runtimeDir, installed);
        File.WriteAllText(
            Path.Combine(runtimeDir, ManagedLlmCatalog.LlamaRuntimeTagFileName),
            ManagedLlmCatalog.LlamaCppTag + Environment.NewLine);

        try { File.Delete(archivePath); } catch { /* ignore */ }
        try { Directory.Delete(extractTemp, recursive: true); } catch { /* ignore */ }

        status("mt_llama_ready");
    }

    public static async Task EnsureGgufAsync(
        string dataRoot,
        Action<string> status,
        CancellationToken ct,
        string? modelId = null)
    {
        var spec = ManagedLlmCatalog.ResolveSpec(modelId);
        if (HasPreferredGguf(dataRoot, spec.Id))
        {
            status("mt_gguf_ready");
            return;
        }

        var modelsDir = EnginePaths.AdvancedLlmModelsDir(dataRoot);
        Directory.CreateDirectory(modelsDir);
        var dest = Path.Combine(modelsDir, spec.FileName);
        var minBytes = ManagedLlmCatalog.MinGgufBytes(spec);
        var hf = Environment.GetEnvironmentVariable("TRANSUB_HF_ENDPOINT")
                 ?? Environment.GetEnvironmentVariable("HF_ENDPOINT");
        if (string.IsNullOrWhiteSpace(hf) && AsrModelDownloader.IsMainlandChina())
            hf = AsrModelDownloader.ChinaMirrorBase;

        var url = ManagedLlmCatalog.ApplyHfMirror(spec.GgufUrl, hf);
        status($"downloading_mt_gguf:pending · {spec.DisplayName}");
        var partial = dest + ".partial";
        try
        {
            await DownloadFileAsync(
                    url,
                    partial,
                    token => status($"downloading_mt_gguf:{token} · {spec.DisplayName}"),
                    ct,
                    minCompleteBytes: minBytes)
                .ConfigureAwait(false);
            if (!MeetsMinSize(partial, minBytes))
                throw new InvalidOperationException("mt_gguf_incomplete");
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(partial, dest);
        }
        catch
        {
            try { if (File.Exists(partial)) File.Delete(partial); } catch { /* ignore */ }
            throw;
        }

        status("mt_gguf_ready");
    }

    private static void ExtractTarGz(string archivePath, string destDir)
    {
        using var fs = File.OpenRead(archivePath);
        using var gzip = new GZipStream(fs, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(gzip, destDir, overwriteFiles: true);
    }

    private static void ClearQuarantineAndMakeExecutable(string runtimeDir, string exePath)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(
                exePath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch { /* ignore */ }

        try
        {
            using var p = ProcessStart("xattr", $"-dr com.apple.quarantine \"{runtimeDir}\"");
            p?.WaitForExit(5000);
        }
        catch { /* ignore */ }
    }

    private static System.Diagnostics.Process? ProcessStart(string file, string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = file,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return System.Diagnostics.Process.Start(psi);
    }

    private static async Task DownloadFileAsync(
        string url,
        string destPath,
        Action<string> progress,
        CancellationToken ct,
        long? minCompleteBytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        var ranked = await DownloadMirrorProbe.RankAsync(BuildDownloadCandidates(url), progress, ct)
            .ConfigureAwait(false);
        Exception? last = null;
        foreach (var candidate in ranked)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadOnceAsync(candidate, destPath, progress, ct).ConfigureAwait(false);
                if (minCompleteBytes is long min && !MeetsMinSize(destPath, min))
                    throw new InvalidOperationException($"download_too_small:{new FileInfo(destPath).Length}");
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { /* ignore */ }
                progress("retry:" + ShortHost(candidate));
            }
        }

        throw new InvalidOperationException("download_failed:" + (last?.Message ?? "all_mirrors_failed"));
    }

    private static IEnumerable<string> BuildDownloadCandidates(string url)
    {
        if (url.Contains("github.com/", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var prefix in GitHubProxyPrefixes)
                yield return prefix + url;
            yield return url;
            yield break;
        }

        yield return url;
        if (url.StartsWith("https://huggingface.co/", StringComparison.OrdinalIgnoreCase))
            yield return AsrModelDownloader.ChinaMirrorBase + url["https://huggingface.co".Length..];
        else if (url.StartsWith("https://hf-mirror.com/", StringComparison.OrdinalIgnoreCase))
            yield return AsrModelDownloader.OfficialBase + url["https://hf-mirror.com".Length..];
    }

    private static async Task DownloadOnceAsync(
        string url,
        string destPath,
        Action<string> progress,
        CancellationToken ct)
    {
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var http = DownloadMirrorProbe.CreateDownloadClient(TimeSpan.FromHours(4));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength;
        progress(DownloadProgressToken.Format(0, total));
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[256 * 1024];
        long written = 0;
        int read;
        var last = DateTime.UtcNow;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            if ((DateTime.UtcNow - last).TotalMilliseconds >= 400)
            {
                last = DateTime.UtcNow;
                progress(DownloadProgressToken.Format(written, total));
            }
        }

        if (written > 0)
            progress(DownloadProgressToken.Format(written, total));
        await output.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string ShortHost(string url)
    {
        try { return new Uri(url).Host; }
        catch { return "mirror"; }
    }
}
