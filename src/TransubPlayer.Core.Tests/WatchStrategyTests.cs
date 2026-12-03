using Xunit;

namespace TransubPlayer.Core.Tests;

public class WatchStrategyTests
{
    [Fact]
    public void WatchAlong_AppliesPlayImmediate()
    {
        WatchStrategies.Apply(WatchStrategy.WatchAlong, out var play, out var wait, out var restart);
        Assert.True(play);
        Assert.False(wait);
        Assert.True(restart);
    }

    [Fact]
    public void WaitForTranslation_AppliesPause()
    {
        WatchStrategies.Apply(WatchStrategy.WaitForTranslation, out var play, out var wait, out var restart);
        Assert.False(play);
        Assert.True(wait);
        Assert.True(restart);
    }

    [Fact]
    public void FromLegacy_RoundTrips()
    {
        Assert.Equal(WatchStrategy.WaitForTranslation, WatchStrategies.FromLegacy(false, true));
        Assert.Equal(WatchStrategy.WatchAlong, WatchStrategies.FromLegacy(true, false));
    }
}
