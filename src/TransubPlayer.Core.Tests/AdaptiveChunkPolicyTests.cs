using Xunit;

namespace TransubPlayer.Core.Tests;

public class AdaptiveChunkPolicyTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 0)]
    [InlineData(88, 0)]
    [InlineData(89, 0)]
    [InlineData(90, 0)]
    [InlineData(100, 0)]
    [InlineData(176, 88)]
    [InlineData(200, 88)]
    public void AlignRestartStart_SnapsToPreviousStep(double playhead, double expected)
    {
        Assert.Equal(expected, AdaptiveChunkPolicy.AlignRestartStart(playhead));
    }

    [Fact]
    public void WindowForIndex_ShortThenSteady()
    {
        Assert.Equal(30, AdaptiveChunkPolicy.WindowForIndex(0));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForIndex(1));
        Assert.Equal(90, AdaptiveChunkPolicy.WindowForIndex(9));
    }

    [Fact]
    public void ChunkStep_IsSteadyMinusOverlap()
    {
        Assert.Equal(88, AdaptiveChunkPolicy.ChunkStepSec);
    }
}
