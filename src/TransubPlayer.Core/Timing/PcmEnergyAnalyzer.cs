namespace TransubPlayer.Core.Timing;

/// <summary>16 kHz mono PCM energy helpers for cue edge snap and valley split.</summary>
public static class PcmEnergyAnalyzer
{
    public const int DefaultSampleRate = 16000;
    public const int DefaultHopMs = 20;
    public const double DefaultSilenceThrFactor = 0.42;

    public readonly record struct SpeechBounds(double SpeechStartSec, double SpeechEndSec, double Threshold);

    public readonly record struct ValleySample(double Ms, double Depth);

    public static double Rms(ReadOnlySpan<short> pcm, int from, int to)
    {
        var a = Math.Max(0, from);
        var b = Math.Min(pcm.Length, to);
        if (b <= a) return 0;
        double sum = 0;
        for (var i = a; i < b; i++)
        {
            var v = pcm[i] / 32768.0;
            sum += v * v;
        }
        return Math.Sqrt(sum / (b - a));
    }

    public static List<(int Index, double Rms)> FrameRmsSeries(
        ReadOnlySpan<short> pcm,
        int sampleRate = DefaultSampleRate,
        int hopMs = DefaultHopMs)
    {
        var hop = Math.Max(1, (int)Math.Round(hopMs / 1000.0 * sampleRate));
        var outList = new List<(int, double)>(Math.Max(4, pcm.Length / hop));
        for (var i = 0; i + hop <= pcm.Length; i += hop)
            outList.Add((i, Rms(pcm, i, i + hop)));
        return outList;
    }

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.ToArray();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    /// <summary>
    /// Find speech onset/offset inside the cue body (searchBodyOnly / tighten path).
    /// PCM buffer is assumed to start at <paramref name="windowStartSec"/>.
    /// </summary>
    public static SpeechBounds? FindSpeechBoundsInCue(
        ReadOnlySpan<short> pcm,
        double cueStartSec,
        double cueEndSec,
        double windowStartSec,
        int sampleRate = DefaultSampleRate,
        double silenceThrFactor = DefaultSilenceThrFactor)
    {
        if (pcm.Length < sampleRate * 0.05) return null;
        if (!(cueEndSec > cueStartSec)) return null;

        var series = FrameRmsSeries(pcm, sampleRate);
        if (series.Count < 4) return null;

        var bodyStart = SecToSample(cueStartSec - windowStartSec, sampleRate);
        var bodyEnd = SecToSample(cueEndSec - windowStartSec, sampleRate);
        bodyStart = Math.Clamp(bodyStart, 0, pcm.Length);
        bodyEnd = Math.Clamp(bodyEnd, bodyStart, pcm.Length);

        var bodyRms = new List<double>();
        foreach (var (i, rms) in series)
        {
            if (i >= bodyStart && i < bodyEnd)
                bodyRms.Add(rms);
        }
        if (bodyRms.Count == 0) return null;

        var bodyMed = Median(bodyRms);
        var thr = Math.Max(0.012, bodyMed * silenceThrFactor);

        var first = -1;
        var last = -1;
        foreach (var (i, rms) in series)
        {
            if (i < bodyStart || i >= bodyEnd) continue;
            if (rms >= thr)
            {
                if (first < 0) first = i;
                last = i;
            }
        }
        if (first < 0 || last < first) return null;

        var hop = Math.Max(1, (int)Math.Round(0.02 * sampleRate));
        var speechStart = windowStartSec + first / (double)sampleRate;
        var speechEnd = windowStartSec + (last + hop) / (double)sampleRate;
        return new SpeechBounds(speechStart, speechEnd, thr);
    }

    /// <summary>Body RMS for valley depth (quiet relative to speech body).</summary>
    public static double BodyRms(
        ReadOnlySpan<short> pcm,
        double cueStartSec,
        double cueEndSec,
        double windowStartSec,
        int sampleRate = DefaultSampleRate)
    {
        var a = SecToSample(cueStartSec - windowStartSec, sampleRate);
        var b = SecToSample(cueEndSec - windowStartSec, sampleRate);
        return Math.Max(1e-6, Rms(pcm, a, b));
    }

    /// <summary>
    /// Relative valley depth at absolute media time (1 = deep quiet, 0 = as loud as body).
    /// </summary>
    public static double ValleyDepthAt(
        ReadOnlySpan<short> pcm,
        double absSec,
        double cueStartSec,
        double cueEndSec,
        double windowStartSec,
        int sampleRate = DefaultSampleRate)
    {
        var center = SecToSample(absSec - windowStartSec, sampleRate);
        var half = (int)Math.Round(0.04 * sampleRate);
        var local = Rms(pcm, center - half, center + half);
        var body = BodyRms(pcm, cueStartSec, cueEndSec, windowStartSec, sampleRate);
        var ratio = local / body;
        return Math.Max(0, Math.Min(1, 1 - ratio));
    }

    /// <summary>Dense valley samples along the cue for sentence-split ranking.</summary>
    public static List<ValleySample> SampleValleysAlongCue(
        ReadOnlySpan<short> pcm,
        double cueStartSec,
        double cueEndSec,
        double windowStartSec,
        int sampleRate = DefaultSampleRate,
        int stepMs = 40)
    {
        var list = new List<ValleySample>();
        if (!(cueEndSec > cueStartSec + 0.2)) return list;
        var step = Math.Max(20, stepMs) / 1000.0;
        for (var t = cueStartSec + 0.15; t <= cueEndSec - 0.15; t += step)
        {
            var depth = ValleyDepthAt(pcm, t, cueStartSec, cueEndSec, windowStartSec, sampleRate);
            list.Add(new ValleySample(t * 1000.0, depth));
        }
        return list;
    }

    public static int SecToSample(double sec, int sampleRate)
        => (int)Math.Round(Math.Max(0, sec) * sampleRate);
}
