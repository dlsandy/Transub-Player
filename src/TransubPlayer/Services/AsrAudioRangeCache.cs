using System.Buffers.Binary;
using System.Globalization;

namespace TransubPlayer.Services;

/// <summary>
/// Prefetches a longer PCM block once, then slices Whisper windows from it.
/// Avoids opening the playing media with a second libmpv demux on every short catch-up window.
/// </summary>
internal sealed class AsrAudioRangeCache : IDisposable
{
    /// <summary>Block length after the first (short) extract — one demux covers many Whisper windows.</summary>
    public const double PrefetchBlockSec = 90;

    private const int SampleRate = 16_000;
    private const int BytesPerSample = 2; // s16 mono
    private const int BytesPerSec = SampleRate * BytesPerSample;

    private string? _mediaKey;
    private string? _cacheWav;
    private double _cacheStart;
    private double _cacheEnd;
    private bool _hadExtract;
    private bool _disposed;

    public async Task<string> GetWindowWavAsync(
        string mediaPath,
        double startSec,
        double durationSec,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? httpHeaders = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (durationSec <= 0.05)
            throw new ArgumentOutOfRangeException(nameof(durationSec));

        if (!Covers(mediaPath, startSec, durationSec))
            await RefillAsync(mediaPath, startSec, durationSec, ct, httpHeaders).ConfigureAwait(false);

        return SliceToTemp(startSec, durationSec);
    }

    /// <summary>Drop the PCM block so the next window re-extracts from a new source path (e.g. sidecar).</summary>
    public void Invalidate()
    {
        if (_disposed) return;
        ClearCacheFile();
        _mediaKey = null;
        _hadExtract = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearCacheFile();
    }

    private bool Covers(string mediaPath, double startSec, double durationSec)
    {
        if (_cacheWav is null || !File.Exists(_cacheWav))
            return false;
        if (!string.Equals(_mediaKey, MediaKey(mediaPath), StringComparison.OrdinalIgnoreCase))
            return false;
        var end = startSec + durationSec;
        // Tiny slack for float / overlap alignment.
        return startSec >= _cacheStart - 0.02 && end <= _cacheEnd + 0.05;
    }

