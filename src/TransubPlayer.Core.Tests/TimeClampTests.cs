using TransubPlayer.Core.Timing;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class TimeClampTests
{
    [Fact]
    public void Sec_SwapsInvertedBounds()
    {
        Assert.Equal(5, TimeClamp.Sec(5, 10, 0));
    }

    [Fact]
    public void EndSec_ShortSegment_DoesNotThrow()
    {
        // Repro: stamp already at seg end → start+0.05 exceeds hi by float dust.
        var start = 22.950000000000003;
        var hi = 23.0;
        var end = TimeClamp.EndSec(30, start, hi, minDur: 0.05);
        Assert.Equal(hi, end);
    }

    [Fact]
    public void EndSec_AtExactHi_DoesNotThrow()
    {
        var end = TimeClamp.EndSec(23.01, start: 23.0, hi: 23.0, minDur: 0.01);
        Assert.Equal(23.0, end);
    }
}
