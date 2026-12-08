using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Util;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public partial class ScenariosTest
{
    private const string RunDir = "/runs/r";

    private static readonly SeedInfo Plain = new("plain", false, false, 0, new[] { 0 });
    private static readonly SeedInfo Mf = new("mf", true, true, 11, new[] { 0 });

    private static ScenarioPlan Build(string name, SeedInfo seed, int ticks = 18000) =>
        Scenarios.Build(new ScenarioOptions(name, seed, RunDir, Ticks: ticks));

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s => $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    [Test]
    public void CheckpointTimers_UnionWithScenarioTicks()
    {
        Scenarios.CheckpointTimers("pair-run", Plain, 6000, 18000, [6000, 13500]).Should().Equal(6000, 12000, 13500);
        Scenarios.CheckpointTimers("pair-run", Plain, 0, 18000, [13500, 6000]).Should().Equal(6000, 13500);
        Scenarios.CheckpointTimers("pair-run", Plain with { StartTimer = 100 }, 6000, 18000, [13600])
            .Should().Equal(6100, 12100, 13600);
    }

    [Test]
    public void ClientSaveOnQuit_Defaults()
    {
        Build("pair-run", Plain).ClientSaveOnQuit.Should().Be("Never");
    }

    [Test]
    public void PairRun_Plain_Plans()
    {
        var p = Build("pair-run", Plain);

        Lines(p.PlanA).Should().Equal("when playing do speed 3", "when timer >= 18000 do mark end",
            "when event end do quit");
        Lines(p.PlanB).Should().Equal("when timer >= 4500 do speed 2", "when timer >= 9000 do speed 3",
            "when timer >= 18000 do mark end", "when event end do quit");
        p.Settings.Mode.Should().Be(StandaloneDesyncCheck.Report);
        p.Settings.AutosaveInterval.Should().Be(0f);
        p.Actions.Should().BeEmpty();
        p.EndTick.Should().Be(18000);
        p.PlanA.Role.Should().Be("a");
        p.PlanB.Role.Should().Be("b");
        p.PlanA.EventsPath.Should().Be(Path.Combine(RunLayout.HarnessDir(RunDir, "a"), "events.log"));
    }

    [Test]
    public void PairRun_Mf_JoinsTheHostFactionAndSetsMapSpeeds()
    {
        var p = Build("pair-run", Mf);

        Lines(p.PlanA).Take(2).Should().Equal("when playing do speed 3", "when playing do speed 3 0");
        Lines(p.PlanB).First().Should().Be("when playing do join-faction 11");
    }

    [Test]
    public void DevModeA_PutsTheVerbFirstOnA()
    {
        var a = Scenarios.Build(new ScenarioOptions("pair-run", Plain, RunDir, DevMode: "a"));
        var plain = Build("pair-run", Plain);

        Lines(a.PlanA).First().Should().Be("when playing do devmode 1");
        Lines(a.PlanA).Skip(1).Should().Equal(Lines(plain.PlanA));
        Lines(a.PlanB).Should().Equal(Lines(plain.PlanB));

        var both = Scenarios.Build(new ScenarioOptions("rejoin", Plain, RunDir, DevMode: "ab"));
        Lines(both.PlanA).First().Should().Be("when playing do devmode 1");
        Lines(both.PlanB).First().Should().Be("when playing do devmode 1");
        var plan2 = both.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan;
        Lines(plan2).First().Should().Be("when playing do devmode 1");

        var onlyB = Scenarios.Build(new ScenarioOptions("pair-run", Plain, RunDir, DevMode: "b"));
        Lines(onlyB.PlanA).Should().Equal(Lines(plain.PlanA));
        Lines(onlyB.PlanB).First().Should().Be("when playing do devmode 1");
    }

    [Test]
    public void FaultTrace_ComesBeforeTheSpeedSteps()
    {
        Lines(Build("fault-trace", Plain).PlanB).First().Should().Be("when timer >= 3000 do fault-trace");
        Lines(Build("fault-count", Plain).PlanB).First().Should().Be("when timer >= 3000 do fault-count");
    }

    [Test]
    public void JoinPoint_SendsTheConsoleCommandEvery1800Ticks()
    {
        var actions = Build("joinpoint", Plain).Actions.Cast<ConsoleAt>().ToList();

        actions.Should().HaveCount(9);
        actions.Select(a => a.Tick).Should().Equal(Enumerable.Range(1, 9).Select(k => 1800 * k));
        actions.Should().OnlyContain(a => a.Command == "joinpoint");
    }

    [Test]
    public void StockView_Mf_OpensOnAAndReadsOnB()
    {
        var p = Build("stock-view", Mf);

        Lines(p.PlanA).Take(3).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do stock-open 11");
        Lines(p.PlanB).Take(3).Should().Equal("when playing do join-faction 11", "when playing do stock-read 11 1",
            "when timer >= 4500 do speed 2");
        var actions = p.Actions.Cast<ConsoleAt>().ToList();
        actions.Select(a => a.Tick).Should().Equal(Enumerable.Range(1, 9).Select(k => 1800 * k));
        actions.Should().OnlyContain(a => a.Command == "joinpoint");
    }

    [Test]
    public void StockView_Plain_ReadsFirst()
    {
        var p = Build("stock-view", new SeedInfo("plain", false, false, 11, new[] { 0 }));

        Lines(p.PlanB).First().Should().Be("when playing do stock-read 11 1");
        Lines(p.PlanA).Take(2).Should().Equal("when playing do speed 3", "when playing do stock-open 11");
    }

    [Test]
    public void Autosave_SetsMinutes()
    {
        var s = Build("autosave", Plain).Settings;

        s.AutosaveInterval.Should().Be(1f);
        s.AutosaveUnit.Should().Be(AutosaveUnit.Minutes);
    }

    [Test]
    public void Rejoin_RestartsBAfterItQuits()
    {
        var p = Build("rejoin", Plain);

        var b = Lines(p.PlanB);
        b.Should().Contain("when timer >= 6000 do rejoin");
        b.Last().Should().Be("when timer >= 12000 do quit");
        b.Should().NotContain("when timer >= 18000 do mark end");
        var action = p.Actions.Should().ContainSingle().Which.Should().BeOfType<RestartInstanceAfterQuit>().Subject;
        action.Role.Should().Be("b");
        Lines(action.Plan).Should().Equal("when playing do speed 3", "when timer >= 18000 do mark end",
            "when event end do quit");
    }

    // A61 b: the vote reset that a return causes leaves the game paused, so the instance sends the speed again.
    [Test]
    public void Rejoin_SendsTheSpeedAgainAfterEachReturn()
    {
        var plain = Lines(Build("rejoin", Plain).PlanB);
        var at = Array.IndexOf(plain, "when timer >= 6000 do rejoin");
        at.Should().BeGreaterThanOrEqualTo(0);
        plain[at + 1].Should().Be("when playing do speed 3");

        var mf = Build("rejoin", Mf);
        var b = Lines(mf.PlanB);
        var bt = Array.IndexOf(b, "when timer >= 6000 do rejoin");
        b.Skip(bt + 1).Take(2).Should().Equal("when playing do speed 3", "when playing do speed 3 0");

        var plan2 = Lines(mf.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan);
        plan2.Take(3).Should().Equal("when playing do join-faction 11", "when playing do speed 3",
            "when playing do speed 3 0");
    }

    [Test]
    public void Rejoin_KeepsTheSpeedStepsOrdered()
    {
        Lines(Build("rejoin", Plain).PlanB).Should().Equal("when timer >= 4500 do speed 2",
            "when timer >= 6000 do rejoin", "when playing do speed 3", "when timer >= 9000 do speed 3",
            "when timer >= 12000 do quit");
    }

    [Test]
    public void LagStall_StallsBForForty()
    {
        var p = Build("lag-stall", Mf);

        Lines(p.PlanB).Should().Contain("when timer >= 6000 do stall 40");
        Lines(p.PlanA).Should().NotContain(l => l.Contains(" stall "));
        p.Settings.ExtraToml.Should().Be("[lag]\nwaitSeconds = 20\n");
        p.Actions.Should().BeEmpty();
    }

    [Test]
    public void LagJoinPoint_StallsAThenSendsJoinpoint()
    {
        var p = Build("lag-joinpoint", Mf);

        Lines(p.PlanA).Should().Contain("when timer >= 6000 do stall 30");
        Lines(p.PlanB).Should().Contain("when timer >= 12000 do rejoin");
        // A command that B gives while the join point is pending: the join point starts about 1 s into A's stall and
        // takes about 26 s to complete, so its command log holds this one.
        Lines(p.PlanB).Should().Contain("when timer >= 6300 do speed 2");
        // The vote runs before B's rejoin, while the join point is pending.
        Lines(p.PlanB).Should().ContainInOrder("when timer >= 4500 do speed 2", "when timer >= 6300 do speed 2",
            "when timer >= 9000 do speed 3", "when timer >= 12000 do rejoin");
        Lines(p.PlanB).Should().NotContain(l => l.Contains(" stall "));
        p.Settings.ExtraToml.Should().Be("[lag]\nwaitSeconds = 20\n");
        p.Actions.Should().ContainSingle().Which.Should().Be(new ConsoleAfterEvent("a", "stall", 1, "joinpoint"));
    }

    [Test]
    public void LagScenarios_StallUnderTheHangTime()
    {
        foreach (var name in new[] { "lag-stall", "lag-joinpoint" })
        {
            var p = Build(name, Mf);
            var stalls = p.PlanA.Steps.Concat(p.PlanB.Steps).Where(s => s.Verb == "stall")
                .Select(s => int.Parse(s.Args[0])).ToList();
            stalls.Should().ContainSingle(name);
            (stalls[0] + 15).Should().BeLessThan((int)RigTimings.Default.Hang.TotalSeconds, name);
        }
    }

    [Test]
    public void ExtraToml_IsAppendedAfterTheFlatKeys()
    {
        var text = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report,
            ExtraToml: "[lag]\nwaitSeconds = 20\n"));

        text.Should().EndWith("[lag]\nwaitSeconds = 20\n");
        text.IndexOf("[lag]", StringComparison.Ordinal).Should()
            .BeGreaterThan(text.IndexOf("standaloneDesyncCheck", StringComparison.Ordinal));
        var read = TomlSettings.Parse(text);
        read.debugMode.Should().BeFalse();
        read.pauseOnJoin.Should().BeFalse();
        Regex.Matches(text, "^pauseOnJoin", RegexOptions.Multiline).Count.Should().Be(1);
    }

    // Item 8a's rows: `--server-autosave M` writes the server's [history] autosaveMinutes after the scenario's tables.
    [Test]
    public void ServerAutosaveMinutes_WritesTheHistoryTable_AfterTheExtraTables()
    {
        var text = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report,
            ExtraToml: "[lag]\nwaitSeconds = 20\n", ServerAutosaveMinutes: 2));

        text.Should().EndWith("[lag]\nwaitSeconds = 20\n[history]\nautosaveMinutes = 2\n");
        var read = SettingsFile.Read(text);
        read.Problem.Should().BeNull();
        read.Tables.History.History.AutosaveMinutes.Should().Be(2);
        read.Tables.Lag.WaitSeconds.Should().Be(20);
        read.Flat.autosaveInterval.Should().Be(0f);
    }

    [Test]
    public void ServerAutosaveMinutes_WithoutExtraTables_IsTheOnlyTable()
    {
        var text = ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report,
            ServerAutosaveMinutes: 10));

        text.Should().EndWith("standaloneDesyncCheck = \"Report\"\n[history]\nautosaveMinutes = 10\n");
        SettingsFile.Read(text).Tables.History.History.AutosaveMinutes.Should().Be(10);
    }

    [Test]
    public void ServerAutosaveMinutes_Zero_WritesNoHistoryTable() =>
        ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report))
            .Should().NotContain("[history]").And.NotContain("autosaveMinutes");

    [Test]
    public void ServerAutosaveMinutes_WithAHistoryTableInTheExtraToml_IsRefused()
    {
        var act = () => ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report, ExtraToml: "[history]\nkeepRecent = 3\n", ServerAutosaveMinutes: 2));

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void ExtraToml_WithAFlatKey_IsRefused()
    {
        var act = () => ServerSettingsWriter.Toml(new ServerSettingsSpec(30512, true, true,
            StandaloneDesyncCheck.Report, ExtraToml: "pauseOnJoin = false\n"));

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void Restart_MarksThenReconnects()
    {
        var p = Build("restart", Plain);

        var a = Lines(p.PlanA);
        var at = Array.IndexOf(a, "when timer >= 9000 do mark restart");
        at.Should().BeGreaterThanOrEqualTo(0);
        a[at + 1].Should().Be("when event reconnect do connect 127.0.0.1:30512");
        a[at + 2].Should().Be("when playing do speed 3");
        p.Actions.Should().ContainSingle().Which.Should().Be(new RestartServerAfterMark("restart"));

        var b = Lines(Build("restart", Mf).PlanB);
        var bt = Array.IndexOf(b, "when timer >= 9000 do mark restart");
        b[bt + 1].Should().Be("when event reconnect do connect 127.0.0.1:30512");
        b[bt + 2].Should().Be("when playing do join-faction 11");
        b.Skip(bt + 3).Take(2).Should().Equal("when playing do speed 3", "when playing do speed 3 0");
        Lines(Build("restart", Plain).PlanB).Skip(Array.IndexOf(Lines(Build("restart", Plain).PlanB),
            "when timer >= 9000 do mark restart") + 2).First().Should().Be("when playing do speed 3");
    }

    private static ScenarioPlan BuildWithCheckpoints(string name, SeedInfo seed, int k, int ticks = 18000) =>
        Scenarios.Build(new ScenarioOptions(name, seed, RunDir, Ticks: ticks, Checkpoints: k));

    [Test]
    public void Checkpoints_AddSavehashTickStepsToBoth()
    {
        var p = BuildWithCheckpoints("pair-run", Plain, 6000);

        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var lines = Lines(plan).ToList();
            lines.Should().Contain("when tick == 6000 do savehash").And.Contain("when tick == 12000 do savehash");
            lines.Count(l => l.EndsWith("do savehash", StringComparison.Ordinal)).Should().Be(2);
            lines.IndexOf("when tick == 6000 do savehash").Should().BeLessThan(lines.IndexOf("when tick == 12000 do savehash"));
        }

        Lines(Build("pair-run", Plain).PlanA).Should().NotContain(l => l.Contains("savehash"));
        PlanParser.Parse(PlanText.Format(p.PlanB)).Steps.Should().Contain(s => s.Verb == "savehash");
    }

    [Test]
    public void Checkpoints_AreInEveryPlanOfARole()
    {
        var p = BuildWithCheckpoints("rejoin", Plain, 6000);

        var plan2 = Lines(p.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan).ToList();

        plan2.Should().Contain("when tick == 6000 do savehash").And.Contain("when tick == 12000 do savehash");
        plan2.Last().Should().Be("when event end do quit");
        var markEnd = plan2.IndexOf("when timer >= 18000 do mark end");
        plan2.IndexOf("when tick == 12000 do savehash").Should().BeLessThan(markEnd);
        PlanParser.Parse(PlanText.Format(p.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan));
    }

    [Test]
    public void Checkpoints_StayBelowTheEnd_AndKeepTickStepsOrdered()
    {
        var p = BuildWithCheckpoints("fault-state", Plain, 3000, ticks: 12000);

        var b = Lines(p.PlanB);

        b.Where(l => l.Contains("tick ==")).Should().Equal("when tick == 3000 do fault-state",
            "when tick == 3000 do savehash", "when tick == 6000 do savehash", "when tick == 9000 do savehash");
        PlanParser.Parse(PlanText.Format(p.PlanB));
    }

    [Test]
    public void EveryPlan_ParsesBack()
    {
        foreach (var name in Scenarios.Names)
        foreach (var seed in new[] { Plain, Mf })
        {
            if (Scenarios.Refusal(name, seed) != null) continue;
            var p = Build(name, seed);
            var plans = new List<Plan> { p.PlanA, p.PlanB };
            plans.AddRange(p.Actions.OfType<RestartInstanceAfterQuit>().Select(r => r.Plan));
            foreach (var plan in plans)
            {
                var back = PlanParser.Parse(PlanText.Format(plan));
                back.Role.Should().Be(plan.Role, name);
                back.Steps.Select(s => (s.Condition, s.Verb, string.Join(" ", s.Args)))
                    .Should().Equal(plan.Steps.Select(s => (s.Condition, s.Verb, string.Join(" ", s.Args))), name);
                back.DigestPath.Should().Be(plan.DigestPath, name);
                back.Sample.Should().Be(plan.Sample, name);
            }
        }
    }

    [Test]
    public void SecondColony_Plans()
    {
        var p = Build("second-colony", Mf, 9000);

        Lines(p.PlanA).Should().Equal(Lines(Build("pair-run", Mf, 9000).PlanA));
        Lines(p.PlanB).Take(5).Should().Equal("when playing do select-tile 6 12",
            "when playing do create-faction HarnessColonyB", "when playing do speed 3", "when playing do speed 3 0",
            "when playing do speed 3 colony");
        Lines(p.PlanB).Skip(5).Should().Equal("when timer >= 9000 do mark end", "when event end do quit");
        p.Actions.Should().Equal(new ConsoleAfterEvent("b", "colony", 2, "joinpoint"),
            new ConsoleAfterEvent("b", "colony", 45, "joinpoint"));
        p.Timings!.Hang.Should().Be(TimeSpan.FromSeconds(180));
        p.Timings.Paused.Should().Be(TimeSpan.FromSeconds(180));
        p.Output.Should().Be(new SeedOutput("two-colony", "mf"));
        Scenarios.DefaultTicks("second-colony").Should().Be(9000);
        Scenarios.DefaultTicks("pair-run").Should().Be(18000);
        Scenarios.PlannedMinutes("second-colony", 9000).Should().Be(8);
        Scenarios.PlannedMinutes("pair-run", 18000).Should().Be(8);
    }

    [Test]
    public void SecondColony_OutSeedOptionNamesTheOutput()
    {
        var p = Scenarios.Build(new ScenarioOptions("second-colony", Mf, RunDir, OutSeed: "other"));

        p.Output.Should().Be(new SeedOutput("other", "mf"));
        Build("pair-run", Mf).Output.Should().BeNull();
        Build("pair-run", Mf).Timings.Should().BeNull();
    }

    [Test]
    public void SecondColony_AcceptsTheMfLwSeed()
    {
        var lw = new SeedInfo("mf-lw", true, true, 11, new[] { 0 });

        Scenarios.Refusal("second-colony", lw).Should().BeNull();
        Scenarios.Build(new ScenarioOptions("second-colony", lw, RunDir, OutSeed: "two-colony-lw")).Output
            .Should().Be(new SeedOutput("two-colony-lw", "mf-lw"));
    }

    [Test]
    public void SecondColony_RefusesASeedWithoutMultifaction()
    {
        Scenarios.Refusal("second-colony", Plain).Should().Be("second-colony needs a seed with multifaction");
        var act = () => Build("second-colony", Plain);
        act.Should().Throw<ArgumentException>().WithMessage("second-colony needs a seed with multifaction*");
        Scenarios.Refusal("pair-run", Plain).Should().BeNull();
        Scenarios.Refusal("second-colony", Mf).Should().BeNull();
    }

    private static readonly SeedInfo TwoColonies = new("two", true, true, 16, new[] { 0, 1 },
        new[] { new SeedColony(16, 0), new SeedColony(17, 1) });

    // The reload that ends a join point ticked a paused map once (LoadPatch before fix/load-tick-paused), so a map that
    // is held across join points shows it. B holds its own map (map 1) after the generic speed steps at n / 4 and n / 2,
    // three console join points follow, and B resumes after the last one.
    [Test]
    public void HeldReload_HoldsBsMapAcrossThreeJoinPointsAndThenResumes()
    {
        var p = Build("held-reload", TwoColonies, 6000);

        var b = Lines(p.PlanB);
        b.Should().ContainInOrder("when timer >= 3300 do speed 0 1", "when timer >= 4500 do speed 3 1",
            "when timer >= 6000 do mark end");
        b.Should().ContainSingle(l => l.Contains("do speed 0"));
        b.Where(l => l.StartsWith("when timer >= 1500 ") || l.StartsWith("when timer >= 3000 ")).Should().HaveCount(6);
        var actions = p.Actions.Should().AllBeOfType<ConsoleAt>().Subject.ToList();
        actions.Select(a => a.Tick).Should().Equal(3600, 3900, 4200);
        actions.Should().OnlyContain(a => a.Command == "joinpoint");
        Lines(p.PlanA).Should().NotContain(l => l.Contains("do speed 0"));
        p.EndTick.Should().Be(6000);
        p.Settings.Mode.Should().Be(StandaloneDesyncCheck.Report);
        p.PlanA.DigestPath.Should().Be(Digest("a"));
        p.PlanB.DigestPath.Should().Be(Digest("b"));
    }

    [Test]
    public void HeldReload_HoldsTheMapOfTheSecondColonyWhateverItsId()
    {
        var other = new SeedInfo("two", true, true, 16, new[] { 3, 5 },
            new[] { new SeedColony(16, 3), new SeedColony(17, 5) });

        var b = Lines(Build("held-reload", other, 6000).PlanB);

        b.Should().Contain("when timer >= 3300 do speed 0 5").And.Contain("when timer >= 4500 do speed 3 5");
    }

    [Test]
    public void HeldReload_NeedsTwoColoniesWithAsyncTime()
    {
        Scenarios.Refusal("held-reload", Plain).Should().Be("held-reload needs a seed with two colonies");
        Scenarios.Refusal("held-reload", Mf).Should().Be("held-reload needs a seed with two colonies");
        Scenarios.Refusal("held-reload", new SeedInfo("sync", true, false, 16, new[] { 0, 1 },
            new[] { new SeedColony(16, 0), new SeedColony(17, 1) })).Should().NotBeNull();
        Scenarios.Refusal("held-reload", TwoColonies).Should().BeNull();
        var act = () => Build("held-reload", Mf);
        act.Should().Throw<ArgumentException>().WithMessage("held-reload needs a seed with two colonies*");
        Scenarios.DefaultTicks("held-reload").Should().Be(6000);
        Scenarios.Names.Should().Contain("held-reload");
    }

    [Test]
    public void PairRun_OnATwoColonySeed_BJoinsTheSecondColony()
    {
        var two = new SeedInfo("two", true, true, 16, new[] { 0, 1 },
            new[] { new SeedColony(16, 0), new SeedColony(17, 1) });

        var p = Build("pair-run", two);

        Lines(p.PlanB).First().Should().Be("when playing do join-faction 17");
        Lines(p.PlanA).Take(3).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do speed 3 1");
        Lines(Build("restart", two).PlanB).Should().Contain("when playing do join-faction 17")
            .And.NotContain("when playing do join-faction 16");
        Lines(Build("rejoin", two).Actions.OfType<RestartInstanceAfterQuit>().Single().Plan).First()
            .Should().Be("when playing do join-faction 17");
    }

    private static string Digest(string role) => Path.Combine(RunLayout.HarnessDir(RunDir, role), "digest.log");

    [Test]
    public void PairRun_Plans_CarryTheDigestHeaders()
    {
        var p = Build("pair-run", Plain);

        p.PlanA.DigestPath.Should().Be(Digest("a"));
        p.PlanB.DigestPath.Should().Be(Digest("b"));
        p.PlanA.Sample.Should().Be(600);
        p.PlanB.Sample.Should().Be(600);
    }

    [Test]
    public void NoDigest_LeavesTheHeadersOut()
    {
        var p = Scenarios.Build(new ScenarioOptions("pair-run", Plain, RunDir, Digest: false));

        p.PlanA.DigestPath.Should().BeNull();
        p.PlanB.DigestPath.Should().BeNull();
    }

    [Test]
    public void FaultTraceAndFaultCount_RunWithoutDigests()
    {
        foreach (var name in new[] { "fault-trace", "fault-count" })
        {
            var p = Build(name, Plain);
            p.PlanA.DigestPath.Should().BeNull(name);
            p.PlanB.DigestPath.Should().BeNull(name);
        }
    }

    [Test]
    public void FaultState_IsATickStepAt3000OnB()
    {
        var p = Build("fault-state", Plain);

        Lines(p.PlanB).Should().Equal("when tick == 3000 do fault-state", "when timer >= 4500 do speed 2",
            "when timer >= 9000 do speed 3", "when timer >= 18000 do mark end", "when event end do quit");
        Lines(p.PlanA).Should().Equal(Lines(Build("pair-run", Plain).PlanA));
    }

    [Test]
    public void Aa_SamplesEveryTickOnAAndEvery600OnB()
    {
        var p = Build("aa", Plain);

        p.PlanA.Sample.Should().Be(1);
        p.PlanB.Sample.Should().Be(600);
        p.PlanA.DigestPath.Should().Be(Digest("a"));
        p.PlanB.DigestPath.Should().Be(Digest("b"));
    }

    [Test]
    public void HookOneSided_HasADigestOnAOnly()
    {
        var p = Build("hook-one-sided", Plain);

        p.PlanA.DigestPath.Should().Be(Digest("a"));
        p.PlanB.DigestPath.Should().BeNull();
    }

    [Test]
    public void Restart_And_Rejoin_Plan2KeepsTheDigestPath()
    {
        var plan2 = Build("rejoin", Plain).Actions.OfType<RestartInstanceAfterQuit>().Single().Plan;

        plan2.DigestPath.Should().Be(Digest("b"));
        plan2.Sample.Should().Be(600);
    }

    [Test]
    public void Password_SetsHarness()
    {
        Scenarios.Build(new ScenarioOptions("pair-run", Plain, RunDir, Password: true)).Settings.Password
            .Should().Be("harness");
        Build("pair-run", Plain).Settings.Password.Should().BeNull();
    }

    [Test]
    public void UnknownScenario_Throws()
    {
        var act = () => Build("nope", Plain);
        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void SeedInfo_ReadsTheReplayZip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"seedinfo-{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                var info = ReplayInfo.Write(new ReplayInfo
                {
                    name = "Harness", playerFaction = 11, multifaction = true, asyncTime = true,
                    sections = [new ReplaySection(0, 0)]
                });
                foreach (var (entry, bytes) in new[]
                         {
                             ("info", info), ("world/000_save", new byte[] { 1 }),
                             ("maps/000_0_save", new byte[] { 1 }), ("maps/000_3_save", new byte[] { 1 })
                         })
                {
                    using var s = zip.CreateEntry(entry).Open();
                    s.Write(bytes, 0, bytes.Length);
                }
            }

            var seed = SeedInfo.FromZip("seed1", path);

            seed.Name.Should().Be("seed1");
            seed.Multifaction.Should().BeTrue();
            seed.AsyncTime.Should().BeTrue();
            seed.HostFactionId.Should().Be(11);
            seed.MapIds.Should().Equal(0, 3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Rig round 1 (B1, B4): instance B reached playing about 90 s after A on the slow laptop, so a fault at the absolute timer
    // 3,000 fired at the join (tick about 5,000) and the pause rule ended B4 before its second fault. The heal rows' faults
    // are relative to B's own first playing frame, so a slow join cannot move them past anything.
    [Test]
    public void TheHealRows_FireTheirFaultsRelativeToBsJoin()
    {
        // B's own steps before the fault are its resume watcher (the heal rows keep B's speed on every seed).
        Lines(Build("fault-heal", Plain).PlanB).First(l => l.Contains("fault-count")).Should().Be("when timer += 3000 do fault-count");
        // The second fault is not a `timer +=` step: that counts from the previous step, and the speed steps between the two
        // faults would move it. fault-count-later waits for the first fault's timer plus the distance (11,000 - 3,000).
        var twice = Lines(Build("fault-heal-twice", Plain).PlanB).Where(l => l.Contains("fault-count")).ToList();
        twice.Should().Equal("when timer += 3000 do fault-count",
            $"when playing do fault-count-later {Scenarios.SecondFaultTimer - 3000}");
        // The run is long enough for both faults and the judge window after a join about 5,000 timers late.
        Scenarios.DefaultTicks("fault-heal-twice").Should().BeGreaterThanOrEqualTo(Scenarios.SecondFaultTimer + 5000 + 3000 + 3000);
        Scenarios.DefaultTicks("fault-heal").Should().Be(18000);
        // The rows that need no heal keep the absolute timer: they passed on the slow rig.
        Lines(Build("fault-count", Plain).PlanB).First().Should().Be("when timer >= 3000 do fault-count");
    }
}

