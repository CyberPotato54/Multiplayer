using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class RigRestartTest
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture();
        startedAt = new Dictionary<string, List<DateTime>> { ["a"] = new(), ["b"] = new() };
        exitedAt = new Dictionary<string, List<DateTime>> { ["a"] = new(), ["b"] = new() };
        f.Plays("a");
        f.Plays("b");
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private void BothMarkEnd(int tick)
    {
        f.Write("a", $"mark name=end timer={tick}");
        f.Write("b", $"mark name=end timer={tick}");
    }

    private List<string> PlayingLines(string role) =>
        f.Out.ToString().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Contains($"] {role} playing at tick "))
            .Select(l => l[(l.IndexOf("] ", StringComparison.Ordinal) + 2)..]).ToList();

    private static RunRequest Request(string scenario) => new(scenario, "plain", 18000, 3,
        StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false);

    private void RestartSetup(Dictionary<string, bool> second)
    {
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.LoadedTick = 9000;
            f.Block = Recordings.RestartBlocks[0];
            f.Write("a", "mark name=restart timer=9000");
            f.Write("b", "mark name=restart timer=9000");
        });
        f.When(() => f.ServerStarts == 2, () => f.Block = Recordings.RestartBlocks[1]);
        f.When(() => second["a"] && second["b"], () =>
        {
            f.ServerClock = 18000;
            BothMarkEnd(18000);
        });
    }

    [Test]
    public void Rejoin_RestartsBWithPlan2_AndIgnoresItsOldEvents()
    {
        var code = RunRejoin(Recordings.RejoinBlock);

        code.Should().Be(0, f.Out.ToString());
        f.Starts("b").Should().Be(2);
        var harnessDir = RunLayout.HarnessDir(f.RunDir, "b");
        var plan2 = Path.Combine(harnessDir, "plan-2.txt");
        var bStarts = f.Runner.Starts.Where(s => s.Args.Contains("-username=HarnessB")).ToList();
        bStarts[1].Args.Should().Contain("-mpharness=" + plan2).And.Contain("-connect=127.0.0.1:30512");
        PlanParser.Parse(File.ReadAllText(plan2)).Steps.Should().Contain(s =>
            s.Verb == "mark" && s.Args.SequenceEqual(new[] { "end" }) &&
            s.Condition.Kind == ConditionKind.TimerAtLeast && s.Condition.Number == 18000);
        PlayingLines("b").Should().Equal("b playing at tick 0 (join)", "b playing at tick 6100 (rejoin)",
            "b playing at tick 12100 (connect)");
        Verdict().GetProperty("result").GetString().Should().Be("pass");
    }

    // B rejoins at 6100 and both roles end at 18000 without B's restart: B's span after the rejoin runs to the end
    // clock, so the missing comparison after the rejoin is a coverage finding.
    [Test]
    public void Rejoin_WithoutAComparisonAfterIt_IsACoverageFinding()
    {
        var rejoined = false;
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            f.Write("b", "step n=2 verb=rejoin ok=true");
            f.Next(() =>
            {
                f.Write("b", "playing timer=6100");
                rejoined = true;
            });
        });
        f.When(() => rejoined, () =>
        {
            f.Block = Recordings.Block(17970, 1, [Recordings.Seg(60, 5970, 199, 198, "forget")]);
            f.ServerClock = 18000;
            BothMarkEnd(18000);
        });

        f.Run(Request("rejoin"));

        var coverage = Verdict().GetProperty("coverage").EnumerateArray().Select(e => e.GetString()).ToList();
        coverage.Should().Contain("no comparison of HarnessB after rejoin at tick 6100 (epoch 1)", f.Out.ToString());
    }

    private int RunRejoin(string block)
    {
        var rejoined = false;
        DateTime? restartedAt = null;
        var bootWritten = false;
        var playedAgain = false;

        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            f.Write("b", "step n=2 verb=rejoin ok=true");
            f.Next(() =>
            {
                f.Write("b", "playing timer=6100");
                rejoined = true;
            });
        });
        f.When(() => rejoined, () =>
        {
            f.ServerClock = 12000;
            f.Write("b", "errors");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });
        f.Each(Second, () => f.Starts("b") == 2 && !bootWritten, () =>
        {
            restartedAt ??= f.Clock.UtcNow;
            if (f.Clock.UtcNow - restartedAt < TimeSpan.FromSeconds(5)) return;
            bootWritten = true;
            f.Write("b", $"boot version={RigFixture.Version} mode=batch");
            f.Next(() =>
            {
                f.Write("b", "playing timer=12100");
                playedAgain = true;
            });
        });
        f.When(() => playedAgain, () =>
        {
            f.ServerClock = 18000;
            f.Block = block;
            BothMarkEnd(18000);
        });

        return f.Run(Request("rejoin"));
    }

    [Test]
    public void Rejoin_ATickStepOnlyTheFirstProcessRan_IsAPlanError()
    {
        var rejoined = false;
        DateTime? restartedAt = null;
        var bootWritten = false;
        var playedAgain = false;

        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            // A ran its savehash (steps 2 and 3). B's first process wrote the index that its plan 2 gives the
            // savehash, and its second process never ran it.
            f.Write("a", "step n=2 verb=savehash ok=true");
            f.Write("a", "step n=3 verb=savehash ok=true");
            f.Write("b", $"step n={SavehashIndex} verb=savehash ok=true");
            f.Write("b", "step n=2 verb=rejoin ok=true");
            f.Next(() =>
            {
                f.Write("b", "playing timer=6100");
                rejoined = true;
            });
        });
        f.When(() => rejoined, () =>
        {
            f.ServerClock = 12000;
            f.Write("b", "errors");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });
        f.Each(Second, () => f.Starts("b") == 2 && !bootWritten, () =>
        {
            restartedAt ??= f.Clock.UtcNow;
            if (f.Clock.UtcNow - restartedAt < TimeSpan.FromSeconds(5)) return;
            bootWritten = true;
            f.Write("b", $"boot version={RigFixture.Version} mode=batch");
            f.Next(() =>
            {
                f.Write("b", "playing timer=12100");
                playedAgain = true;
            });
        });
        f.When(() => playedAgain, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.RejoinBlock;
            BothMarkEnd(18000);
        });

        f.Run(Request("rejoin") with { Checkpoints = 6000 }).Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("plan");
        Verdict().GetProperty("detail").GetString()
            .Should().Be($"b never ran tick step {SavehashIndex} (savehash at tick 6000)");
    }

    // The index of the savehash tick step in b's plan 2 of a rejoin run with --checkpoints 6000.
    private const int SavehashIndex = 2;

    [Test]
    public void Rejoin_BQuitsBetweenTheEventReadAndTheEndCheck_IsNoCrash()
    {
        var rejoined = false;
        var raced = false;
        DateTime? restartedAt = null;
        var bootWritten = false;
        var playedAgain = false;

        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            f.Write("b", "step n=2 verb=rejoin ok=true");
            f.Next(() =>
            {
                f.Write("b", "playing timer=6100");
                rejoined = true;
                f.ServerClock = 12000;
            });
        });
        f.Table.OnRead = () =>
        {
            if (!rejoined || raced) return;
            raced = true;
            f.Write("b", "errors");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        };
        f.Each(Second, () => f.Starts("b") == 2 && !bootWritten, () =>
        {
            restartedAt ??= f.Clock.UtcNow;
            if (f.Clock.UtcNow - restartedAt < TimeSpan.FromSeconds(5)) return;
            bootWritten = true;
            f.Write("b", $"boot version={RigFixture.Version} mode=batch");
            f.Next(() =>
            {
                f.Write("b", "playing timer=12100");
                playedAgain = true;
            });
        });
        f.When(() => playedAgain, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.RejoinBlock;
            BothMarkEnd(18000);
        });

        var code = f.Run(Request("rejoin"));

        raced.Should().BeTrue();
        code.Should().Be(0, f.Out.ToString());
        f.Starts("b").Should().Be(2);
        Verdict().GetProperty("result").GetString().Should().Be("pass");
    }

    private sealed class PidStats : IProcessStats
    {
        public ProcessStat? Read(int pid) => new ProcessStat(pid * 1000L, pid * 10L, 1);
    }

    // The second server process is tracked as epoch 2 and sampled once the sampling interval has passed.
    [Test]
    public void Restart_TracksTheServerAsEpochTwo_AndSamplesIt()
    {
        f.Stats = new PidStats();
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        DateTime? secondServerAt = null;
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.LoadedTick = 9000;
            f.Block = Recordings.RestartBlocks[0];
            f.Write("a", "mark name=restart timer=9000");
            f.Write("b", "mark name=restart timer=9000");
        });
        f.When(() => f.ServerStarts == 2, () => f.Block = Recordings.RestartBlocks[1]);
        // After the restart the clock moves and the roles beat for two minutes before they end.
        f.Each(TimeSpan.FromSeconds(10), () => f.ServerStarts == 2 && second["a"] && second["b"], () =>
        {
            secondServerAt ??= f.Clock.UtcNow;
            f.ServerClock += 10;
            f.Block = Recordings.RestartBlocks[1].Replace("lastReferenceTick=17970",
                $"lastReferenceTick={f.ServerClock - 30}");
            f.Write("a", "beat");
            f.Write("b", "beat");
        });
        f.When(() => secondServerAt != null && f.Clock.UtcNow - secondServerAt >= TimeSpan.FromMinutes(2), () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.RestartBlocks[1];
            BothMarkEnd(18000);
        });
        foreach (var r in new[] { "a", "b" })
        {
            var role = r;
            f.When(() => f.Signals(role).Contains("reconnect"), () =>
            {
                f.Write(role, "step n=5 verb=connect ok=true");
                f.Next(() =>
                {
                    f.Write(role, "playing timer=9000");
                    second[role] = true;
                });
            });
        }

        var code = f.Run(Request("restart"));

        code.Should().Be(0, f.Out.ToString());
        var processes = Verdict().GetProperty("resources").GetProperty("processes").EnumerateArray()
            .Where(p => p.GetProperty("role").GetString() == "server").ToList();
        processes.Select(p => p.GetProperty("process").GetInt32()).Should().Equal(1, 2);
        processes.Should().OnlyContain(p => p.GetProperty("samples").GetInt32() >= 1);
        f.Runner.Starts.Count(s => s.Exe.EndsWith("Server.exe", StringComparison.Ordinal)).Should().Be(2);
    }

    [Test]
    public void Restart_PollsBeforeStop_RestartsAndSignalsAThenB()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        foreach (var r in new[] { "a", "b" })
        {
            var role = r;
            f.When(() => f.Signals(role).Contains("reconnect"), () =>
            {
                f.Write(role, "step n=5 verb=connect ok=true");
                f.Next(() =>
                {
                    f.Write(role, "playing timer=9000");
                    second[role] = true;
                });
            });
        }

        var code = f.Run(Request("restart"));

        code.Should().Be(0, f.Out.ToString());
        f.ServerStarts.Should().Be(2);
        var starts = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "start server")
            .Select(x => x.i).ToList();
        starts.Should().HaveCount(2);
        var stopAt = f.Journal.IndexOf("stdin stop");
        stopAt.Should().BeGreaterThan(starts[0]).And.BeLessThan(starts[1]);
        f.Journal.Skip(stopAt - 2).Take(3).Should().Equal("stdin status", "stdin syncstats", "stdin stop");

        var aSignal = f.Journal.IndexOf("signal a reconnect");
        var aSecondPlaying = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "wrote a playing")
            .Select(x => x.i).ElementAt(1);
        var bSignal = f.Journal.IndexOf("signal b reconnect");
        aSignal.Should().BeGreaterThan(starts[1]);
        aSecondPlaying.Should().BeGreaterThan(aSignal);
        bSignal.Should().BeGreaterThan(aSecondPlaying);

        var verdict = Verdict();
        verdict.GetProperty("oracle").GetProperty("epochs").GetInt32().Should().Be(2);
        var log = File.ReadAllText(Path.Combine(f.RunDir, "server", "syncstats.log"));
        log.Should().Contain("# epoch=1 tick=9000").And.Contain("# epoch=2 tick=18000");
        // Each role's epoch-1 span ends at the restart clock, and its epoch-2 span at the end clock.
        var played = f.LastRig!.LastFacts!.Played!;
        foreach (var name in new[] { "HarnessA", "HarnessB" })
        {
            played.Should().ContainSingle(s => s.Player == name && s.Epoch == 1).Which.To.Should().Be(9000);
            played.Should().ContainSingle(s => s.Player == name && s.Epoch == 2).Which.To.Should().Be(18000);
        }

        var output = f.Out.ToString();
        output.Should().Contain("server restart at tick 9000");
        var a = output.IndexOf("a playing at tick 9000 (connect)", StringComparison.Ordinal);
        var b = output.IndexOf("b playing at tick 9000 (connect)", StringComparison.Ordinal);
        a.Should().BeGreaterThan(-1);
        b.Should().BeGreaterThan(a);
    }

    // Rig round 10, rig B: a plan that read on fixed timers read before the restarted roles had returned. The rig tells the plan when
    // every role plays again: the role signal `returned`, after the last role's playing line, to every role that plays.
    [Test]
    public void Restart_SignalsReturnedToEveryRole_OnlyOnceTheLastOneIsPlayingAgain()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        RoleReconnectsOnSignal(second);

        f.Run(Request("restart")).Should().Be(0, f.Out.ToString());

        var bSecondPlaying = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "wrote b playing").Select(x => x.i).ElementAt(1);
        var aReturned = f.Journal.IndexOf("signal a returned");
        var bReturned = f.Journal.IndexOf("signal b returned");
        aReturned.Should().BeGreaterThan(bSecondPlaying, "A is told only when B plays again too");
        bReturned.Should().BeGreaterThan(bSecondPlaying);
        f.Journal.Count(l => l == "signal a returned").Should().Be(1);
    }

    // R-VTR3 with a console join point: the stop waits for "Join point completed" (a stop before it aborts the join point, and the
    // replay then runs from the seed: the shape of the row without one). With no completion the run ends inconclusive.
    private void JoinPointPlan()
    {
        f.EditPlan = p => p with
        {
            JoinPointBeforeRejoin = true,
            Actions = new RigAction[] { new ConsoleAt(9000, "joinpoint"), new RestartServerAfterMark("restart", AfterJoinPoint: true) },
        };
    }

    [Test]
    public void ARestartWithAJoinPoint_WaitsForItToComplete_ThenStops_AndTheRunIsNotInconclusive()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        JoinPointPlan();
        RestartSetup(second);
        RoleReconnectsOnSignal(second);
        var stoppedBeforeDone = false;
        DateTime? sentAt = null;
        f.When(() => f.Server != null && f.Server.Stdin.Contains("joinpoint"), () =>
        {
            sentAt = f.Clock.UtcNow;
            f.Server!.Emit("Join point started at tick 9000 by HarnessA.", false);
        });
        f.When(() => sentAt != null && f.Clock.UtcNow - sentAt >= TimeSpan.FromSeconds(20), () =>
        {
            stoppedBeforeDone = f.Journal.Contains("stdin stop");
            f.Server!.Emit("Join point completed at tick 9000.", false);
        });

        var code = f.Run(Request("restart"));

        stoppedBeforeDone.Should().BeFalse("the stop waits for the join point");
        f.Journal.Should().Contain("stdin stop");
        code.Should().Be(0, f.Out.ToString());
    }

    [Test]
    public void ARestartWithAJoinPoint_ThatNeverCompletes_EndsInconclusiveJoinPointOrder()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        JoinPointPlan();
        RestartSetup(second);
        RoleReconnectsOnSignal(second);
        f.When(() => f.Server != null && f.Server.Stdin.Contains("joinpoint"),
            () => f.Server!.Emit("Join point started at tick 9000 by HarnessA.", false));
        // The server keeps ticking while the rig waits for the join point (a stood clock would be a hang).
        f.Each(TimeSpan.FromSeconds(10), () => f.Server != null && f.Server.Stdin.Contains("joinpoint") && !f.Journal.Contains("stdin stop"), () =>
        {
            f.ServerClock += 100;
            f.Block = Recordings.Block(f.ServerClock - 30, 1, [Recordings.Seg(60, f.ServerClock - 30, 298, 297, "open")]);
            f.Write("a", "beat");
            f.Write("b", "beat");
        });

        var code = f.Run(Request("restart"));

        code.Should().Be(2, f.Out.ToString());
        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("inconclusive");
        verdict.GetProperty("reason").GetString().Should().Contain("joinpoint-order", f.Out.ToString());
    }

    // The first server ends its stop in the given way: no exit at all (the rig kills it) or an exit with a code.
    private void FirstServerStopsBadly(int? exitCode)
    {
        f.When(() => f.Server != null, () =>
        {
            var server = f.Server!;
            var inner = server.OnStdin!;
            server.OnStdin = line =>
            {
                if (line != "stop") return inner(line);
                if (exitCode != null) server.Exit(exitCode.Value);
                return Array.Empty<string>();
            };
        });
    }

    private void RoleReconnectsOnSignal(Dictionary<string, bool> second)
    {
        foreach (var r in new[] { "a", "b" })
        {
            var role = r;
            f.When(() => f.Signals(role).Contains("reconnect"), () =>
            {
                f.Write(role, "step n=5 verb=connect ok=true");
                f.Next(() =>
                {
                    f.Write(role, "playing timer=9000");
                    second[role] = true;
                });
            });
        }
    }

    // The S0 branch of the restart rule: with no digest there is no log to cut, so a stop that fails changes nothing.
    [TestCase(null)]
    [TestCase(2)]
    public void Restart_WithoutDigests_GoesOnAfterAServerThatStopsBadly(int? exitCode)
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        FirstServerStopsBadly(exitCode);
        RoleReconnectsOnSignal(second);

        var code = f.Run(Request("restart") with { Digest = false });

        code.Should().Be(0, f.Out.ToString());
        f.ServerStarts.Should().Be(2);
    }

    [Test]
    public void Restart_WithDigests_EndsAsStoppedWhenTheServerExitsWithACode()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        FirstServerStopsBadly(2);
        RoleReconnectsOnSignal(second);

        var code = f.Run(Request("restart"));

        code.Should().Be(2);
        Verdict().GetProperty("reason").GetString().Should().Contain("stopped");
        Verdict().GetProperty("detail").GetString().Should().Be(
            "the server exited with code 2 at the restart; its command log may be cut, so a repeated timer would " +
            "compare two histories");
        f.ServerStarts.Should().Be(1);
    }

    [Test]
    public void Restart_WithDigests_GoesOnAfterAServerThatExitsWithCode0()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        FirstServerStopsBadly(0);
        RoleReconnectsOnSignal(second);

        f.Run(Request("restart")).Should().Be(0, f.Out.ToString());

        f.ServerStarts.Should().Be(2);
    }

    [Test]
    public void Restart_IgnoresTheDisconnectedWindowUntilReconnected()
    {
        var second = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        var signalAt = new Dictionary<string, DateTime?> { ["a"] = null, ["b"] = null };
        var delay = new Dictionary<string, TimeSpan>
            { ["a"] = TimeSpan.FromSeconds(115), ["b"] = TimeSpan.FromSeconds(15) };
        var stepped = new Dictionary<string, bool> { ["a"] = false, ["b"] = false };
        RestartSetup(second);
        foreach (var r in new[] { "a", "b" })
        {
            var role = r;
            f.Each(Second, () => f.Journal.Contains("stdin stop") && !second[role],
                () => f.Write(role, "window type=DisconnectedWindow"));
            f.Each(Second, () => f.Signals(role).Contains("reconnect") && !stepped[role], () =>
            {
                signalAt[role] ??= f.Clock.UtcNow;
                if (f.Clock.UtcNow - signalAt[role] < delay[role]) return;
                stepped[role] = true;
                f.Write(role, "step n=5 verb=connect ok=true");
                f.Next(() =>
                {
                    f.Write(role, "playing timer=9000");
                    second[role] = true;
                });
            });
        }

        var code = f.Run(Request("restart"));

        code.Should().Be(0, f.Out.ToString());
        Verdict().GetProperty("result").GetString().Should().Be("pass");
    }

    // Task 7: done roles, delayed and chained restarts, server restarts in an empty gap.

    // Reset in SetUp: NUnit keeps one fixture instance for all the tests of the class.
    private Dictionary<string, List<DateTime>> startedAt = new();
    private Dictionary<string, List<DateTime>> exitedAt = new();

    // Records every start of the role's process; a start after the first writes playing on the next sleep.
    private void Records(string role)
    {
        f.OnStart(role, () =>
        {
            startedAt[role].Add(f.Clock.UtcNow);
            if (f.Starts(role) > 1) f.Next(() => f.Write(role, $"playing timer={f.ServerClock}"));
        });
    }

    // Runs the action five seconds after the condition first holds, so the rig has read the playing events by then.
    private void Soon(Func<bool> condition, Action action)
    {
        DateTime? since = null;
        f.When(() =>
        {
            if (condition()) since ??= f.Clock.UtcNow;
            return since != null && f.Clock.UtcNow - since >= TimeSpan.FromSeconds(5);
        }, action);
    }

    private void Quits(string role)
    {
        f.Write(role, "errors");
        f.Write(role, "done");
        f.Game(role)!.Exit(0);
        exitedAt[role].Add(f.Clock.UtcNow);
    }

    private void Actions(Func<ScenarioPlan, RigAction[]> make) => f.EditPlan = p => p with { Actions = make(p) };

    private static PlanStep MarkStep(string name) =>
        new(new PlanCondition(ConditionKind.Playing), "mark", new[] { name });

    private static Plan WithMark(Plan plan, string name) =>
        plan with { Steps = plan.Steps.Append(MarkStep(name)).ToList() };

    private void EndsWhenBothPlayAgain(Func<bool> returned) =>
        f.When(() => returned() && f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            BothMarkEnd(18000);
        });

    private RigEnd End => f.LastRig!.LastFacts!.End;

    private static TimeSpan Since(DateTime from, DateTime to) => to - from;

    // A234 L7 (dlc-hold3): B marks the restart and quits; A marks it later and plays on. The server restart signals
    // only A, the role that plays, and B returns through its own restart action afterwards.
    [Test]
    public void ServerRestartAfterMark_WhileBIsAway_ReconnectsOnlyTheRolesThatPlay()
    {
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("b", p.PlanB, DelaySeconds: 60),
            new RestartServerAfterMark("restart"),
        });
        var bGone = false;
        var aBack = false;
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            f.LoadedTick = 6000;
            f.Write("b", "mark name=restart timer=6000");
            Quits("b");
            bGone = true;
        });
        f.Each(TimeSpan.FromSeconds(10), () => bGone && !f.Journal.Contains("stdin stop"), () =>
        {
            f.ServerClock += 100;
            f.Write("a", "beat");
        });
        f.When(() => bGone && exitedAt["b"].Count == 1 && f.Clock.UtcNow - exitedAt["b"][0] >= TimeSpan.FromSeconds(20),
            () => f.Write("a", $"mark name=restart timer={f.ServerClock}"));
        f.When(() => f.Signals("a").Contains("reconnect"), () =>
        {
            f.Write("a", "step n=5 verb=connect ok=true");
            f.Next(() =>
            {
                f.Write("a", $"playing timer={f.ServerClock}");
                aBack = true;
            });
        });
        f.Each(TimeSpan.FromSeconds(10), () => aBack && f.Starts("b") == 1, () =>
        {
            f.ServerClock += 100;
            f.Write("a", "beat");
        });
        EndsWhenBothPlayAgain(() => aBack && f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        f.ServerStarts.Should().Be(2);
        f.Journal.Should().Contain("signal a reconnect").And.NotContain("signal b reconnect");
        f.Starts("b").Should().Be(2);
    }

    [Test]
    public void ExitedRole_DoesNotHang()
    {
        Records("b");
        Actions(p => new RigAction[] { new RestartInstanceAfterQuit("b", p.PlanB, DelaySeconds: 90) });
        var started = false;
        Soon(() => f.BothPlay, () =>
        {
            started = true;
            f.ServerClock = 6000;
            Quits("b");
        });
        f.Each(TimeSpan.FromSeconds(10), () => started && f.Starts("b") == 1, () =>
        {
            f.ServerClock += 530;
            f.Write("a", "beat");
        });
        EndsWhenBothPlayAgain(() => f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        Since(exitedAt["b"][0], startedAt["b"][1]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(90))
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(90.25));
        // B's first span closes when its done was read, and a second span starts at its playing timer after the
        // restart. A plays to the end clock.
        var b = f.LastRig!.LastFacts!.Played!.Where(s => s.Player == "HarnessB").ToList();
        b.Should().HaveCount(2);
        b[0].To.Should().BeInRange(b[0].From, 6000);
        b[1].From.Should().BeGreaterThanOrEqualTo(b[0].To);
        b[1].Epoch.Should().Be(1);
        f.LastRig!.LastFacts!.Played!.Should().ContainSingle(s => s.Player == "HarnessA")
            .Which.To.Should().Be(18000);
    }

    [Test]
    public void EmptyGap_DoesNotHang()
    {
        f.Timings = RigTimings.Default with { BudgetFactor = 100 };
        Records("a");
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("a", p.PlanA, DelaySeconds: 3600),
            new RestartInstanceAfterQuit("b", p.PlanB, AfterPlayingOf: "a"),
        });
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            Quits("a");
            Quits("b");
        });
        EndsWhenBothPlayAgain(() => f.Starts("a") == 2 && f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        Since(exitedAt["a"][0], startedAt["a"][1]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMinutes(60));
    }

    [Test]
    public void RestartAfterQuit_WaitsTheDelay()
    {
        Records("b");
        Actions(p => new RigAction[] { new RestartInstanceAfterQuit("b", p.PlanB, DelaySeconds: 60) });
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 0;
            Quits("b");
        });
        f.Each(TimeSpan.FromSeconds(10), () => exitedAt["b"].Count == 1 && f.Starts("b") == 1, () =>
        {
            f.ServerClock += 530;
            f.Write("a", "beat");
        });
        EndsWhenBothPlayAgain(() => f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        Since(exitedAt["b"][0], startedAt["b"][1]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(60))
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(60.25));
    }

    [Test]
    public void RestartAfterExitOfA()
    {
        Records("a");
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("b", p.PlanB, DelaySeconds: 30, AfterExitOf: "a"),
            new RestartInstanceAfterQuit("a", p.PlanA, AfterPlayingOf: "b"),
        });
        DateTime? zero = null;
        Soon(() => f.BothPlay, () =>
        {
            zero = f.Clock.UtcNow;
            Quits("b");
        });
        f.When(() => zero != null && f.Clock.UtcNow - zero >= TimeSpan.FromSeconds(30), () => Quits("a"));
        EndsWhenBothPlayAgain(() => f.Starts("a") == 2 && f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        Since(zero!.Value, startedAt["b"][1]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(60))
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(60.25));
        startedAt["a"][1].Should().BeOnOrAfter(startedAt["b"][1]);
    }

    // B exits, restarts, exits again and restarts again; two restarts of B are in the list.
    private void BRestartsTwice(out int[] startsAtSecondExit)
    {
        var seen = new[] { -1 };
        startsAtSecondExit = seen;
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("b", WithMark(p.PlanB, "r1")),
            new RestartInstanceAfterQuit("b", WithMark(p.PlanB, "r2"), DelaySeconds: 10),
        });
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 3000;
            Quits("b");
        });
        Soon(() => f.Starts("b") == 2 && f.BothPlay, () =>
        {
            seen[0] = f.Starts("b");
            Quits("b");
        });
        EndsWhenBothPlayAgain(() => f.Starts("b") == 3);
    }

    [Test]
    public void RestartsOfOneRole_RunInOrder()
    {
        BRestartsTwice(out var atSecondExit);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        atSecondExit[0].Should().Be(2);
        f.Starts("b").Should().Be(3);
        startedAt["b"][1].Should().BeOnOrBefore(exitedAt["b"][1]);
        Since(exitedAt["b"][1], startedAt["b"][2]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(10))
            .And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(10.25));
        var dir = RunLayout.HarnessDir(f.RunDir, "b");
        File.ReadAllText(Path.Combine(dir, "plan-2.txt")).Should().Contain("mark r1");
        File.ReadAllText(Path.Combine(dir, "plan-3.txt")).Should().Contain("mark r2");
    }

    [Test]
    public void PlanFiles_AreNumbered()
    {
        BRestartsTwice(out _);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        var dir = RunLayout.HarnessDir(f.RunDir, "b");
        File.Exists(Path.Combine(dir, "plan-2.txt")).Should().BeTrue();
        File.Exists(Path.Combine(dir, "plan-3.txt")).Should().BeTrue();
        var bStarts = f.Runner.Starts.Where(s => s.Args.Contains("-username=HarnessB")).ToList();
        bStarts.Should().HaveCount(3);
        bStarts[1].Args.Should().Contain("-mpharness=" + Path.Combine(dir, "plan-2.txt"));
        bStarts[2].Args.Should().Contain("-mpharness=" + Path.Combine(dir, "plan-3.txt"));
    }

    // Both roles exit at 9000 with the server's command log saved there; the server restarts in the gap.
    private void BothLeaveAt9000(string savedLine, params RigAction[] serverActions) =>
        BothLeaveAt9000(savedLine, 0, serverActions);

    // The server logs the line the given number of seconds after B's exit (a hard quit sends no disconnect).
    private void BothLeaveAt9000(string savedLine, int lineDelay, params RigAction[] serverActions)
    {
        Records("a");
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("a", p.PlanA, AfterExitOf: "b"),
            new RestartInstanceAfterQuit("b", p.PlanB, AfterPlayingOf: "a"),
        }.Concat(serverActions).ToArray());
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.LoadedTick = 9000;
            Quits("a");
        });
        // B leaves a second later: AfterExitOf counts only an exit later than the role's own.
        f.When(() => exitedAt["a"].Count == 1 && f.Clock.UtcNow - exitedAt["a"][0] >= TimeSpan.FromSeconds(1), () =>
        {
            Quits("b");
            f.Server!.Emit("Saved the command log (periodic) at tick 8000.", false);
        });
        var delay = TimeSpan.FromSeconds(lineDelay);
        f.When(() => exitedAt["b"].Count == 1 && f.Clock.UtcNow - exitedAt["b"][0] >= delay, () =>
        {
            f.Journal.Add("saved line");
            f.Server!.Emit(savedLine, false);
            f.Server.Emit("Timing: command log (last player left) written in 3 ms, command count 4.", false);
        });
        EndsWhenBothPlayAgain(() => f.Starts("a") == 2 && f.Starts("b") == 2);
    }

    [Test]
    public void ServerRestartInGap_SendsNoReconnect()
    {
        BothLeaveAt9000("Saved the command log (last player left) at tick 9000.", new RestartServerInGap(1));

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        f.ServerStarts.Should().Be(2);
        f.Journal.Should().NotContain("signal a reconnect").And.NotContain("signal b reconnect");
        var restart = f.LastRig!.LastFacts!.Events.Should().ContainSingle(e => e.Kind == "restart").Subject;
        restart.Epoch.Should().Be(2);
        var serverStarts = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "start server")
            .Select(x => x.i).ToList();
        var aStarts = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "start a").Select(x => x.i).ToList();
        var bStarts = f.Journal.Select((l, i) => (l, i)).Where(x => x.l == "start b").Select(x => x.i).ToList();
        aStarts[1].Should().BeGreaterThan(serverStarts[1]);
        bStarts[1].Should().BeGreaterThan(aStarts[1]);
        f.Runner.Starts.Where(s => s.Args.Contains("-username=HarnessA")).Last().Args
            .Should().Contain("-connect=127.0.0.1:30512");
        f.Journal.Should().Contain("stdin stop");
        // One epoch-1 span per role that closes no later than the restart, and an epoch-2 span from each role's
        // playing timer to the end clock.
        var played = f.LastRig!.LastFacts!.Played!;
        foreach (var name in new[] { "HarnessA", "HarnessB" })
        {
            played.Should().ContainSingle(s => s.Player == name && s.Epoch == 1 && s.To <= 9000);
            played.Should().ContainSingle(s => s.Player == name && s.Epoch == 2 && s.From == 9000 && s.To == 18000);
        }
    }

    [Test]
    public void ServerKillInGap_Safe_KillsTheServerAndRecordsIt()
    {
        BothLeaveAt9000("Saved the command log (last player left) at tick 9000.",
            new RestartServerInGap(1, Kill: true));
        FakeChild? first = null;
        f.When(() => f.Server != null, () => first = f.Server);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        first!.Killed.Should().BeTrue();
        first.Stdin.Should().NotContain("stop");
        f.ServerStarts.Should().Be(2);
        var events = f.LastRig!.LastFacts!.Events;
        events.Should().ContainSingle(e => e.Kind == "kill" && e.Player == "server");
        events.Should().ContainSingle(e => e.Kind == "restart");
    }

    [Test]
    public void ServerKillInGap_Refused_EndsStopped()
    {
        BothLeaveAt9000("Saved the command log (last player left) at tick 8000.",
            new RestartServerInGap(1, Kill: true));

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.Stopped, f.Out.ToString());
        Verdict().GetProperty("result").GetString().Should().Be("inconclusive");
        Verdict().GetProperty("reason").GetString().Should().Contain("stopped");
        Verdict().GetProperty("detail").GetString().Should().Contain("8000").And.Contain("9000");
        f.Server!.Killed.Should().BeFalse();
        f.ServerStarts.Should().Be(1);
        f.Starts("a").Should().Be(1);
        f.LastRig!.LastFacts!.Events.Should().NotContain(e => e.Kind == "kill");
    }

    [Test]
    public void ServerKillInGap_WaitsForALateLastPlayerLeftLine()
    {
        BothLeaveAt9000("Saved the command log (last player left) at tick 9000.", 5,
            new RestartServerInGap(1, Kill: true));
        FakeChild? first = null;
        DateTime? killedAt = null;
        f.When(() => f.Server != null && first == null, () =>
        {
            first = f.Server;
            first!.OnKill = () => killedAt = f.Clock.UtcNow;
        });

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        first!.Killed.Should().BeTrue();
        f.Journal.IndexOf("saved line").Should().BeGreaterThan(-1);
        killedAt.Should().NotBeNull();
        Since(exitedAt["b"][0], killedAt!.Value).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(5));
    }

    [Test]
    public void ServerRestartInGap_WaitsForALateLastPlayerLeftLine()
    {
        BothLeaveAt9000("Saved the command log (last player left) at tick 9000.", 5, new RestartServerInGap(1));

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        var line = f.Journal.IndexOf("saved line");
        line.Should().BeGreaterThan(-1);
        f.Journal.IndexOf("stdin stop").Should().BeGreaterThan(line);
    }

    [Test]
    public void ServerKillInGap_ALastPlayerLeftLineOfAnEarlierGap_IsNotCounted()
    {
        // The server logs a last-player-left save in gap 1 and none in gap 2: the kill of gap 2 must be refused.
        Records("a");
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("a", p.PlanA, AfterExitOf: "b"),
            new RestartInstanceAfterQuit("b", p.PlanB, AfterPlayingOf: "a"),
            new RestartInstanceAfterQuit("a", p.PlanA, AfterExitOf: "b", DelaySeconds: 1),
            new RestartInstanceAfterQuit("b", p.PlanB, AfterPlayingOf: "a", DelaySeconds: 1),
            new RestartServerInGap(2, Kill: true),
        });
        Soon(() => f.BothPlay && f.Starts("a") == 1, () =>
        {
            f.ServerClock = 9000;
            f.LoadedTick = 9000;
            Quits("a");
        });
        f.When(() => exitedAt["a"].Count == 1 && f.Clock.UtcNow - exitedAt["a"][0] >= TimeSpan.FromSeconds(1)
                                                 && exitedAt["b"].Count == 0, () =>
        {
            Quits("b");
            f.Server!.Emit("Saved the command log (last player left) at tick 9000.", false);
        });
        Soon(() => f.Starts("a") == 2 && f.Starts("b") == 2 && f.BothPlay, () =>
        {
            Quits("a");
        });
        f.When(() => exitedAt["a"].Count == 2 && f.Clock.UtcNow - exitedAt["a"][1] >= TimeSpan.FromSeconds(1)
                                                 && exitedAt["b"].Count == 1, () => Quits("b"));

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.Stopped, f.Out.ToString());
        f.Server!.Killed.Should().BeFalse();
    }

    [Test]
    public void RestartsOfOneRole_ALaterRestartThatIsDueWaitsForTheFirst()
    {
        Records("a");
        Records("b");
        Actions(p => new RigAction[]
        {
            new RestartInstanceAfterQuit("b", WithMark(p.PlanB, "r1"), AfterExitOf: "a"),
            new RestartInstanceAfterQuit("b", WithMark(p.PlanB, "r2")),
            new RestartInstanceAfterQuit("a", p.PlanA, AfterPlayingOf: "b"),
        });
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 3000;
            Quits("b");
        });
        f.When(() => exitedAt["b"].Count == 1 && f.Clock.UtcNow - exitedAt["b"][0] >= TimeSpan.FromSeconds(30),
            () => Quits("a"));
        EndsWhenBothPlayAgain(() => f.Starts("a") == 2 && f.Starts("b") == 2);

        f.Run(Request("pair-run"));

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        startedAt["b"][1].Should().BeOnOrAfter(exitedAt["a"][0]);
        File.ReadAllText(Path.Combine(RunLayout.HarnessDir(f.RunDir, "b"), "plan-2.txt")).Should().Contain("mark r1");
    }

    // Task 10b review: H3 needs the speed step of a restart plan as an absolute timer. B quits at 6,000 and plays again
    // at 11,700 (its restart plan's `playing`), and its plan sends `timer += 600 speed 3 1`, so the step lies at
    // 12,300.
    private static string HoldLine(int t, int m1) => $"t={t} w=1:2 m0={t}:5 m1={m1}:7";

    private static int StandsAfterPause(int t) => Math.Min(t, 6004);

    private static int RisesAfter12300(int t) => t < 12300 ? Math.Min(t, 6004) : 6004 + (t - 12300);

    private void BReturnsWithARelativeSpeedStep(Func<int, int> m1)
    {
        f.DefaultDigestLine = false;
        f.EditPlan = p => p with
        {
            OwnMaps = new Dictionary<string, IReadOnlyList<int>> { ["a"] = [0], ["b"] = [1] },
            Actions = new RigAction[]
            {
                new RestartInstanceAfterQuit("b", p.PlanB with
                {
                    Steps = [new PlanStep(new PlanCondition(ConditionKind.TimerAfter, 600), "speed", ["3", "1"])]
                }, DelaySeconds: 60),
            },
        };
        f.OnStart("b", () =>
        {
            startedAt["b"].Add(f.Clock.UtcNow);
            if (f.Starts("b") < 2) return;
            f.ServerClock = 11700;
            for (var t = 11700; t <= 18000; t += 100) f.WriteDigest("b", HoldLine(t, m1(t)));
            f.Write("b", "connecting");
            f.Next(() => f.Write("b", "playing timer=11700"));
        });
        Soon(() => f.BothPlay, () =>
        {
            f.ServerClock = 6000;
            for (var t = 0; t <= 18000; t += 100) f.WriteDigest("a", HoldLine(t, m1(t)));
            for (var t = 0; t <= 6000; t += 100) f.WriteDigest("b", HoldLine(t, m1(t)));
            f.Server!.Emit("Offline: sent a pause for map 1 of faction 0 at tick 6004 (hold).", false);
            Quits("b");
        });
        f.Each(TimeSpan.FromSeconds(10), () => exitedAt["b"].Count == 1 && f.Starts("b") == 1, () =>
        {
            f.ServerClock += 530;
            f.Write("a", "beat");
        });
        EndsWhenBothPlayAgain(() => f.Starts("b") == 2);

        f.Run(Request("pair-run"));
    }

    [Test]
    public void RestartPlanSpeedStep_ForAStandingReturnedMap_IsH3AtTheResolvedTimer()
    {
        BReturnsWithARelativeSpeedStep(StandsAfterPause);

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        f.LastRig!.LastFacts!.Hold!.Violations.Should()
            .Equal("H3: map 1 did not run in the 1200 timers after the speed step at 12300");
        Verdict().GetProperty("hold").GetProperty("violations").GetArrayLength().Should().Be(1);
    }

    [Test]
    public void RestartPlanSpeedStep_ForARunningReturnedMap_PassesTheHoldCheck()
    {
        BReturnsWithARelativeSpeedStep(RisesAfter12300);

        End.Should().Be(RigEnd.ReachedEnd, f.Out.ToString());
        var hold = f.LastRig!.LastFacts!.Hold!;
        hold.Violations.Should().BeEmpty();
        hold.Figures.Should().ContainSingle().Which.Should().Be(new HoldFigure("b", 1, 6000, 11700, 6004, 4));
    }
}
