using TransubPlayer.Core.Asr;
using Xunit;

namespace TransubPlayer.Core.Tests;

public class VodAsrSessionCursorTests
{
    [Fact]
    public void Iterate_FirstWindowShort_ThenSteady()
    {
        var chunks = VodAsrSessionCursor.Iterate(duration: 400, startFromSeconds: 0).ToList();
        Assert.True(chunks.Count >= 3);
        Assert.Equal(0, chunks[0].WindowIndex);
        Assert.Equal(0, chunks[0].Start);
        Assert.Equal(AdaptiveChunkPolicy.FirstChunkSec, chunks[0].Length);
        Assert.Equal(double.NegativeInfinity, chunks[0].OverlapFloor);

        Assert.Equal(1, chunks[1].WindowIndex);
        Assert.Equal(AdaptiveChunkPolicy.SteadyChunkSec, chunks[1].Length);
        Assert.True(chunks[1].OverlapFloor > 0);
    }

    [Fact]
    public void Restart_UsesAlignRestartStart()
    {
        var aligned = AdaptiveChunkPolicy.AlignRestartStart(200);
        var session = new VodAsrSessionCursor(startFromSeconds: 200, duration: 900);
        Assert.Equal(aligned, session.Cursor);
        Assert.True(session.TryPeek(900, out var chunk));
        Assert.Equal(aligned, chunk.Start);
        Assert.Equal(AdaptiveChunkPolicy.FirstChunkSec, chunk.Length);
    }

    [Fact]
    public void LiveDurationGrowth_AllowsMoreWindows()
    {
        var session = new VodAsrSessionCursor(0, duration: 40);
        Assert.True(session.TryPeek(40, out var first));
        session.Commit(first);
        // After first 30s window, next would stall on duration 40 with overlap.
        // Grow duration so another steady window fits.
        Assert.True(session.TryPeek(200, out var second));
        Assert.Equal(1, second.WindowIndex);
        Assert.Equal(AdaptiveChunkPolicy.SteadyChunkSec, second.Length);
    }
}
