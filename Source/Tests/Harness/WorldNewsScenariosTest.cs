using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The rows WM1, WM2, WM2b and WM5 of the world news lane (design-world-messages-r2 section 8.3): their plans, the
/// checks after the caravan's arrival, the checkpoint, A's return, and WM5's world condition and History view checks.
[TestFixture]
public class WorldNewsScenariosTest
{
    private const string RunDir = "/runs/r";

    // A two-colony-trade seed that opens at timer 39,000, so every timer and tick condition moves by that much.
    private const int Start = 39000;

    // The world's game tick the seed was saved at (tickManager/ticksGame of its world/000_save): every run on the seed
    // starts there, and the caravan rows count only the archive entries created at or after it.
    private const int SeedTick = 218542;

    private static readonly SeedInfo Trade = new("two-colony-trade", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(17, 1)], Start, SeedTick);

    // The caravan rows WM1, WM2 and WM2b.
    private static readonly string[] Rows = ["world-news", "world-news-away", "world-news-replay"];

    // WM5: world-wide news in the History view.
    private const string Wide = "world-news-wide";

    private static readonly string[] AllRows = [.. Rows, Wide];

    private static Dictionary<string, string> FactValues() => new()
    {
        ["aFaction"] = "16", ["bFaction"] = "17", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "7", ["bTile"] = "9",
        ["caravan"] = "21"
    };

    private static ScenarioPlan Build(string name, SeedInfo? seed = null, SeedFacts? facts = null,
        int checkpoints = 0, string? devMode = null, bool debugMode = false) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? Trade, RunDir, Scenarios.DefaultTicks(name),
            Facts: facts ?? new SeedFacts(FactValues()), Checkpoints: checkpoints, DevMode: devMode,
            DebugMode: debugMode));

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s =>
                $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    private static IEnumerable<Plan> ProcessPlans(ScenarioPlan p)
    {
        yield return p.PlanA;
        yield return p.PlanB;
        foreach (var restart in p.Actions.OfType<RestartInstanceAfterQuit>())
            yield return restart.Plan;
    }

    private const string AHomeCheck = "do expect-archive 16 message caravan:21 1 since:218542";
    private const string SpectatorCheck =
        "when playing do expect-archive $spectators message caravan:21 0 0 since:218542";

    [Test]
    public void Names_AreRegistered()
    {
        WorldNewsScenarios.Names.Should().Equal(AllRows);
        foreach (var name in AllRows)
        {
            Scenarios.AllNames.Should().Contain(name);
            Scenarios.Names.Should().NotContain(name);
        }
        foreach (var name in Rows)
        {
            Scenarios.DefaultTicks(name).Should().Be(24000, name);
            Scenarios.NeedsDebugMode(name).Should().BeFalse(name);
        }

        Scenarios.DefaultTicks(Wide).Should().Be(18000);
        Scenarios.NeedsDebugMode(Wide).Should().BeTrue();
    }

    [Test]
    public void EveryPlan_ParsesBack()
    {
        foreach (var name in AllRows)
            foreach (var plan in ProcessPlans(Build(name)))
            {
                var text = PlanText.Format(plan);
                PlanText.Format(PlanParser.Parse(text)).Should().Be(text, name);
            }
    }

    [Test]
    public void EveryExpectArchiveStep_Parses()
    {
        foreach (var name in Rows)
        {
            var steps = ProcessPlans(Build(name)).SelectMany(p => p.Steps).Where(s => s.Verb == "expect-archive")
                .ToList();
            steps.Should().HaveCount(4, name);
            foreach (var step in steps)
            {
                var args = step.Args.Select(a => a.Replace("$spectators", "17")).ToList();
                var parse = () => ArchiveCheck.Parse(args);
                parse.Should().NotThrow(name + ": " + string.Join(" ", step.Args));
                ArchiveCheck.Parse(args).Since.Should().Be(SeedTick, name + ": " + string.Join(" ", step.Args));
            }
        }
    }

    // A229: the seed two-colony-trade already holds a spectator message on the caravan (tick 88758), so an unbounded
    // count reads 1 on any build. Both checks of every role count from the seed's tick, A's return included: A2 joins
    // after the arrival, so a bound taken when a role starts to play would leave the arrival out.
    [Test]
    public void EveryExpectArchiveStep_CountsFromTheSeedsTick()
    {
        var other = Trade with { StartTick = 5000 };
        foreach (var name in Rows)
        {
            var args = ProcessPlans(Build(name, other)).SelectMany(p => p.Steps)
                .Where(s => s.Verb == "expect-archive").Select(s => s.Args[^1]).ToList();
            args.Should().HaveCount(4, name).And.OnlyContain(a => a == "since:5000", name);
        }
    }

    [Test]
    public void ASeedWithoutItsTick_IsRefusedByTheCaravanRows()
    {
        var noTick = Trade with { StartTick = null };
        foreach (var name in Rows)
        {
            var text = $"{name} needs the seed's start tick (tickManager/ticksGame of its world/000_save), " +
                       "which seed two-colony-trade lacks";
            Scenarios.Refusal(name, noTick).Should().Be(text);
            var build = () => Build(name, noTick);
            build.Should().Throw<ArgumentException>().Where(e => e.Message.StartsWith(text));
        }

        Scenarios.Refusal(Wide, noTick).Should().BeNull();
        Build(Wide, noTick, debugMode: true).PlanB.Steps.Should().NotBeEmpty();
    }

    // The tick is the one archive-census prints for the seed (its T): tickManager/ticksGame of world/000_save.
    [Test]
    public void SeedInfo_FromZip_ReadsTheWorldsTickAsCensusDoes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mp-world-news-tick-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var save = "<savegame><meta><gameVersion>1.6</gameVersion></meta><game>" +
                       "<currentMapIndex>0</currentMapIndex><info><realPlayTimeInteracting>1</realPlayTimeInteracting>" +
                       "</info><tickManager><ticksGame>218542</ticksGame><gameStartAbsTick>1</gameStartAbsTick>" +
                       "</tickManager><world><mpWorldComp><timer>36467</timer></mpWorldComp></world></game></savegame>";
            var zipPath = Path.Combine(dir, "seed.zip");
            WriteZip(zipPath, ("info", SavedFixture.Info(36467, 36467, 16)),
                ("world/000_save", System.Text.Encoding.UTF8.GetBytes(save)));

            SeedInfo.FromZip("two-colony-trade", zipPath).StartTick.Should().Be(SeedTick);
            var census = new StringWriter();
            HarnessMain.Run(["archive-census", zipPath, "--root", dir], census).Should().Be(ExitCodes.Pass);
            census.ToString().Should().StartWith($"dump {zipPath} tick={SeedTick} timer=36467");

            // A zip without a world save, or with one that is no save text, has no tick.
            var bare = Path.Combine(dir, "bare.zip");
            WriteZip(bare, ("info", SavedFixture.Info(36467, 36467, 16)));
            SeedInfo.FromZip("x", bare).StartTick.Should().BeNull();
            var junk = Path.Combine(dir, "junk.zip");
            WriteZip(junk, ("info", SavedFixture.Info(36467, 36467, 16)), ("world/000_save", [1, 2, 3]));
            SeedInfo.FromZip("x", junk).StartTick.Should().BeNull();
            var noTicks = Path.Combine(dir, "noticks.zip");
            WriteZip(noTicks, ("info", SavedFixture.Info(36467, 36467, 16)),
                ("world/000_save", System.Text.Encoding.UTF8.GetBytes("<savegame><game><world /></game></savegame>")));
            SeedInfo.FromZip("x", noTicks).StartTick.Should().BeNull();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void WriteZip(string path, params (string Name, byte[] Bytes)[] entries)
    {
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(bytes, 0, bytes.Length);
        }
    }

    [Test]
    public void WorldNews_ChecksBothRolesAfterTheirHome()
    {
        var p = Build("world-news");

        var a = Lines(p.PlanA);
        a.Should().ContainInOrder("when playing do bind-spectators", "when playing do caravan-goto 21 7",
            "when playing do wait-caravan 21 7 home", "when event home do mark home",
            "when timer += 120 " + AHomeCheck, SpectatorCheck);
        a.Should().Contain("when playing do resume-paused 0 3").And.Contain("when playing do resume-paused 1 3");
        ChecksFollowTheMark(a, "home");

        var b = Lines(p.PlanB);
        b[0].Should().Be("when playing do join-faction 17");
        b.Should().ContainInOrder("when playing do speed 3", "when playing do bind-spectators",
            "when playing do wait-caravan 21 7 home", "when event home do mark home",
            "when timer += 120 " + AHomeCheck, SpectatorCheck);
        b.Should().NotContain(l => l.Contains("caravan-goto"));
        ChecksFollowTheMark(b, "home");

        foreach (var lines in new[] { a, b })
            lines[^2..].Should().Equal($"when timer >= {Start + 24000} do mark end", "when event end do quit");
        p.Actions.Should().BeEmpty();
        p.ClientSaveOnQuit.Should().Be("Never");
        p.Settings.Multifaction.Should().BeTrue();
        p.Settings.AsyncTime.Should().BeTrue();
        p.Settings.DebugMode.Should().BeFalse();
        p.Settings.AutosaveInterval.Should().Be(0f);
    }

    // The mark on the arrival's signal, then the two checks right after it: the timer += counts from the mark.
    private static void ChecksFollowTheMark(string[] lines, string signal)
    {
        var at = Array.IndexOf(lines, $"when event {signal} do mark home");
        at.Should().BeGreaterThan(0);
        lines[at + 1].Should().Be("when timer += 120 " + AHomeCheck);
        lines[at + 2].Should().Be(SpectatorCheck);
    }

    [Test]
    public void WorldNews_ComparesACheckpoint()
    {
        var p = Build("world-news");

        p.CheckpointTicks.Should().Equal(Start + 21000);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            Lines(plan).Where(l => l.Contains("savehash")).Should()
                .Equal($"when tick == {Start + 21000} do savehash xml");
            plan.DigestPath.Should().NotBeNull();
        }

        Scenarios.CheckpointTimers("world-news", Trade, 0, 24000, p.CheckpointTicks).Should().Equal(Start + 21000);
    }

    [Test]
    public void Away_ReturnsAAfterAQuitSave()
    {
        var p = Build("world-news-away");

        var a = Lines(p.PlanA);
        a.Should().ContainInOrder("when playing do caravan-goto 21 7", "when timer += 300 do quit-save",
            "when menu do quit");
        a[^1].Should().Be("when menu do quit");
        a.Should().NotContain(l => l.Contains("wait-caravan") || l.Contains("expect-archive"));

        var restarts = p.Actions.OfType<RestartInstanceAfterQuit>().ToList();
        restarts.Should().ContainSingle();
        restarts[0].Role.Should().Be("a");
        restarts[0].DelaySeconds.Should().Be(300);
        restarts[0].AfterExitOf.Should().BeNull();
        restarts[0].AfterPlayingOf.Should().BeNull();
        var a2 = Lines(restarts[0].Plan);
        a2[0].Should().Be("when playing do join-faction 16");
        a2.Should().ContainInOrder("when playing do speed 3", "when playing do bind-spectators",
            "when timer += 600 " + AHomeCheck, SpectatorCheck, $"when timer >= {Start + 24000} do mark end",
            "when event end do quit");
        var check = Array.IndexOf(a2, "when timer += 600 " + AHomeCheck);
        a2[check - 1].Should().Be("when playing do bind-spectators");
        a2[check + 1].Should().Be(SpectatorCheck);
        restarts[0].Plan.Role.Should().Be("a");
        restarts[0].Plan.DigestPath.Should().NotBeNull();

        var b = Lines(p.PlanB);
        b[0].Should().Be("when playing do join-faction 17");
        b.Should().ContainInOrder("when playing do speed 3", "when playing do speed 3 0", "when playing do speed 3 1",
            "when playing do bind-spectators", "when playing do wait-caravan 21 7 caravan",
            "when event caravan do mark home", "when timer += 120 " + AHomeCheck, SpectatorCheck,
            $"when timer >= {Start + 24000} do mark end", "when event end do quit");
        ChecksFollowTheMark(b, "caravan");
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.CheckpointTicks.Should().BeNull();
    }

    [Test]
    public void Away_JoinsPointAfterBsCaravanEvent()
    {
        var p = Build("world-news-away");

        p.Actions.OfType<ConsoleAfterEvent>().Should().Equal(new ConsoleAfterEvent("b", "caravan", 2, "joinpoint"));
        p.Actions.OfType<ConsoleAt>().Should().BeEmpty();
    }

    [Test]
    public void Replay_HasNoConsoleJoinPoint()
    {
        var away = Build("world-news-away");
        var p = Build("world-news-replay");

        p.Actions.OfType<ConsoleAfterEvent>().Should().BeEmpty();
        p.Actions.OfType<ConsoleAt>().Should().BeEmpty();
        var restart = p.Actions.OfType<RestartInstanceAfterQuit>().Should().ContainSingle().Subject;
        restart.Role.Should().Be("a");
        restart.DelaySeconds.Should().Be(300);
        Lines(restart.Plan).Should().Equal(Lines(away.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan));
        Lines(p.PlanA).Should().Equal(Lines(away.PlanA));
        Lines(p.PlanB).Should().Equal(Lines(away.PlanB));
        p.ClientSaveOnQuit.Should().Be("WhenLast");
    }

    [Test]
    public void ASeedWithoutMultifaction_IsRefused()
    {
        var noMultifaction = Trade with { Multifaction = false };
        var oneColony = Trade with { Colonies = [new SeedColony(16, 0)] };
        var noAsync = Trade with { AsyncTime = false };
        foreach (var name in AllRows)
            foreach (var seed in new[] { noMultifaction, oneColony, noAsync })
            {
                var text = $"{name} needs a seed with async time, multifaction and two colonies";
                Scenarios.Refusal(name, seed).Should().Be(text);
                var build = () => Build(name, seed);
                build.Should().Throw<ArgumentException>().Where(e => e.Message.StartsWith(text));
            }

        Scenarios.Refusal("world-news", Trade).Should().BeNull();
    }

    [Test]
    public void AMissingFact_IsRefused()
    {
        var values = FactValues();
        values.Remove("caravan");
        var facts = new SeedFacts(values);

        foreach (var name in Rows)
        {
            WorldNewsScenarios.MissingFact(name, facts).Should().Be("caravan");
            Scenarios.FactsRefusal(name, Trade, facts).Should()
                .Be($"seed two-colony-trade has no fact caravan (the scenario {name} reads it): " +
                    "run facts <run folder> two-colony-trade");
            var build = () => Build(name, facts: facts);
            build.Should().Throw<ArgumentException>().Where(e => e.Message.Contains("caravan"));
        }

        WorldNewsScenarios.MissingFact("world-news", null).Should().Be("aFaction");
        WorldNewsScenarios.MissingFact("world-news", new SeedFacts(FactValues())).Should().BeNull();
        WorldNewsScenarios.MissingFact("pair-run", null).Should().BeNull();
        Scenarios.FactsRefusal("world-news", Trade, new SeedFacts(FactValues())).Should().BeNull();
    }

    [Test]
    public void TheCheckpointsAndDevModeFlags_AreRefused()
    {
        foreach (var name in AllRows)
        {
            var checkpoints = () => Build(name, checkpoints: 3000);
            checkpoints.Should().Throw<ArgumentException>()
                .Where(e => e.Message.StartsWith($"--checkpoints does not apply to {name}"));
            var devMode = () => Build(name, devMode: "a");
            devMode.Should().Throw<ArgumentException>()
                .Where(e => e.Message.StartsWith($"--devmode does not apply to {name}"));
        }
    }

    // The run command refuses the two flags before any slot, port or process: the rig builds the plan without a catch.
    [Test]
    public void TheRunCommand_RefusesTheCheckpointsAndDevModeFlags()
    {
        var root = Path.Combine(Path.GetTempPath(), "mp-world-news-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var name in Rows)
            {
                var (code, text) = RunIn(root, "run", name, "--checkpoints", "6000");
                code.Should().Be(3, text);
                text.Should().Contain($"--checkpoints does not apply to {name}");
                (code, text) = RunIn(root, "run", name, "--devmode", "a");
                code.Should().Be(3, text);
                text.Should().Contain($"--devmode does not apply to {name}");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // WM5 needs the server's debug mode for its debug tree command; the run command refuses the row without the flag,
    // and with it still refuses --checkpoints and --devmode.
    [Test]
    public void TheRunCommand_NeedsDebugModeForWide()
    {
        var root = Path.Combine(Path.GetTempPath(), "mp-world-news-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (code, text) = RunIn(root, "run", Wide);
            code.Should().Be(3, text);
            text.Should().Contain($"{Wide} needs --debugmode");
            (code, text) = RunIn(root, "run", Wide, "--debugmode", "--checkpoints", "6000");
            code.Should().Be(3, text);
            text.Should().Contain($"--checkpoints does not apply to {Wide}");
            (code, text) = RunIn(root, "run", Wide, "--debugmode", "--devmode", "a");
            code.Should().Be(3, text);
            text.Should().Contain($"--devmode does not apply to {Wide}");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // WM5: B, viewing no map, adds the condition Aurora to the world through the debug tree's "Add Game Condition..."
    // (A229: the incident Aurora cannot take the world in multiplayer, GameConditionIncidentTargetPatch); A has viewed
    // no map since it started playing. Each role watches the world's Aurora condition and checks its History view 120
    // timers after the condition ended.
    private const string WideCheck = "when timer += 120 do expect-news view message text:aurora 1";

    // The baseline before the fire: "Aurora" is also an animal name and a seed may hold an earlier aurora.
    private const string WideBaseline = "when playing do expect-news view message text:aurora 0 0";

    [Test]
    public void Wide_AWatchesInTheWorldViewAndChecksAfterTheEnd()
    {
        var p = Build(Wide, debugMode: true);

        Lines(p.PlanA).Should().Equal(
            "when playing do speed 3", "when playing do speed 3 0", "when playing do speed 3 1",
            "when playing do resume-paused 0 3", "when playing do resume-paused 1 3",
            "when playing do wait-condition Aurora ended", "when playing do world-view nomap", WideBaseline,
            "when event ended do mark ended", WideCheck,
            $"when timer >= {Start + 18000} do mark end", "when event end do quit");
    }

    [Test]
    public void Wide_BAddsTheConditionViewingNoMapAndChecksAfterTheEnd()
    {
        var p = Build(Wide, debugMode: true);

        Lines(p.PlanB).Should().Equal(
            "when playing do devmode 1", "when playing do join-faction 17",
            "when playing do speed 3", "when playing do speed 3 0", "when playing do speed 3 1",
            "when playing do wait-condition Aurora ended", "when playing do world-view nomap", WideBaseline,
            "when timer += 300 do world-condition Aurora 2500",
            "when event ended do mark ended", WideCheck,
            $"when timer >= {Start + 18000} do mark end", "when event end do quit");
    }

    [Test]
    public void Wide_RunsWithDebugModeAndNoActions()
    {
        var p = Build(Wide, debugMode: true);

        p.Settings.DebugMode.Should().BeTrue();
        p.Settings.Multifaction.Should().BeTrue();
        p.Settings.AsyncTime.Should().BeTrue();
        p.Settings.AutosaveInterval.Should().Be(0f);
        p.Actions.Should().BeEmpty();
        p.ClientSaveOnQuit.Should().Be("Never");
        p.CheckpointTicks.Should().BeNull();
        p.PlanA.DigestPath.Should().NotBeNull();
        p.PlanB.DigestPath.Should().NotBeNull();
    }

    [Test]
    public void Wide_EveryExpectNewsStep_Parses()
    {
        var steps = ProcessPlans(Build(Wide, debugMode: true)).SelectMany(p => p.Steps)
            .Where(s => s.Verb == "expect-news").ToList();

        // Per role: the baseline (0 to 0) before the fire, then the check (1 or more) after the end.
        var aurora = new NewsMatch("text", "aurora", 0);
        steps.Select(s => ArchiveCheck.ParseNews(s.Args.ToList())).Should().Equal(
            new NewsCheckArgs(NewsSource.View, ArchiveKind.Message, aurora, 0, 0),
            new NewsCheckArgs(NewsSource.View, ArchiveKind.Message, aurora, 1, null),
            new NewsCheckArgs(NewsSource.View, ArchiveKind.Message, aurora, 0, 0),
            new NewsCheckArgs(NewsSource.View, ArchiveKind.Message, aurora, 1, null));
    }

    [Test]
    public void Wide_ReadsOnlyBsFaction()
    {
        var values = FactValues();
        values.Remove("caravan");
        WorldNewsScenarios.MissingFact(Wide, new SeedFacts(values)).Should().BeNull();
        values.Remove("bFaction");
        WorldNewsScenarios.MissingFact(Wide, new SeedFacts(values)).Should().Be("bFaction");
        WorldNewsScenarios.MissingFact(Wide, null).Should().Be("bFaction");
    }

    private static (int Code, string Text) RunIn(string root, params string[] args)
    {
        var output = new StringWriter();
        var code = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(root).ToArray()), output);
        return (code, output.ToString());
    }
}
