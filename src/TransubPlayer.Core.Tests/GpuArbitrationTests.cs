using Xunit;

namespace TransubPlayer.Core.Tests;

public class GpuArbitrationTests
{
    [Fact]
    public void AsrEpoch_DemotesTranslate()
    {
        var arb = new GpuArbitration();
        Assert.False(arb.TranslateShouldRunOnCpu);
        using (arb.BeginAsrEpoch())
        {
            Assert.True(arb.TranslateShouldRunOnCpu);
            Assert.Equal(1, arb.AsrEpoch);
        }

        Assert.False(arb.TranslateShouldRunOnCpu);
        Assert.Equal(0, arb.AsrEpoch);
    }

    [Fact]
    public void NestedEpochs_ReleaseInOrder()
    {
        var arb = new GpuArbitration();
        var a = arb.BeginAsrEpoch();
        var b = arb.BeginLanExclusive();
        Assert.True(arb.TranslateShouldRunOnCpu);
        a.Dispose();
        Assert.True(arb.TranslateShouldRunOnCpu);
        b.Dispose();
        Assert.False(arb.TranslateShouldRunOnCpu);
    }
}
