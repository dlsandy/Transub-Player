using System.Buffers.Binary;
using System.Text;

namespace TransubPlayer.Services;

internal readonly record struct TenVadScanResult(double SpeechRatio, double SpeechSeconds, int VoiceFrames, int TotalFrames)
{
    /// <summary>Enough voiced frames to bother running Whisper on this window.</summary>
    public bool HasSpeech => SpeechSeconds >= 0.25 || SpeechRatio >= 0.02;
}

/// <summary>Scan a 16 kHz mono PCM WAV with TEN VAD (skip silent ASR windows).</summary>
internal static class TenVadScanner
{
    public static TenVadScanResult? TryScanWav(string wavPath, float threshold = TenVadNative.DefaultThreshold)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
            return null;

        using var session = TenVadNative.TryCreate(TenVadNative.DefaultHopSize, threshold);
        if (session is null)
            return null;

        if (!TryReadPcm16Mono16k(wavPath, out var samples) || samples.Length < session.HopSize)
            return null;

        var hop = session.HopSize;
        var voice = 0;
        var total = 0;
        for (var i = 0; i + hop <= samples.Length; i += hop)
        {
            if (!session.TryProcess(samples, i, out _, out var isVoice))
                break;
            total++;
            if (isVoice)
                voice++;
        }

        if (total <= 0)
            return null;

        var speechSec = voice * (hop / (double)TenVadNative.SampleRate);
        var ratio = voice / (double)total;
        return new TenVadScanResult(ratio, speechSec, voice, total);
    }

    /// <summary>Minimal WAV reader for mpv <c>ao=pcm</c> 16-bit mono 16 kHz dumps.</summary>
    internal static bool TryReadPcm16Mono16k(string path, out short[] samples)
    {
        samples = [];
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 44)
                return false;

            Span<byte> hdr = stackalloc byte[12];
            if (fs.Read(hdr) != 12)
                return false;
            if (Encoding.ASCII.GetString(hdr[..4]) != "RIFF" || Encoding.ASCII.GetString(hdr[8..12]) != "WAVE")
                return false;

            ushort audioFormat = 0;
            ushort channels = 0;
            uint sampleRate = 0;
            ushort bitsPerSample = 0;
            long dataOffset = -1;
            int dataSize = 0;
            Span<byte> chunkHdr = stackalloc byte[8];
            Span<byte> fmt = stackalloc byte[16];

            while (fs.Position + 8 <= fs.Length)
            {
                if (fs.Read(chunkHdr) != 8)
                    break;
                var id = Encoding.ASCII.GetString(chunkHdr[..4]);
                var size = BinaryPrimitives.ReadInt32LittleEndian(chunkHdr[4..]);
                if (size < 0 || fs.Position + size > fs.Length)
                    break;

                if (id == "fmt " && size >= 16)
                {
                    if (fs.Read(fmt) != 16)
                        return false;
                    audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                    sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
                    bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                    var skip = size - 16;
                    if (skip > 0)
                        fs.Seek(skip, SeekOrigin.Current);
                }
                else if (id == "data")
                {
                    dataOffset = fs.Position;
                    dataSize = size;
                    break;
                }
                else
                {
                    fs.Seek(size, SeekOrigin.Current);
                }
            }

            if (dataOffset < 0 || dataSize < 2)
                return false;
            if (audioFormat != 1 || channels != 1 || sampleRate != TenVadNative.SampleRate || bitsPerSample != 16)
                return false;

            var count = dataSize / 2;
            if (count <= 0)
                return false;

            samples = new short[count];
            fs.Seek(dataOffset, SeekOrigin.Begin);
            var bytes = MemoryMarshalAsBytes(samples);
            var read = fs.Read(bytes);
            if (read < 2)
            {
                samples = [];
                return false;
            }

            if (read < bytes.Length)
                samples = samples.AsSpan(0, read / 2).ToArray();
            return samples.Length > 0;
        }
        catch
        {
            samples = [];
            return false;
        }
    }

    private static Span<byte> MemoryMarshalAsBytes(short[] samples)
        => System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan());
}
