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
            if (size < 0)
                break;

            // mpv / streaming writers often leave an oversized data-chunk size in the header
            // (larger than the bytes actually flushed). Clamp so we still read the PCM tail.
            var maxPayload = bytes.Length - (offset + 8);
            var payloadSize = size > maxPayload ? maxPayload : size;
            if (payloadSize < 0)
                break;
            var payload = bytes.Slice(offset + 8, payloadSize);

            if (id0 == (byte)'f' && id1 == (byte)'m' && id2 == (byte)'t' && id3 == (byte)' ')
            {
                if (payload.Length < 16) return false;
                var format = BinaryPrimitives.ReadInt16LittleEndian(payload);
                channels = BinaryPrimitives.ReadInt16LittleEndian(payload[2..]);
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(payload[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(payload[14..]);
                // 1 = PCM; 0xFFFE = WAVE_FORMAT_EXTENSIBLE (mpv sometimes writes this for s16).
                if (format != 1 && format != unchecked((short)0xFFFE)) return false;
                foundFmt = true;
            }
            else if (id0 == (byte)'d' && id1 == (byte)'a' && id2 == (byte)'t' && id3 == (byte)'a')
            {
                data = payload;
                foundData = true;
                // data is last useful chunk for our purposes; stop even if header size was wrong.
                break;
            }

            // Advance by the declared size when possible so odd-sized chunks stay aligned;
            // if the header lied about size, jump by what we actually consumed.
            var advance = size <= maxPayload ? size : payloadSize;
            offset += 8 + advance;
            if ((advance & 1) == 1) offset++;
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

    /// <summary>Short reason when <see cref="TryReadFile"/> fails (for engine logs).</summary>
    public static string DescribeReadFailure(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return "empty_path";
            if (!File.Exists(path)) return "missing";
            var len = new FileInfo(path).Length;
            if (len < 44) return $"too_small:{len}";
            var header = new byte[Math.Min(64, (int)len)];
            using (var fs = File.OpenRead(path))
            {
                var n = fs.Read(header, 0, header.Length);
                if (n < 44) return $"short_read:{n}";
            }

            if (header[0] != (byte)'R' || header[1] != (byte)'I' || header[2] != (byte)'F' || header[3] != (byte)'F')
                return "not_riff";
            if (header[8] != (byte)'W' || header[9] != (byte)'A' || header[10] != (byte)'V' || header[11] != (byte)'E')
                return "not_wave";
            if (!TryParse(File.ReadAllBytes(path), out _, out _))
                return $"parse_fail:{len}";
            return "ok";
        }
        catch (Exception ex)
        {
            return "io:" + ex.GetType().Name;
        }
    }
}
