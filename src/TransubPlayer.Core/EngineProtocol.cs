using System.Text.Json;
using System.Text.Json.Serialization;

namespace TransubPlayer.Core;

/// <summary>NDJSON wire format for TransubPlayer.Engine (see docs/player-engine-protocol.md).</summary>
public static class EngineProtocol
{
    public const int ProtocolVersion = 1;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Serialize(EngineMessage message)
        => JsonSerializer.Serialize(message, JsonOptions);

    public static EngineMessage? TryDeserialize(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        try
        {
            return JsonSerializer.Deserialize<EngineMessage>(line, JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}

public sealed class EngineMessage
{
    public string Op { get; set; } = "";
    public int? ProtocolVersion { get; set; }
    public string? Media { get; set; }
    public string? Src { get; set; }
    public string? Tgt { get; set; }
    public string? Profile { get; set; }
    public bool? Translate { get; set; }
    /// <summary>When false, Engine probes URL only — never spawn managed llama / emit need_model mt.</summary>
    public bool? ManagedMt { get; set; }
    /// <summary>Managed MT GGUF id (e.g. translategemma-4b-q4 / murasaki-4b-iq4xs).</summary>
    public string? TranslateModelId { get; set; }
    public double? StartFrom { get; set; }
    public double? Position { get; set; }
    public double? Seconds { get; set; }
    public bool? Live { get; set; }
    public string? WatchStrategy { get; set; }
    public string? Kind { get; set; }
    public string? Id { get; set; }
    public string? Reason { get; set; }
    public string? Text { get; set; }
    public string? Message { get; set; }
    public string? Version { get; set; }
    /// <summary>Optional path payload (e.g. source.srt / display.srt).</summary>
    public string? Path { get; set; }
    /// <summary>llama-server base URL for MT (default managed http://127.0.0.1:39281/v1).</summary>
    public string? LlmBaseUrl { get; set; }
    public string? DataRoot { get; set; }
    public double? Duration { get; set; }
}
