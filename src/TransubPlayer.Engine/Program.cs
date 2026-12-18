using System.Text;
using TransubPlayer.Core;
using TransubPlayer.Engine.Runtime;

namespace TransubPlayer.Engine;

/// <summary>
/// Headless NDJSON engine host for Mac SwiftUI sidecar (osx-arm64) and local protocol tests.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
        => MainAsync(args).GetAwaiter().GetResult();

    private static async Task<int> MainAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;

        var session = new EngineHostSession();
        await using var runtime = new EngineRuntime(session, Emit);

        Emit(new EngineMessage
        {
            Op = "ready",
            ProtocolVersion = EngineProtocol.ProtocolVersion,
            Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "2.1.0",
        });

        if (args.Any(a => string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)))
        {
            Console.Error.WriteLine("TransubPlayer.Engine — NDJSON on stdin/stdout. See docs/player-engine-protocol.md");
            Console.Error.WriteLine("RIDs: win-x64; osx-arm64 (Mac ships Apple Silicon only).");
            Console.Error.WriteLine("Ops: ping open seek cancel shutdown download_model ensure_mt configure");
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
            return RunSelfTest(session);

        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            var msg = EngineProtocol.TryDeserialize(line);
            if (msg is null)
            {
                Emit(new EngineMessage { Op = "error", Message = "invalid_json" });
                continue;
            }

            foreach (var ev in runtime.Handle(msg))
            {
                Emit(ev);
                if (string.Equals(ev.Op, "status", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(ev.Text, "shutdown", StringComparison.OrdinalIgnoreCase))
                {
                    await runtime.DisposeAsync().ConfigureAwait(false);
                    return 0;
                }
            }
        }

        await runtime.DisposeAsync().ConfigureAwait(false);
        return 0;
    }

    private static int RunSelfTest(EngineHostSession session)
    {
        void Expect(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("self-test failed: " + name);
        }

        var open = session.Handle(new EngineMessage
        {
            Op = "open",
            Media = @"C:\media\demo.mp4",
            Translate = true,
            WatchStrategy = WatchStrategies.WatchAlong,
        });
        Expect(open.Any(e => e.Op == "status"), "open status");
        Expect(session.HasJob, "has job");
        Expect(session.TryTakeWork(out var work) && work.Kind == CoverageJobKind.PlayheadNear, "vod work");

        var live = new EngineHostSession();
        live.Handle(new EngineMessage { Op = "open", Media = "https://example/live.m3u8", Live = true });
        Expect(live.TryTakeWork(out var liveWork) && liveWork.Kind == CoverageJobKind.LiveRolling, "live work");

        var ping = session.Handle(new EngineMessage { Op = "ping" });
        Expect(ping.Count == 1 && ping[0].Op == "pong", "ping");

        session.Handle(new EngineMessage { Op = "shutdown" });
        Expect(!session.HasJob, "shutdown clears");

        Emit(new EngineMessage { Op = "status", Text = "self_test_ok" });
        Console.Error.WriteLine("Engine self-test OK");
        return 0;
    }

    private static void Emit(EngineMessage message)
    {
        Console.WriteLine(EngineProtocol.Serialize(message));
        Console.Out.Flush();
    }
}
