using Xunit;

namespace TransubPlayer.Core.Tests;

public class PreviewLayoutTests
{
    [Fact]
    public void HashName_IsSha1Prefix12_UpperHex()
    {
        var h = PreviewLayout.HashName(@"C:\Videos\Demo.mkv");
        Assert.Equal(12, h.Length);
        Assert.Matches("^[0-9A-F]{12}$", h);
        Assert.Equal(h, PreviewLayout.HashName(@"c:\videos\demo.mkv"));
    }

    [Theory]
    [InlineData("http://example.com/a.mp4", "stream")]
    [InlineData("av://gdigrab:desktop", "stream")]
    [InlineData("/Movies/Show.S01E01.mkv", "Show.S01E01")]
    [InlineData("", "media")]
    public void Stem_PortableRules(string media, string expected)
        => Assert.Equal(expected, PreviewLayout.Stem(media));

    [Fact]
    public void Paths_UseDataRootPreviewHashLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "transub-preview-layout-test");
        var media = Path.Combine(root, "clip.mp4");
        var hash = PreviewLayout.HashName(media);
        Assert.Equal(Path.Combine(root, "preview", hash), PreviewLayout.OutDir(root, media));
        Assert.Equal(Path.Combine(root, "preview", hash, "clip.srt"), PreviewLayout.SourceSrt(root, media));
        Assert.Equal(
            Path.Combine(root, "preview", hash, "clip.zh.preview.srt"),
            PreviewLayout.ZhPreviewSrt(root, media));
        Assert.Equal(
            Path.Combine(root, "preview", hash, "clip.en.preview.srt"),
            PreviewLayout.TranslatedPreviewSrt(root, media, "en"));
        Assert.Equal(
            Path.Combine(root, "preview", hash, "clip.zh-Hant.preview.srt"),
            PreviewLayout.TranslatedPreviewSrt(root, media, "zh-Hant"));
        Assert.Equal(
            Path.Combine(root, "preview", hash, "clip.dual.preview.srt"),
            PreviewLayout.DualSrt(root, media));
    }

    [Fact]
    public void DualSibling_FromTranslatedAndSource()
    {
        var zh = @"/tmp/preview/abc/clip.zh.preview.srt";
        Assert.Equal(@"/tmp/preview/abc/clip.dual.preview.srt", PreviewLayout.DualSiblingOfTranslated(zh));
        var en = @"/tmp/preview/abc/clip.en.preview.srt";
        Assert.Equal(@"/tmp/preview/abc/clip.dual.preview.srt", PreviewLayout.DualSiblingOfTranslated(en));
        var src = @"/tmp/preview/abc/clip.srt";
        Assert.Equal(@"/tmp/preview/abc/clip.dual.preview.srt", PreviewLayout.DualSiblingOfSource(src));
    }

    [Fact]
    public void HasReadyAsr_RequiresMarkerAndNonTrivialSource()
    {
        var root = Path.Combine(Path.GetTempPath(), "transub-asr-ready-" + Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, "a.mp4");
        try
        {
            Assert.False(PreviewLayout.HasReadyAsr(root, media));
            Directory.CreateDirectory(PreviewLayout.OutDir(root, media));
            File.WriteAllText(PreviewLayout.SourceSrt(root, media), new string('x', 40));
            Assert.False(PreviewLayout.HasReadyAsr(root, media));
            PreviewLayout.MarkAsrDone(root, media);
            Assert.True(PreviewLayout.HasReadyAsr(root, media));
            PreviewLayout.InvalidatePreviewOutputs(root, media);
            Assert.False(PreviewLayout.HasReadyAsr(root, media));
            Assert.False(File.Exists(PreviewLayout.SourceSrt(root, media)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* ignore */ }
        }
    }
}

public class TranslateTargetCodesTests
{
    [Theory]
    [InlineData(null, "zh")]
    [InlineData("", "zh")]
    [InlineData("EN", "en")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("japanese", "ja")]
    [InlineData("pt", "pt-BR")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("portuguese", "pt-BR")]
    [InlineData("ru", "ru")]
    [InlineData("Russian", "ru")]
    public void Normalize_Canonical(string? raw, string expected)
        => Assert.Equal(expected, TranslateTargetCodes.Normalize(raw));

    [Theory]
    [InlineData("zh", "zh")]
    [InlineData("zh-Hant", "zh-Hant")]
    [InlineData("en", "en")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("ru", "ru")]
    public void FileSuffix_MatchesNormalize(string target, string suffix)
        => Assert.Equal(suffix, TranslateTargetCodes.FileSuffix(target));
}

public class MtDirectionTests
{
    [Theory]
    [InlineData("zh", "zh-Hant", true)]  // 简→繁 must run
    [InlineData("auto", "zh", true)]
    [InlineData("ja", "zh", true)]
    [InlineData("ja", "en", true)]
    [InlineData("en", "pt-BR", true)]
    [InlineData("zh", "zh", false)]
    [InlineData("ja", "ja", false)]
    [InlineData("en", "en", false)]
    [InlineData(null, "zh", false)]
    [InlineData("ja", null, false)]
    [InlineData("", "zh", false)]
    public void NeedsTranslation_Cases(string? source, string? target, bool expected)
        => Assert.Equal(expected, MtDirection.NeedsTranslation(source, target));
}
