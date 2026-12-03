using Xunit;

namespace TransubPlayer.Core.Tests;

public class EngineProtocolTests
{
    [Fact]
    public void RoundTrip_OpenMessage()
    {
        var msg = new EngineMessage
        {
            Op = "open",
            Media = @"D:\films\x.mkv",
            Live = false,
            Translate = true,
            WatchStrategy = WatchStrategies.WatchAlong,
            StartFrom = 12.5,
        };
        var line = EngineProtocol.Serialize(msg);
        var back = EngineProtocol.TryDeserialize(line);
        Assert.NotNull(back);
        Assert.Equal("open", back!.Op);
        Assert.Equal(msg.Media, back.Media);
        Assert.Equal(12.5, back.StartFrom);
        Assert.True(back.Translate);
    }

    [Fact]
    public void HostSession_OpenSeekShutdown()
    {
        var session = new EngineHostSession();
        var opened = session.Handle(new EngineMessage { Op = "open", Media = "m.mp4" });
        Assert.Contains(opened, e => e.Op == "status");
        Assert.True(session.HasJob);

        session.Handle(new EngineMessage { Op = "seek", Position = 42 });
        session.Handle(new EngineMessage { Op = "shutdown" });
        Assert.False(session.HasJob);
    }

    [Fact]
    public void HostSession_RejectsOpenWithoutMedia()
    {
        var session = new EngineHostSession();
        var r = session.Handle(new EngineMessage { Op = "open" });
        Assert.Contains(r, e => e.Op == "error");
    }
}
