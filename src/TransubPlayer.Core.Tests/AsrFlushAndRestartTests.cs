using TransubPlayer.Core.Asr;
using TransubPlayer.Core.Mt;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class AsrFlushAndRestartTests
{
    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 10, true)]
    [InlineData(true, 0.2, false)]
    [InlineData(true, 0.75, true)]
    public void IncrementalFlush_FirstCueThenCoalesce(bool flushed, double since, bool expected)
    {
        Assert.Equal(expected, AsrIncrementalFlush.ShouldFlush(flushed, since));
    }

    [Theory]
    [InlineData(20, 0, true, true)]
    [InlineData(20, 12, true, false)]
    [InlineData(21, 12, true, true)]
    [InlineData(10, 0, true, false)]
    [InlineData(40, 0, false, false)]
    [InlineData(5, 100, true, false)]
    public void UserSeek_RestartsOnlyPastContinueWindow(
        double playhead, double frontier, bool allowed, bool expected)
    {
        Assert.Equal(expected, PlayheadAsrRestart.ShouldRestart(playhead, frontier, allowed));
    }

    [Theory]
    [InlineData(-4, 4)]
    [InlineData(0, 4)]
    [InlineData(15, 4)]
    [InlineData(15.1, 8)]
    [InlineData(60, 8)]
    public void MtBatch_ShrinksWhileCatchingUp(double gap, int expected)
    {
        Assert.Equal(expected, MtBatchPolicy.BatchSizeForGap(gap));
    }
}
