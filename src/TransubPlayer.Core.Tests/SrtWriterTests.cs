using TransubPlayer.Core.Asr;
using TransubPlayer.Core.Mt;
using TransubPlayer.Core.Preview;
using TransubPlayer.Core.Subtitles;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class SrtWriterTests
{
    [Fact]
    public void WriteSource_Atomic_ProducesValidSrt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "transub-srt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "a.srt");
        try
        {
            SrtWriter.WriteSource(path, [
                new SubtitleCue { Start = 1.5, End = 2.25, Text = "hello" },
            ], atomicReplace: true);
            var text = File.ReadAllText(path);
            Assert.Contains("00:00:01,500 --> 00:00:02,250", text);
            Assert.Contains("hello", text);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void PreviewArtifactFlusher_WritesTranslatedSet()
    {
        var root = Path.Combine(Path.GetTempPath(), "transub-flush-" + Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, "clip.mp4");
        try
        {
            PreviewArtifactFlusher.FlushAll(root, media, "en", [
                new SubtitleCue { Start = 0, End = 1, Text = "hi", Zh = "你好" },
            ]);
            Assert.True(File.Exists(PreviewLayout.SourceSrt(root, media)));
            Assert.True(File.Exists(PreviewLayout.TranslatedPreviewSrt(root, media, "en")));
            Assert.True(File.Exists(PreviewLayout.DualSrt(root, media)));
            var dual = File.ReadAllText(PreviewLayout.DualSrt(root, media));
            Assert.Contains("你好", dual);
            Assert.Contains("hi", dual);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Frontier_And_MtBatch()
    {
        var cues = new List<SubtitleCue>
        {
            new() { Start = 0, End = 1, Text = "a", Zh = "A" },
            new() { Start = 1, End = 2, Text = "b" },
            new() { Start = 2, End = 3, Text = "c" },
        };
        Assert.Equal(3, SubtitleFrontier.SourceCoveredThrough(cues, 0));
        // Contiguous prefix — stops at first missing Zh (cue "b").
        Assert.Equal(1, SubtitleFrontier.TranslatedCoveredThrough(cues));
        var pending = MtPendingBatch.TakeUntranslated(cues, 10);
        Assert.Equal(2, pending.Count);
        Assert.Equal("b", pending[0].Text); // oldest-first
        Assert.Equal("c", pending[1].Text);
    }

    [Theory]
    [InlineData("1|hello\n2|world", 2, "hello", "world")]
    [InlineData("1. alpha\n2) beta", 2, "alpha", "beta")]
    public void NumberedMtParser(string raw, int n, string a, string b)
    {
        var list = NumberedMtResponseParser.ParseToList(raw, n);
        Assert.Equal(a, list[0]);
        Assert.Equal(b, list[1]);
    }

    [Theory]
    [InlineData("ja", "ja")]
    [InlineData("Chinese", "zh")]
    [InlineData("auto", "auto")]
    public void WhisperLanguageCodes_Map(string input, string expected)
        => Assert.Equal(expected, WhisperLanguageCodes.MapToWhisper(input));

    [Fact]
    public void MtReasoningStripper_RemovesThinkBlocks()
    {
        var raw = "<think>secret</think>\n1|hello";
        Assert.Equal("1|hello", MtReasoningStripper.Strip(raw));
    }

    [Fact]
    public void OpenAiNumberedMtClient_NormalizesV1()
    {
        Assert.Equal("http://127.0.0.1:8080/v1", OpenAiNumberedMtClient.NormalizeV1BaseUrl("http://127.0.0.1:8080"));
        Assert.Equal("http://127.0.0.1:8080", OpenAiNumberedMtClient.ServerRootFromV1("http://127.0.0.1:8080/v1"));
        Assert.Equal("http://127.0.0.1:39281/v1", OpenAiNumberedMtClient.NormalizeV1BaseUrl(null));
        Assert.Equal("http://127.0.0.1:39281/v1", OpenAiNumberedMtClient.NormalizeV1BaseUrl(""));
    }
}
