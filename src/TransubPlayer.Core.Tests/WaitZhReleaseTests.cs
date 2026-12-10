using Xunit;

namespace TransubPlayer.Core.Tests;

public class WaitZhReleaseTests
{
    [Fact]
    public void FirstBatch_IsNearZero()
    {
        Assert.Equal(0.05, WaitZhRelease.TargetSeconds(0));
    }

    [Fact]
    public void LongBuffer_IsCappedToFirstPlayWindow()
    {
        var cap = WaitZhRelease.FirstPlayCapSec;
        Assert.Equal(cap, WaitZhRelease.TargetSeconds(1));
        Assert.Equal(cap, WaitZhRelease.TargetSeconds(5));
        Assert.True(cap <= AdaptiveChunkPolicy.FirstChunkSec + 3.01);
    }

    [Fact]
    public void HalfMinute_StillCapped()
    {
        Assert.Equal(WaitZhRelease.FirstPlayCapSec, WaitZhRelease.TargetSeconds(0.5));
    }

    [Fact]
    public void MidfileResume_RequiresPlayhead()
    {
        Assert.Equal(200, WaitZhRelease.TargetSeconds(0, playheadSeconds: 200));
        Assert.Equal(200, WaitZhRelease.TargetSeconds(1, playheadSeconds: 200));
    }
}
