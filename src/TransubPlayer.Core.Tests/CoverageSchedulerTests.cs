using Xunit;

namespace TransubPlayer.Core.Tests;

public class CoverageSchedulerTests
{
    [Fact]
    public void Priority_PlayheadBeatsPrefetch()
    {
        var q = new AsrMtPriorityQueue();
        q.Enqueue(new CoverageWorkItem(CoverageJobKind.PlaylistPrefetch, @"C:\a.mp4", 0, DateTime.UtcNow));
        q.Enqueue(new CoverageWorkItem(CoverageJobKind.PlayheadNear, @"C:\a.mp4", 10, DateTime.UtcNow));
        Assert.True(q.TryDequeue(out var first));
        Assert.Equal(CoverageJobKind.PlayheadNear, first.Kind);
    }

    [Fact]
    public void Scheduler_RequestPlayheadClearsOlderSpeculative()
    {
        var s = new SubtitleCoverageScheduler();
        s.RequestSpeculativeAhead(@"C:\a.mp4", 100, 50, 600);
        s.RequestPlayheadRestart(@"C:\a.mp4", 200);
        Assert.True(s.TryTakeNext(out var item));
        Assert.Equal(CoverageJobKind.PlayheadNear, item.Kind);
        Assert.False(s.TryTakeNext(out _));
    }
}
