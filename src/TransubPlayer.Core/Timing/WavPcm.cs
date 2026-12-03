using System.Buffers.Binary;

namespace TransubPlayer.Core.Timing;

/// <summary>Minimal PCM WAV reader for 16-bit mono timing polish (no external deps).</summary>
public static class WavPcm
{
    public static bool TryReadFile(string path, out short[] samples, out int sampleRate)
    {
        samples = Array.Empty<short>();
        sampleRate = 0;
        try
        {
            var bytes = File.ReadAllBytes(path);
            return TryParse(bytes, out samples, out sampleRate);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParse(ReadOnlySpan<byte> bytes, out short[] samples, out int sampleRate)
    {
        samples = Array.Empty<short>();
        sampleRate = 0;
        if (bytes.Length < 44) return false;
        if (bytes[0] != (byte)'R' || bytes[1] != (byte)'I' || bytes[2] != (byte)'F' || bytes[3] != (byte)'F')
            return false;
        if (bytes[8] != (byte)'W' || bytes[9] != (byte)'A' || bytes[10] != (byte)'V' || bytes[11] != (byte)'E')
            return false;

        var offset = 12;
        var channels = 0;
        var bits = 0;
        sampleRate = 0;
        ReadOnlySpan<byte> data = default;
        var foundFmt = false;
        var foundData = false;

        while (offset + 8 <= bytes.Length)
        {
            var id0 = bytes[offset];
            var id1 = bytes[offset + 1];
            var id2 = bytes[offset + 2];
            var id3 = bytes[offset + 3];
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes[(offset + 4)..]);
            if (size < 0 || offset + 8 + size > bytes.Length)
                break;
            var payload = bytes.Slice(offset + 8, size);

            if (id0 == (byte)'f' && id1 == (byte)'m' && id2 == (byte)'t' && id3 == (byte)' ')
            {
                if (payload.Length < 16) return false;
                var format = BinaryPrimitives.ReadInt16LittleEndian(payload);
                channels = BinaryPrimitives.ReadInt16LittleEndian(payload[2..]);
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(payload[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(payload[14..]);
                if (format != 1) return false; // PCM only
                foundFmt = true;
            }
            else if (id0 == (byte)'d' && id1 == (byte)'a' && id2 == (byte)'t' && id3 == (byte)'a')
            {
                data = payload;
                foundData = true;
            }

            offset += 8 + size;
            // Word-align chunks.
            if ((size & 1) == 1) offset++;
        }

        if (!foundFmt || !foundData || channels < 1 || bits != 16 || sampleRate < 8000)
            return false;

        var frameBytes = channels * 2;
        var frames = data.Length / frameBytes;
        if (frames < sampleRate / 20) return false; // &lt;50ms

        samples = new short[frames];
        for (var i = 0; i < frames; i++)
        {
            // Mono: take first channel; multi: average first two lightly via first channel only (ASR is mono).
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(i * frameBytes)..]);
        }
        return true;
    }
}
