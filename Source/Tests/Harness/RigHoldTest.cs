using System.Text.Json;
using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// Task 10b review: the rig's own wiring of the hold block, the shifted plan end, the held hashes and the scenario's
/// checkpoint ticks. HoldCheckTest holds the check's rules; these runs pin that Conclude feeds it the digests, events,
/// server lines and plan, and that the verdict carries the answer.
[TestFixture]
public class RigHoldTest
{
    private const string Pause6004 = "Offline: sent a pause for map 1 of faction 0 at tick 6004 (hold).";

    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture { DefaultDigestLine = false };
        f.Plays("a");
        f.Plays("b");
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private JsonElement Verdict()
    {
        var dir = Directory.GetDirectories(Path.Combine(f.Root, "runs")).Single(d => !d.EndsWith("-replay"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private sealed class SteadyStats : IProcessStats
    {
        public ProcessStat? Read(int pid) => new ProcessStat(1000, 2000, 1);
    }

    private static string Line(int t, int m1) => $"t={t} w=1:2 m0={t}:5 m1={m1}:7";

    /// Map 1 stands from the pause at 6,004 to 12,300 and runs again after it.
    private static int Held(int t) => t <= 6004 ? t : t < 12300 ? 6004 : 6004 + (t - 12300);

    private static int Stands(int t) => Math.Min(t, 6004);

    private static void WriteSha(string runDir, string role, int tick, params string[] lines)
    {
        var dir = RunLayout.HarnessDir(runDir, role);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"save-{tick}.sha"), string.Join("\n", lines) + "\n");
    }

    private static void WriteTrustedH2(string root)
    {
        var dir = Path.Combine(root, "runs", "20260101-000000-replay");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "verdict.json"),
            "{\"schema\":2,\"scenario\":\"replay-h2\",\"result\":\"pass\",\"build\":{\"mod\":\"abc1234\"}}");
    }

    private void OwnMaps(Func<ScenarioPlan, ScenarioPlan>? more = null) =>
        f.EditPlan = p => (more?.Invoke(p) ?? p) with
        {
            OwnMaps = new Dictionary<string, IReadOnlyList<int>> { ["a"] = [0], ["b"] = [1] },
        };

    private static PlanStep SpeedAt(int timer) =>
        new(new PlanCondition(ConditionKind.TimerAtLeast, timer), "speed", ["3", "1"]);

    /// B leaves at 6,000 (its digest breaks there, and `connecting` and `playing timer=11700` close the break) while A
    /// plays to `end`. The server lines go out when both play, with the end mark.
    private int RunAbsence(Func<int, int> m1, int end = 18000, int clock = 18000, string? pause = Pause6004,
        Action<string>? files = null, bool stops = false, TimeSpan endAfter = default, params string[] serverLines)
    {
        var start = f.Clock.UtcNow;
        f.When(() => f.BothPlay, () =>
        {
            files?.Invoke(f.RunDir);
            f.ServerClock = clock;
            f.Block = Recordings.CleanBlock;
            for (var t = 0; t <= end; t += 100) f.WriteDigest("a", Line(t, m1(t)));
            for (var t = 0; t <= 6000; t += 100) f.WriteDigest("b", Line(t, m1(t)));
            for (var t = 11700; t <= end; t += 100) f.WriteDigest("b", Line(t, m1(t)));
            f.Write("b", "connecting");
            f.Write("b", "playing timer=11700");
            if (stops) f.Write("a", "stop timer=11800 seconds=1.20 longevent=0");
            if (pause != null) f.Server!.Emit(pause, false);
            foreach (var l in serverLines) f.Server!.Emit(l, false);
            if (endAfter == default) MarkEnd(clock);
        });
        if (endAfter != default)
            f.When(() => f.BothPlay && f.Clock.UtcNow - start >= endAfter, () => MarkEnd(clock));
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
        return f.Run();
    }

    private void MarkEnd(int clock)
    {
        f.Write("a", $"mark name=end timer={clock}");
        f.Write("b", $"mark name=end timer={clock}");
    }

    [Test]
    public void Absence_WithItsPauseLine_GivesTheFigureAndTheHoldBlock()
    {
        OwnMaps();

        RunAbsence(Held);

        var hold = f.LastRig!.LastFacts!.Hold!;
        hold.Violations.Should().BeEmpty(f.Out.ToString());
        hold.Figures.Should().ContainSingle().Which.Should().Be(new HoldFigure("b", 1, 6000, 11700, 6004, 4));
        var block = Verdict().GetProperty("hold");
        block.GetProperty("figures").EnumerateArray().Single().GetProperty("pausedAt").GetInt32().Should().Be(6004);
        Verdict().GetProperty("result").GetString().Should().Be("pass");
    }

    private string LastRunDir() =>
        Directory.GetDirectories(Path.Combine(f.Root, "runs")).Single(d => !d.EndsWith("-replay"));

    [Test]
    public void SoloCyclesRun_WritesTheSoakHoursFileAndTheVerdictBlock()
    {
        OwnMaps(p => p with { Name = "solo-cycles" });

        f.Stats = new SteadyStats();
        var savedBytes = 3L << 20;
        RunAbsence(Held, stops: true, endAfter: TimeSpan.FromMinutes(3),
            files: dir =>
            {
                Directory.CreateDirectory(Path.Combine(dir, "server", "Saved"));
                Directory.CreateDirectory(Path.Combine(dir, "server", "history"));
                File.WriteAllBytes(Path.Combine(dir, "server", "Saved", "world.zip"), new byte[savedBytes]);
                File.WriteAllBytes(Path.Combine(dir, "server", "history", "log.txt"), new byte[2048]);
            },
            serverLines:
            [
                "Clock stopped at tick 100: waiting for HarnessB.",
                "Clock ran again at tick 100 after 2500 ms (waited for HarnessB; join point no).",
                "Timing: a server loop pass took 80 ms (passes over 50 ms since the last such line: 3).",
                "Timing: join point at tick 200 (autosave, issuer HarnessA): upload after 5 ms, world bytes 4194304, " +
                "write 7 ms (written)."
            ]);

        var text = File.ReadAllLines(Path.Combine(LastRunDir(), "soak-hours.txt"));
        text[0].Should().StartWith("hour");
        text.Should().Contain(l => l.StartsWith("0 "));
        var soak = Verdict().GetProperty("soakHours");
        var hour = soak.GetProperty("hours")[0];
        hour.GetProperty("hour").GetInt32().Should().Be(0);
        hour.GetProperty("clockStops").GetInt32().Should().Be(1);
        hour.GetProperty("stoppedSeconds").GetDouble().Should().Be(2.5);
        hour.GetProperty("slowPasses").GetInt32().Should().Be(3);
        hour.GetProperty("m1").GetProperty("count").GetInt32().Should().Be(1);
        // The rig stamps each L503 line with its read time (a line without it falls out of the table) and the sampler
        // gives the directory sizes of the hour's last sample.
        hour.GetProperty("worldMax").GetInt64().Should().Be(4194304);
        hour.GetProperty("worldJoinPoints").GetInt32().Should().Be(1);
        hour.GetProperty("saved").GetInt64().Should().Be(savedBytes);
        hour.GetProperty("history").GetInt64().Should().Be(2048);
        soak.GetProperty("growth").ValueKind.Should().Be(JsonValueKind.Array);
        f.LastRig!.LastFacts!.Soak.Should().NotBeNull();
    }

    [Test]
    public void OtherScenarios_WriteNoSoakHours()
    {
        OwnMaps();

        RunAbsence(Held);

        File.Exists(Path.Combine(LastRunDir(), "soak-hours.txt")).Should().BeFalse();
        Verdict().GetProperty("soakHours").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void Absence_GivesTheFeelBlockFromTheRunsStops()
    {
        OwnMaps();

        RunAbsence(Held, stops: true);

        var feel = f.LastRig!.LastFacts!.Feel;
        feel.Should().NotBeNull();
        feel!.M1.Should().ContainSingle().Which.Joiner.Should().Be("b");
        Verdict().GetProperty("feel").GetProperty("m1").GetArrayLength().Should().Be(1);
    }

    [Test]
    public void Absence_WithoutAPauseLine_FailsTheHoldCheck()
    {
        OwnMaps();

        RunAbsence(Stands, pause: null).Should().Be(ExitCodes.Fail);

        Verdict().GetProperty("reason").GetString().Should().Be("hold");
        Verdict().GetProperty("hold").GetProperty("violations").EnumerateArray().Single().GetString()
            .Should().Be("H1: map 1 had no pause between 6000 and 11700");
        Verdict().GetProperty("findings").EnumerateArray().Select(x => x.GetString())
            .Should().Contain("hold: H1: map 1 had no pause between 6000 and 11700");
    }

    [Test]
    public void APlanWithoutOwnMaps_HasNoHoldBlock()
    {
        RunAbsence(Stands, pause: null);

        f.LastRig!.LastFacts!.Hold.Should().BeNull();
        Verdict().GetProperty("hold").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void ReturnedMapThatStands_AfterAnAbsoluteSpeedStep_IsH3()
    {
        OwnMaps(p => p with { PlanB = p.PlanB with { Steps = [SpeedAt(12300)] } });

        RunAbsence(Stands);

        f.LastRig!.LastFacts!.Hold!.Violations.Should()
            .Equal("H3: map 1 did not run in the 1200 timers after the speed step at 12300");
    }

    [Test]
    public void SeedStart_MovesThePlanEndOfTheHoldCheck()
    {
        // The seed starts at 6,000, so the run ends at 24,000 and a speed step at 22,000 still has its window.
        f.WriteSeedStartingAt("plain", 6000);
        f.LoadedTick = 6000;
        OwnMaps(p => p with { PlanB = p.PlanB with { Steps = [SpeedAt(22000)] } });

        RunAbsence(Stands, end: 24000, clock: 24000);

        f.LastRig!.LastFacts!.Hold!.Violations.Should()
            .Equal("H3: map 1 did not run in the 1200 timers after the speed step at 22000");
    }

    private void HeldHashes() => OwnMaps(p => p with { HeldHashes = [new HeldHash("b", 1, 8000, 10000)] });

    private static readonly string[] Reloads =
    [
        "Join point started at tick 7000 by HarnessA.", "Join point started at tick 9000 by HarnessA.",
    ];

    [Test]
    public void HeldHashes_WithoutFiles_AreMissing()
    {
        HeldHashes();

        RunAbsence(Held, serverLines: Reloads).Should().Be(2, f.Out.ToString());

        Verdict().GetProperty("reason").GetString().Should().Contain("hold-missing");
        Verdict().GetProperty("hold").GetProperty("missing").GetArrayLength().Should().Be(1);
    }

    [Test]
    public void HeldHashes_ThatDiffer_AreH4()
    {
        HeldHashes();

        RunAbsence(Held, files: dir =>
        {
            WriteSha(dir, "b", 8000, "maps/1/map 11");
            WriteSha(dir, "b", 10000, "maps/1/map 22");
        }, serverLines: Reloads).Should().Be(ExitCodes.Fail, f.Out.ToString());

        Verdict().GetProperty("hold").GetProperty("violations").EnumerateArray().Single().GetString()
            .Should().Contain("H4").And.Contain("maps/1/map");
    }

    [Test]
    public void HeldHashes_ThatMatch_Pass()
    {
        HeldHashes();

        RunAbsence(Held, files: dir =>
        {
            WriteSha(dir, "b", 8000, "maps/1/map 11");
            WriteSha(dir, "b", 10000, "maps/1/map 11");
        }, serverLines: Reloads);

        f.LastRig!.LastFacts!.Hold!.Violations.Should().BeEmpty(f.Out.ToString());
        f.LastRig.LastFacts.Hold.Missing.Should().BeEmpty();
        // The plan has no speed step, so H3 says so in the block.
        f.LastRig.LastFacts.Hold.Skipped.Should().ContainSingle().Which.Should().StartWith("H3 skipped");
    }

    [Test]
    public void PlanCheckpointTicks_AreComparedWithoutTheCheckpointsOption()
    {
        f.DefaultDigestLine = true;
        f.EditPlan = p => p with { CheckpointTicks = [6000] };
        f.When(() => f.BothPlay, () =>
        {
            var dir = f.RunDir;
            WriteTrustedH2(f.Root);
            WriteSha(dir, "a", 6000, "world/grid 22");
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(2, f.Out.ToString());

        Verdict().GetProperty("reason").GetString().Should().Be("checkpoint-missing");
        var items = Verdict().GetProperty("checkpoints").GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("tick").GetInt32()).Should().Equal(6000);
        items[0].GetProperty("missing").GetString().Should().Be("b");
    }
}
