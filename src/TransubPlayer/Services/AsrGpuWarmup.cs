using System.Buffers.Binary;
using Whisper.net;

namespace TransubPlayer.Services;

/// <summary>
/// Vulkan ggml compiles compute pipelines on first use; a short throwaway decode
/// moves that cost off the first real subtitle window.
/// </summary>
internal static class AsrGpuWarmup
{
    private const int SampleRate = 16_000;
    private const int WarmupSeconds = 2;

    public static async Task RunAsync(
        WhisperProcessor processor,
        Action<string> log,
        Action<string>? status,
        string statusText,
        CancellationToken ct)
    {
        status?.Invoke(statusText);
        log("ASR GPU warm-up…");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await using var stream = new MemoryStream(BuildWarmupWav(WarmupSeconds));
            await foreach (var _ in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
            {
                // Discard — only need pipelines to compile.
            }

            log($"ASR GPU warm-up · {sw.ElapsedMilliseconds}ms");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log("ASR GPU warm-up skip · " + ex.Message);
        }
    }

    /// <summary>
    /// Minimal 16 kHz mono s16 LE WAV. Low-amplitude deterministic noise (not pure silence)
    /// so more ggml-vulkan pipelines compile than a zero buffer would.
    /// </summary>
    internal static byte[] BuildWarmupWav(int seconds, int sampleRate = SampleRate)
    {
        var nSamples = Math.Max(1, seconds) * sampleRate;
        var dataBytes = nSamples * 2;
        var bytes = new byte[44 + dataBytes];
        bytes[0] = (byte)'R';
        bytes[1] = (byte)'I';
        bytes[2] = (byte)'F';
        bytes[3] = (byte)'F';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 36 + dataBytes);
        bytes[8] = (byte)'W';
        bytes[9] = (byte)'A';
        bytes[10] = (byte)'V';
        bytes[11] = (byte)'E';
        bytes[12] = (byte)'f';
        bytes[13] = (byte)'m';
        bytes[14] = (byte)'t';
        bytes[15] = (byte)' ';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), sampleRate * 2); // byte rate
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), 2); // block align
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16); // bits
        bytes[36] = (byte)'d';
        bytes[37] = (byte)'a';
        bytes[38] = (byte)'t';
        bytes[39] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);

        // LCG noise ±~200 counts — enough energy for mel/encoder paths without sounding like speech.
        var state = 0xC0FFEEu;
        for (var i = 0; i < nSamples; i++)
        {
            state = state * 1664525u + 1013904223u;
            var sample = (short)((int)(state >> 16) % 401 - 200);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + i * 2), sample);
        }

        return bytes;
    }
}