    private async Task RefillAsync(
        string mediaPath,
        double startSec,
        double durationSec,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? httpHeaders)
    {
        // First open window stays short so TTFF to the first cue is unchanged.
        // Later windows prefetch a steady-sized block so catch-up does not demux every few seconds.
        var block = _hadExtract
            ? Math.Max(durationSec, PrefetchBlockSec)
            : durationSec;

        ClearCacheFile();
        var wav = await AsrAudioExtract.ExtractWavAsync(
                mediaPath, startSec, block, ct, httpHeaders)
            .ConfigureAwait(false);

        var actualSec = MeasurePcmDurationSec(wav);
        _mediaKey = MediaKey(mediaPath);
        _cacheWav = wav;
        _cacheStart = startSec;
        _cacheEnd = startSec + Math.Max(0.05, actualSec);
        _hadExtract = true;
        PlayerLog.WriteEngine(
            $"ASR audio cache refill {startSec.ToString("0.###", CultureInfo.InvariantCulture)}s+" +
            $"{actualSec.ToString("0.###", CultureInfo.InvariantCulture)}s" +
            $" (asked {block.ToString("0.#", CultureInfo.InvariantCulture)}s)");
    }

    private string SliceToTemp(double startSec, double durationSec)
    {
        var cachePath = _cacheWav
            ?? throw new InvalidOperationException("asr audio cache empty");

        var relStart = Math.Max(0, startSec - _cacheStart);
        var avail = Math.Max(0, _cacheEnd - startSec);
        var take = Math.Min(durationSec, avail);
        if (take < 0.05)
            throw new InvalidOperationException("asr audio cache slice empty");

        var dataOffset = FindDataOffset(cachePath, out var dataBytes);
        var startByte = (long)Math.Round(relStart * BytesPerSec);
        startByte -= startByte % BytesPerSample;
        var wantBytes = (long)Math.Round(take * BytesPerSec);
        wantBytes -= wantBytes % BytesPerSample;
        if (wantBytes < BytesPerSample)
            wantBytes = BytesPerSample;

        if (startByte >= dataBytes)
            throw new InvalidOperationException("asr audio cache slice past eof");
        if (startByte + wantBytes > dataBytes)
            wantBytes = dataBytes - startByte;
        wantBytes -= wantBytes % BytesPerSample;

        var outPath = Path.Combine(
            Path.GetTempPath(),
            "transub-asr-slice-" + Guid.NewGuid().ToString("N") + ".wav");

        using (var src = File.OpenRead(cachePath))
        using (var dst = File.Create(outPath))
        {
            WritePcmWavHeader(dst, (int)wantBytes);
            src.Seek(dataOffset + startByte, SeekOrigin.Begin);
            CopyExact(src, dst, wantBytes);
        }

        return outPath;
    }

    private void ClearCacheFile()
    {
        var path = _cacheWav;
        _cacheWav = null;
        _cacheStart = 0;
        _cacheEnd = 0;
        AsrAudioExtract.TryDeleteTemp(path);
    }

    private static string MediaKey(string mediaPath) => Path.GetFullPath(mediaPath);

    private static double MeasurePcmDurationSec(string wavPath)
    {
        var dataOffset = FindDataOffset(wavPath, out var dataBytes);
        _ = dataOffset;
        return dataBytes / (double)BytesPerSec;
    }

    /// <summary>Locate PCM payload; tolerates non-44-byte headers from libmpv encode.</summary>
    private static long FindDataOffset(string wavPath, out long dataBytes)
    {
        using var fs = File.OpenRead(wavPath);
        if (fs.Length < 44)
            throw new InvalidOperationException("wav too small");

        Span<byte> hdr = stackalloc byte[12];
        fs.ReadExactly(hdr);
        if (hdr[0] != (byte)'R' || hdr[1] != (byte)'I' || hdr[2] != (byte)'F' || hdr[3] != (byte)'F')
            throw new InvalidOperationException("wav missing RIFF");

        // Walk chunks after RIFF/WAVE.
        fs.Seek(12, SeekOrigin.Begin);
        Span<byte> chunk = stackalloc byte[8];
        while (fs.Position + 8 <= fs.Length)
        {
            fs.ReadExactly(chunk);
            var size = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
            if (size < 0)
                break;
            if (chunk[0] == (byte)'d' && chunk[1] == (byte)'a' && chunk[2] == (byte)'t' && chunk[3] == (byte)'a')
            {
                dataBytes = Math.Min(size, fs.Length - fs.Position);
                return fs.Position;
            }

            var step = size + (size & 1); // word align
            if (fs.Position + step > fs.Length)
                break;
            fs.Seek(step, SeekOrigin.Current);
        }

        // Fallback: classic 44-byte PCM header.
        dataBytes = Math.Max(0, fs.Length - 44);
        return 44;
    }

    private static void WritePcmWavHeader(Stream dst, int dataBytes)
    {
        Span<byte> h = stackalloc byte[44];
        h.Clear();
        h[0] = (byte)'R'; h[1] = (byte)'I'; h[2] = (byte)'F'; h[3] = (byte)'F';
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], 36 + dataBytes);
        h[8] = (byte)'W'; h[9] = (byte)'A'; h[10] = (byte)'V'; h[11] = (byte)'E';
        h[12] = (byte)'f'; h[13] = (byte)'m'; h[14] = (byte)'t'; h[15] = (byte)' ';
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16); // PCM fmt size
        BinaryPrimitives.WriteInt16LittleEndian(h[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(h[22..], 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(h[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], BytesPerSec);
        BinaryPrimitives.WriteInt16LittleEndian(h[32..], BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(h[34..], 16);
        h[36] = (byte)'d'; h[37] = (byte)'a'; h[38] = (byte)'t'; h[39] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(h[40..], dataBytes);
        dst.Write(h);
    }

    private static void CopyExact(Stream src, Stream dst, long count)
    {
        var buf = new byte[64 * 1024];
        var left = count;
        while (left > 0)
        {
            var n = src.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (n <= 0)
                throw new EndOfStreamException("wav slice truncated");
            dst.Write(buf, 0, n);
            left -= n;
        }
    }
}
