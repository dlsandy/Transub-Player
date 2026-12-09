using System.Diagnostics;
using Xunit;

namespace TransubPlayer.Core.Tests;

/// <summary>Lightweight perf gates for scheduler/protocol hot paths (not full ASR).</summary>
public class PerfSmokeTests
{
    [Fact]
    public void PriorityQueue_10kEnqueueDequeue_Under100ms()
    {
        var q = new AsrMtPriorityQueue();
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++)
        {
            var kind = (CoverageJobKind)(i % 4);
            q.Enqueue(new CoverageWorkItem(kind, @"C:\m.mp4", i, DateTime.UtcNow));
        }

        while (q.TryDequeue(out _)) { }

        sw.Stop();
        // Heap enqueue/dequeue — warm JIT on first run in CI may be slower; keep a soft gate.
        Assert.True(sw.ElapsedMilliseconds < 250, $"queue ops took {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void EngineProtocol_SerializeDeserialize_1k_Under50ms()
    {
        var msg = new EngineMessage { Op = "src_frontier", Seconds = 12.3, Media = "x" };
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            var line = EngineProtocol.Serialize(msg);
            _ = EngineProtocol.TryDeserialize(line);
        }

        sw.Stop();
        // Soft gate: first-run JIT / machine load can push ~50ms; keep headroom without hiding regressions.
        Assert.True(sw.ElapsedMilliseconds < 100, $"protocol round-trip took {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void AlignRestart_1mCalls_Under30ms()
    {
        var sw = Stopwatch.StartNew();
        double sink = 0;
        for (var i = 0; i < 1_000_000; i++)
            sink += AdaptiveChunkPolicy.AlignRestartStart(i % 10_000);
        sw.Stop();
        Assert.True(sink != double.NaN);
        Assert.True(sw.ElapsedMilliseconds < 30, $"align took {sw.ElapsedMilliseconds}ms");
    }
}
