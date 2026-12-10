using Xunit;

namespace TransubPlayer.Core.Tests;

public class AdaptiveChunkPolicyTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(10, 8)]
    [InlineData(88, 86)]
    [InlineData(100, 98)]
    [InlineData(176, 174)]
    [InlineData(200, 198)]
    public void AlignRestartStart_StepsBackOneOverlap(double playhead, double expected)
    {
        Assert.Equal(expected, AdaptiveChunkPolicy.AlignRestartStart(playhead));
    }

    [Theory]
    [InlineData(0, 0, 24)]
    [InlineData(6, 0, 24)]
    [InlineData(0, 5, 24)]
    [InlineData(0, 40, 30)]
    [InlineData(20, 0, 30)]
    [InlineData(50, 0, 30)]
    [InlineData(100, 90, 24)]
    [InlineData(120, 0, 90)]
    public void WindowForPlayhead_FollowsGap(double cursor, double playhead, double expected)
    {
        Assert.Equal(expected, AdaptiveChunkPolicy.WindowForPlayhead(cursor, playhead, windowIndex: 3));
    }

    [Fact]
    public void WindowForPlayhead_WithoutPlayhead_UsesIndexSchedule()
    {
        Assert.Equal(12, AdaptiveChunkPolicy.WindowForPlayhead(0, null, 0));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForPlayhead(0, null, 1));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForPlayhead(0, double.NaN, 4));
    }

    [Fact]
    public void WindowForIndex_ShortThenSteady()
    {
        Assert.Equal(12, AdaptiveChunkPolicy.WindowForIndex(0));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForIndex(1));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForIndex(9));
    }

    [Fact]
    public void ChunkStep_IsSteadyMinusOverlap()
    {
        Assert.Equal(88, AdaptiveChunkPolicy.ChunkStepSec);
    }
}
