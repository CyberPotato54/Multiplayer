using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests;

/// Recorded inputs of the verdict tests (Task 11): syncstats blocks, instance events and run facts.
public static class Recordings
{
    public const string AtlasError =
        "Could not execute post-long-event action. Exception: System.NullReferenceException: Object reference not set";

    public const string AtlasKey = "00000000000000a1";

    public static readonly DateTime EventTime = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    public static readonly KnownErrors Known = KnownErrors.Parse(
        @"batch | atlas | ^Could not execute post-long-event action\. Exception: System\.NullReferenceException" + "\n" +
        @"server | SendRaw | ^SendRaw\(\) called with invalid connection state \(.*\): Disconnected$");

    public static readonly string CleanBlock = Block(17970, 1, [Seg(60, 17970, 598, 596, "open")]);

    public static readonly string RejoinBlock = Block(17970, 1,
        [Seg(60, 5970, 199, 198, "forget"), Seg(6090, 17970, 396, 395, "open")]);

    public static readonly string[] RestartBlocks =
    [
        Block(8970, 1, [Seg(60, 8970, 298, 297, "open")]),
        Block(17970, 1, [Seg(9030, 17970, 297, 296, "open")])
    ];

    public static string Seg(int first, int last, int expected, int compared, string closed,
        string player = "HarnessB", string reference = "HarnessA") =>
        $"syncstats segment player={player} reference={reference} first={first} last={last} expected={expected} " +
        $"compared={compared} dropped={expected - compared} closed={closed}";

    /// A block for the pair HarnessA (reference) and HarnessB with the given segment lines of B.
    public static string Block(int lastReference, int changes, string[] segments, bool diverged = false, int at = -1,
        string reference = "HarnessA")
    {
        int expected = 0, compared = 0, last = -1;
        foreach (var s in segments)
        {
            var f = Fields(s);
            expected += int.Parse(f["expected"]);
            compared += int.Parse(f["compared"]);
            last = Math.Max(last, int.Parse(f["last"]));
        }

        var lines = new List<string>
        {
            $"syncstats monitor mode=Report reference={reference} lastReferenceTick={lastReference} changes={changes}",
            "syncstats player=HarnessA reference=true expected=0 compared=0 dropped=0 last=-1 diverged=false at=-1",
            $"syncstats player=HarnessB reference=false expected={expected} compared={compared} " +
            $"dropped={expected - compared} last={last} diverged={(diverged ? "true" : "false")} at={at}"
        };
        lines.AddRange(segments);
        lines.Add($"syncstats end players=2 segments={segments.Length}");
        return string.Join("\n", lines);
    }

    private static Dictionary<string, string> Fields(string line)
    {
        var d = new Dictionary<string, string>();
        foreach (var t in line.Split(' '))
        {
            var eq = t.IndexOf('=');
            if (eq > 0) d[t[..eq]] = t[(eq + 1)..];
        }
        return d;
    }

    public static SyncStatsPoll Poll(int epoch, int tick, string block) =>
        SyncStatsParser.Parse(epoch, tick, block.Split('\n'));

    public static InstanceFacts Instance(string role, LaunchMode mode, params string[] events)
    {
        var list = new List<HarnessEvent>();
        foreach (var text in events)
        {
            if (!EventLine.TryParse(EventTime.ToString(EventLine.TimeFormat) + " " + text, out var e))
                throw new ArgumentException("not an event: " + text);
            list.Add(e);
        }
        return new InstanceFacts(role, mode, list);
    }

    public static RunFacts Facts(string scenario = "pair-run", StandaloneDesyncCheck mode = StandaloneDesyncCheck.Report,
        int startTick = 0, RigEnd end = RigEnd.ReachedEnd, string? endDetail = null, int? epochs = null,
        IReadOnlyList<string>? players = null, IReadOnlyList<SyncStatsPoll>? polls = null,
        IReadOnlyList<RunEvent>? events = null, IReadOnlyList<InstanceFacts>? instances = null,
        IReadOnlyList<string>? serverErrors = null, IReadOnlyList<string>? serverLines = null,
        DigestFacts? digest = null)
    {
        polls ??= [];
        var epochCount = epochs ?? (polls.Count == 0 ? 1 : polls.Max(p => p.Epoch));
        return new RunFacts(scenario, mode, startTick, end, endDetail, epochCount, players ?? [], polls, events ?? [],
            instances ?? [], serverErrors ?? [], serverLines ?? [], digest);
    }

    /// Digest facts for a verdict test: both sides on by default, 600-tick sampling, no difference.
    public static DigestFacts Digest(int level0Ticks = 17950, DigestDiff? firstDiff = null, bool onA = true,
        bool onB = true, int sampleA = 600, int sampleB = 600) =>
        new(onA, onB, sampleA, sampleB,
            new DigestSummary(level0Ticks, level0Ticks / 600, level0Ticks, level0Ticks, 0, 0, 0, firstDiff));

    public static string[] CleanEvents(params string[] extra) =>
        new[] { "boot version=0.11.5 mode=batch", "playing timer=0", $"error key={AtlasKey} text={AtlasError}" }
            .Concat(extra).Append("mark name=end timer=18000").ToArray();

    public static RunFacts CleanPairRun() => Facts(
        epochs: 1,
        players: ["HarnessA", "HarnessB"],
        polls: [Poll(1, 18000, CleanBlock)],
        events: [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB")],
        instances:
        [
            Instance("a", LaunchMode.Batch, CleanEvents()),
            Instance("b", LaunchMode.Batch, CleanEvents())
        ]);
}
