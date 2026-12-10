using TransubPlayer.Core.Asr;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class PartialAsrRestartTests
{
    [Fact]
    public void WindowInsideSeed_IsSkipped()
    {
        Assert.True(PartialAsrRestart.WindowAlreadyCovered(0, 12, seedCoveredThrough: 100, startFromSeconds: 100));
        Assert.True(PartialAsrRestart.WindowAlreadyCovered(10, 90, seedCoveredThrough: 100, startFromSeconds: 100));
    }

    [Fact]
    public void WindowCrossingSeed_IsRecognized()
    {
        Assert.False(PartialAsrRestart.WindowAlreadyCovered(98, 90, seedCoveredThrough: 100, startFromSeconds: 100));
    }

    [Fact]
    public void FreshJob_DoesNotSkip()
    {
        Assert.False(PartialAsrRestart.WindowAlreadyCovered(0, 12, seedCoveredThrough: 0, startFromSeconds: 0));
        Assert.False(PartialAsrRestart.WindowAlreadyCovered(0, 12, seedCoveredThrough: 40, startFromSeconds: 0));
    }

    [Fact]
    public void CueInsideSeed_IsDropped_CuePastPlayhead_IsKept()
    {
        Assert.False(PartialAsrRestart.KeepRecognizedCue(90, seedCoveredThrough: 100, startFromSeconds: 100));
        Assert.True(PartialAsrRestart.KeepRecognizedCue(104, seedCoveredThrough: 100, startFromSeconds: 100));
        Assert.True(PartialAsrRestart.KeepRecognizedCue(20, seedCoveredThrough: 0, startFromSeconds: 0));
    }
}
