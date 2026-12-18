using System.Net.Http.Json;
using System.Text.Json;

namespace TransubPlayer.Core.Mt;

/// <summary>
/// Shared OpenAI-compatible numbered-line MT client (llama-server).
/// Hosts own process lifecycle and rich prompts; this type only speaks HTTP.
/// </summary>
public sealed class OpenAiNumberedMtClient : IAsyncDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _v1Base;
    private readonly string _serverRoot;
    private string _model;
    private bool _modelResolved;

    public OpenAiNumberedMtClient(string? llmBaseUrl, string model = "hymt", HttpClient? http = null)
    {
        _model = string.IsNullOrWhiteSpace(model) ? "hymt" : model.Trim();
        _v1Base = NormalizeV1BaseUrl(llmBaseUrl);
        _serverRoot = ServerRootFromV1(_v1Base);
        if (http is null)
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            _ownsHttp = true;
        }
        else
        {
            _http = http;
            _ownsHttp = false;
        }
    }

    /// <summary>OpenAI-compatible base ending with <c>/v1</c>.</summary>
    public string BaseUrl => _v1Base;

    /// <summary>llama-server root (no <c>/v1</c>) — used for <c>/health</c>.</summary>
    public string ServerRoot => _serverRoot;

    public string ModelId => _model;

    public static string NormalizeV1BaseUrl(string? llmBaseUrl)
    {
        // Default matches managed llama-server (Win/Mac advanced-llm port 39281).
        var raw = string.IsNullOrWhiteSpace(llmBaseUrl)
            ? "http://127.0.0.1:39281/v1"
            : llmBaseUrl.Trim().TrimEnd('/');
        return raw.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? raw : raw + "/v1";
    }

    /// <summary>Accepts either server root or <c>/v1</c> URL.</summary>
    public static string NormalizeBaseUrl(string? llmBaseUrl) => NormalizeV1BaseUrl(llmBaseUrl);

    public static string ServerRootFromV1(string v1Base)
    {
        var t = v1Base.TrimEnd('/');
        return t.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? t[..^3].TrimEnd('/')
            : t;
    }

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync($"{_v1Base}/models", ct).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
            {
                await MaybeResolveModelFromResponseAsync(res, ct).ConfigureAwait(false);
                return true;
            }
        }
        catch
        {
            // try health
        }

        try
        {
            using var res = await _http.GetAsync($"{_serverRoot}/health", ct).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Pick a concrete model id from <c>/v1/models</c> when the preferred alias is missing.</summary>
    public async Task<string?> ResolveModelAsync(CancellationToken ct)
    {
        try
        {
            using var res = await _http.GetAsync($"{_v1Base}/models", ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return null;
            await MaybeResolveModelFromResponseAsync(res, ct).ConfigureAwait(false);
            return _model;
        }
        catch
        {
            return null;
        }
    }

    private async Task MaybeResolveModelFromResponseAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (_modelResolved) return;
        try
        {
            await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return;

            string? first = null;
            var preferred = false;
            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idEl)) continue;
                var id = idEl.GetString();
                if (string.IsNullOrWhiteSpace(id)) continue;
                first ??= id;
                if (string.Equals(id, _model, StringComparison.OrdinalIgnoreCase)
                    || id.Contains("hymt", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("translate", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("murasaki", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("gemma", StringComparison.OrdinalIgnoreCase)
                    || id.Contains("orca", StringComparison.OrdinalIgnoreCase))
                {
                    _model = id;
                    preferred = true;
                    break;
                }
            }

            if (!preferred && first is not null)
                _model = first;
            _modelResolved = true;
        }
        catch
        {
            // Keep configured alias.
        }
    }

    /// <summary>POST chat completions with a host-supplied system prompt; returns stripped model text.</summary>
    public async Task<string> CompleteNumberedAsync(
        IReadOnlyList<string> lines,
        string systemPrompt,
        CancellationToken ct)
    {
        if (lines.Count == 0) return "";
        if (!_modelResolved)
            _ = await ResolveModelAsync(ct).ConfigureAwait(false);

        var numbered = string.Join("\n", lines.Select((t, i) => $"{i + 1}|{t}"));
        var body = new
        {
            model = _model,
            // Lower temp than 0.3 — subtitle batches invent names / essay tails less often.
            temperature = 0.15,
            top_p = 0.55,
            max_tokens = Math.Clamp(lines.Count * 96, 256, 2048),
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = numbered },
            },
        };

        using var res = await _http.PostAsJsonAsync($"{_v1Base}/chat/completions", body, ct).ConfigureAwait(false);
        var json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"MT HTTP {(int)res.StatusCode}: {json[..Math.Min(240, json.Length)]}");

        using var doc = JsonDocument.Parse(json);
        var content = doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "";
        return MtReasoningStripper.Strip(content);
    }

    public async Task<IReadOnlyList<string>> TranslateLinesAsync(
        IReadOnlyList<string> lines,
        string sourceLang,
        string targetLang,
        CancellationToken ct,
        string? systemPrompt = null)
    {
        if (lines.Count == 0) return [];
        var prompt = string.IsNullOrWhiteSpace(systemPrompt)
            ? $"Translate {sourceLang} to {targetLang}. Keep the same numbered lines (N|text). Output only translations."
            : systemPrompt;
        var raw = await CompleteNumberedAsync(lines, prompt, ct).ConfigureAwait(false);
        return NumberedMtResponseParser.ParseToList(raw, lines.Count);
    }

    public ValueTask DisposeAsync()
    {
        if (_ownsHttp)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }
}
