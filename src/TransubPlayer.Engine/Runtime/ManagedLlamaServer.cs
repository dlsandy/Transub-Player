using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using TransubPlayer.Core.Mt;

namespace TransubPlayer.Engine.Runtime;

/// <summary>
/// Spawns Engine-managed llama-server for live MT (Metal on macOS).
/// Mirrors Windows <c>LlamaServerProcess</c>: health adopt, foreign-port dodge, ngl fallback.
/// </summary>
internal sealed class ManagedLlamaServer : IDisposable
{
    private static readonly SemaphoreSlim StartGate = new(1, 1);
    private Process? _process;

    public string BaseUrl { get; private set; } = ManagedLlmCatalog.DefaultBaseUrl;
    public string? V1Url => string.IsNullOrWhiteSpace(BaseUrl) ? null : OpenAiNumberedMtClient.NormalizeV1BaseUrl(BaseUrl);
    public bool Spawned { get; private set; }
    public string? ModelPath { get; private set; }
    public string? ExePath { get; private set; }

    public static async Task<bool> IsHealthyAsync(string? baseOrV1, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseOrV1)) return false;
        var v1 = OpenAiNumberedMtClient.NormalizeV1BaseUrl(baseOrV1);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var res = await http.GetAsync($"{v1}/models", ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return false;
            var json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                return true;
            return doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Something answers HTTP on the port but is not llama-server (Win parity).</summary>
    private static async Task<bool> PortBlockedByForeignServiceAsync(string baseOrV1, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(baseOrV1)) return false;
        var v1 = OpenAiNumberedMtClient.NormalizeV1BaseUrl(baseOrV1);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var res = await http.GetAsync($"{v1}/models", ct).ConfigureAwait(false);
            if (await IsHealthyAsync(v1, ct).ConfigureAwait(false))
                return false;
            // Any HTTP response that is not a models list ⇒ foreign owner.
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string> EnsureRunningAsync(
        string dataRoot,
        string? preferredBaseOrV1,
        Action<string>? log,
        CancellationToken ct,
        bool preferCpu = false,
        string? modelId = null)
    {
        await StartGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await EnsureRunningLockedAsync(dataRoot, preferredBaseOrV1, log, ct, preferCpu, modelId)
                .ConfigureAwait(false);
        }
        finally
        {
            StartGate.Release();
        }
    }

    private async Task<string> EnsureRunningLockedAsync(
        string dataRoot,
        string? preferredBaseOrV1,
        Action<string>? log,
        CancellationToken ct,
        bool preferCpu,
        string? modelId)
    {
        var id = ManagedLlmCatalog.Normalize(modelId);

        // 1) Already spawned by us with the selected family and still healthy.
        if (Spawned && _process is { HasExited: false } && !string.IsNullOrWhiteSpace(BaseUrl)
            && ModelPath is not null
            && ManagedLlmCatalog.MatchesFamily(ModelPath, id)
            && await IsHealthyAsync(BaseUrl, ct).ConfigureAwait(false))
        {
            var v1 = OpenAiNumberedMtClient.NormalizeV1BaseUrl(BaseUrl);
            log?.Invoke("mt_ready · " + v1);
            return v1;
        }

        if (!ManagedLlmInstaller.IsReady(dataRoot, id))
            throw new InvalidOperationException("mt_runtime_missing");

        ExePath = ManagedLlmInstaller.FindLlamaServer(dataRoot)
            ?? throw new InvalidOperationException("llama_server_missing");
        var preferredGguf = ManagedLlmInstaller.FindPreferredGguf(dataRoot, id)
            ?? throw new InvalidOperationException("mt_gguf_missing");
        var priorModel = ModelPath;
        ModelPath = preferredGguf;

        // 2) Adopt healthy URL only when we own that process with the selected family.
        var forceNewPort = false;
        foreach (var candidate in CandidateUrls(preferredBaseOrV1))
        {
            if (!await IsHealthyAsync(candidate, ct).ConfigureAwait(false))
                continue;

            var ourProcess = Spawned && _process is { HasExited: false };
            var familyOk = priorModel is not null && ManagedLlmCatalog.MatchesFamily(priorModel, id);

            if (ourProcess && familyOk)
            {
                BaseUrl = OpenAiNumberedMtClient.ServerRootFromV1(
                    OpenAiNumberedMtClient.NormalizeV1BaseUrl(candidate));
                var adopted = OpenAiNumberedMtClient.NormalizeV1BaseUrl(BaseUrl);
                log?.Invoke("mt_ready · " + adopted);
                return adopted;
            }

            if (ourProcess && !familyOk)
            {
                log?.Invoke("mt_model_mismatch · restarting for " + Path.GetFileName(preferredGguf));
                Stop();
                break;
            }

            // External healthy server on the URL while we have a preferred GGUF → spawn ours on a free port.
            log?.Invoke("mt_external_on_port · spawning preferred GGUF on free port");
            forceNewPort = true;
            break;
        }

        var port = ManagedLlmCatalog.DefaultPort;
        var preferredRoot = string.IsNullOrWhiteSpace(preferredBaseOrV1)
            ? ManagedLlmCatalog.DefaultBaseUrl
            : OpenAiNumberedMtClient.ServerRootFromV1(
                OpenAiNumberedMtClient.NormalizeV1BaseUrl(preferredBaseOrV1));
        try
        {
            var uri = new Uri(preferredRoot);
            if (!uri.IsDefaultPort) port = uri.Port;
        }
        catch { /* keep default */ }

        var url = $"http://127.0.0.1:{port}";
        if (!forceNewPort && await PortBlockedByForeignServiceAsync(url, ct).ConfigureAwait(false))
            forceNewPort = true;
        else if (!forceNewPort
                 && await PortBusyAsync(port, ct).ConfigureAwait(false)
                 && !await IsHealthyAsync(url, ct).ConfigureAwait(false))
            forceNewPort = true;

        if (forceNewPort)
        {
            var blocked = port;
            port = FindFreePort();
            url = $"http://127.0.0.1:{port}";
            log?.Invoke($"mt_port_busy · {blocked} → {port}");
        }

        BaseUrl = url;
        Exception? last = null;
        // Win: when ASR holds GPU, try CPU/low-ngl first; else GPU-first with CPU fallback.
        var nglOrder = preferCpu ? new[] { 0, 40, 99 } : new[] { 99, 40, 0 };
        foreach (var ngl in nglOrder)
        {
            ct.ThrowIfCancellationRequested();
            Stop();
            try
            {
                StartOnce(ExePath!, ModelPath!, port, ngl, log);
                var timeoutSec = preferCpu
                    ? (ngl == 0 ? 120 : 45)
                    : (ngl > 0 ? 90 : 180);
                var ok = await WaitHealthyAsync(url, timeoutSec, ct, log).ConfigureAwait(false);
                if (ok)
                {
                    Spawned = true;
                    var v1 = OpenAiNumberedMtClient.NormalizeV1BaseUrl(url);
                    log?.Invoke($"mt_ready · {v1} · ngl={ngl}");
                    return v1;
                }

                last = new TimeoutException($"llama_server_timeout ngl={ngl}");
            }
            catch (Exception ex)
            {
                last = ex;
                log?.Invoke($"mt_start_failed ngl={ngl}: {ex.Message}");
            }
        }

        Stop();
        throw last ?? new InvalidOperationException("llama_server_start_failed");
    }

    private static IEnumerable<string> CandidateUrls(string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
            yield return preferred!;
        yield return ManagedLlmCatalog.DefaultV1Url;
        yield return ManagedLlmCatalog.DefaultBaseUrl;
    }

    private void StartOnce(string exe, string model, int port, int ngl, Action<string>? log)
    {
        var start = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[]
                 {
                     "-m", model,
                     "--host", "127.0.0.1",
                     "--port", port.ToString(),
                     "-c", "4096",
                     "-ngl", ngl.ToString(),
                     "-a", "hymt",
                 })
        {
            start.ArgumentList.Add(a);
        }

        // Win LlamaServerProcess: TranslateGemma → gemma; Murasaki → chatml; always --no-jinja.
        var fileName = Path.GetFileName(model);
        start.ArgumentList.Add("--no-jinja");
        start.ArgumentList.Add("--chat-template");
        if (fileName.Contains("murasaki", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add("chatml");
        else
            start.ArgumentList.Add("gemma");

        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log?.Invoke("[llama] " + e.Data);
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) log?.Invoke("[llama] " + e.Data);
        };
        if (!_process.Start())
            throw new InvalidOperationException("llama_server_process_start_failed");
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    private async Task<bool> WaitHealthyAsync(string url, int timeoutSec, CancellationToken ct, Action<string>? log)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var proc = _process;
            try
            {
                if (proc is { HasExited: true })
                {
                    log?.Invoke($"llama_server_exited:{proc.ExitCode}");
                    return false;
                }
            }
            catch
            {
                return false;
            }

            if (await IsHealthyAsync(url, ct).ConfigureAwait(false))
                return true;
            await Task.Delay(500, ct).ConfigureAwait(false);
        }

        return false;
    }

    private static async Task<bool> PortBusyAsync(int port, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var reg = ct.Register(() => { try { client.Close(); } catch { /* ignore */ } });
            await client.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                try { _process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                try { _process.WaitForExit(3000); } catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
        finally
        {
            try { _process?.Dispose(); } catch { /* ignore */ }
            _process = null;
            Spawned = false;
        }
    }

    public void Dispose() => Stop();
}
