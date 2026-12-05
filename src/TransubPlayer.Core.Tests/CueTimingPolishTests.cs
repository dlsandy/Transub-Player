using TransubPlayer.Core.Timing;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class CueTimingPolishTests
{
    [Theory]
    [InlineData("auto", true)]
    [InlineData("on", true)]
    [InlineData("off", false)]
    [InlineData("none", false)]
    public void ShouldRun_RespectsMode(string mode, bool expected)
        => Assert.Equal(expected, TimingPolishOptions.ShouldRun(mode));

    [Fact]
    public void FilterSnapForAsr_ClampsExpandBackToOriginal()
    {
        var opts = AsrEdgeSnap.SnapClampOptions.ForProfile(soft: false);
        // Proposed bounds expand outside the cue; tighten-only clamps then drops as unchanged.
        var snap = AsrEdgeSnap.FilterSnapForAsr(
            new AsrEdgeSnap.SnapResult
            {
                Index = 0,
                Start = 1.0,
                End = 5.0,
                Changed = true,
                Reason = "energy_bounds",
            },
            cueStart: 1.5,
            cueEnd: 4.0,
            opts);
        Assert.False(snap.Changed);
        Assert.Equal(1.5, snap.Start);
        Assert.Equal(4.0, snap.End);
    }

    [Fact]
    public void FilterSnapForAsr_AllowsTighten()
    {
        var opts = AsrEdgeSnap.SnapClampOptions.ForProfile(soft: false);
        var snap = AsrEdgeSnap.FilterSnapForAsr(
            new AsrEdgeSnap.SnapResult
            {
                Index = 0,
                Start = 2.0,
                End = 3.5,
                Changed = true,
                Reason = "energy_bounds",
            },
            cueStart: 1.0,
            cueEnd: 5.0,
            opts);
        Assert.True(snap.Changed);
        Assert.Equal(2.0, snap.Start);
        Assert.Equal(3.5, snap.End);
        Assert.Equal("energy_tighten", snap.Reason);
    }

    [Fact]
    public void SelectCandidates_PicksSparseLongCues()
    {
        var cues = new List<TimingCue>
        {
            new() { Start = 0, End = 1.0, Text = "短い" },
            new() { Start = 2, End = 8.0, Text = "一二三四五" }, // low CPS, long
            new() { Start = 9, End = 10.5, Text = "これは普通の長さの対白ですよね本当に" },
        };
        var idx = AsrEdgeSnap.SelectCandidateIndexes(cues, soft: false, maxSnaps: 10);
        Assert.Contains(1, idx);
        Assert.DoesNotContain(0, idx);
    }

    [Fact]
    public void ListLegalCuts_FindsSentenceBoundary()
    {
        var cuts = AcousticSentenceSplit.ListLegalCuts("今日はいい天気です。そうですね、本当に。");
        Assert.NotEmpty(cuts);
        Assert.Contains(cuts, c => c.Kind == "sentence");
    }

    [Fact]
    public void ChoosePcmSplit_UsesDeepValleyNearCut()
    {
        var cue = new TimingCue
        {
            Start = 0,
            End = 8,
            Text = "今日はいい天気です。そうですね本当に長いです。",
        };
        var cuts = AcousticSentenceSplit.ListLegalCuts(cue.Text);
        Assert.NotEmpty(cuts);
        var prior = AcousticSentenceSplit.CutPriorSec(cue, cuts[0].Index, cue.Text.Length);
        var samples = new List<PcmEnergyAnalyzer.ValleySample>
        {
            new(prior * 1000.0, 0.8),
            new((prior + 1.0) * 1000.0, 0.2),
        };
        var plan = AcousticSentenceSplit.ChoosePcmSplit(cue, samples);
        Assert.NotNull(plan);
        Assert.InRange(plan!.Value.MidSec, cue.Start + 0.4, cue.End - 0.4);
    }

    [Fact]
    public void SnapsLookCatastrophic_DetectsMassSameStart()
    {
        var before = Enumerable.Range(0, 12)
            .Select(i => new TimingCue { Start = i * 2.0, End = i * 2.0 + 1.5, Text = "x" })
            .ToList();
        var after = Enumerable.Range(0, 12)
            .Select(_ => new TimingCue { Start = 0, End = 1.0, Text = "x" })
            .ToList();
        Assert.True(CueTimingGuards.SnapsLookCatastrophic(before, after, snapChanged: 12));
        Assert.False(CueTimingGuards.SnapsLookCatastrophic(before, before, snapChanged: 12));
    }

    [Fact]
    public void WordStampCollapse_DetectsTinySpread()
    {
        var stamps = new List<WordStamp>
        {
            new(1.0, 1.02, "あ"),
            new(1.02, 1.04, "い"),
            new(1.04, 1.06, "う"),
            new(1.06, 1.08, "え"),
            new(1.08, 1.10, "お"),
            new(1.10, 1.11, "か"),
            new(1.11, 1.12, "き"),
            new(1.12, 1.13, "く"),
            new(1.13, 1.14, "け"),
            new(1.14, 1.15, "こ"),
            new(1.15, 1.16, "さ"),
            new(1.16, 1.17, "し"),
        };
        Assert.True(WordStampCollapse.LooksCollapsed(stamps, islandSpanSec: 4.0, transcript: "あいうえおかきくけこさし"));
    }

    [Fact]
    public void PolishWindow_TightensPaddedSilence()
    {
        const int sr = 16000;
        // 6s buffer: silence, then 1s tone, then silence. Cue claims full 0–6s with sparse text.
        var pcm = new short[sr * 6];
        for (var i = sr * 2; i < sr * 3; i++)
            pcm[i] = (short)(i % 2 == 0 ? 12000 : -12000);

        var cues = new List<TimingCue>
        {
            new() { Start = 0, End = 6, Text = "一二三" },
        };
        var result = CueTimingPolish.PolishWindow(cues, pcm, new TimingPolishOptions
        {
            Mode = "on",
            SoftProfile = true, // larger MaxShift so onset at 2s is reachable from 0
            WindowStartSec = 0,
            WindowEndSec = 6,
            SampleRate = sr,
        });

        Assert.True(result.SnapCount > 0, result.Summary);
        Assert.Single(result.Cues);
        var c = result.Cues[0];
        Assert.True(c.Start >= 1.7, $"expected start tighten toward tone, got {c.Start}");
        Assert.True(c.End <= 3.5, $"expected end tighten toward tone, got {c.End}");
        Assert.True(c.End - c.Start < 6);
    }

    [Fact]
    public void WavPcm_RoundTripsMono16()
    {
        const int sr = 16000;
        var samples = new short[sr];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(i % 1000);

        var wav = BuildWav(samples, sr);
        Assert.True(WavPcm.TryParse(wav, out var parsed, out var rate));
        Assert.Equal(sr, rate);
        Assert.Equal(samples.Length, parsed.Length);
        Assert.Equal(samples[10], parsed[10]);
    }

    [Fact]
    public void WavPcm_AcceptsOversizedDataChunkHeader()
    {
        // mpv often writes a data-chunk size larger than the flushed payload.
        const int sr = 16000;
        var samples = new short[sr / 2]; // 0.5s
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(i % 500);

        var wav = BuildWav(samples, sr);
        // Inflate the data-chunk size field (offset after RIFF/WAVE/fmt).
        // Layout: 12 header + 8 fmt hdr + 16 fmt + 8 data hdr = 44; size at byte 40.
        var lied = (byte[])wav.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(lied.AsSpan(40), 50_000_000);
        Assert.True(WavPcm.TryParse(lied, out var parsed, out var rate));
        Assert.Equal(sr, rate);
        Assert.Equal(samples.Length, parsed.Length);
    }

    [Fact]
    public void ResolveMaxShiftSec_ExpandsForSparseLongCue()
    {
        var sparse = new TimingCue { Start = 0, End = 30, Text = "おやすみなさい" };
        var normal = new TimingCue { Start = 0, End = 2.5, Text = "普通の長さの対白です" };
        Assert.True(AsrEdgeSnap.ResolveMaxShiftSec(sparse, soft: false) > 2.0);
        Assert.Equal(1.4, AsrEdgeSnap.ResolveMaxShiftSec(normal, soft: false), 3);
    }

    private static byte[] BuildWav(short[] samples, int sampleRate)
    {
        var dataBytes = samples.Length * 2;
        var stream = new MemoryStream(44 + dataBytes);
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + dataBytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(sampleRate);
            w.Write(sampleRate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            w.Write(dataBytes);
            foreach (var s in samples)
                w.Write(s);
        }
        return stream.ToArray();
    }
}
