using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The two rig rows of R1 lane I (I-report section 8): a queued map incident runs only in its own map's tick
/// (R-INCIDENT-OWNTICK, `incident-owntick`) and waits while its map is held (R-INCIDENT-HELD, `incident-held`). They
/// pin each row's seed, facts, the verbs it sends (`queue-incident`) and the reads it checks (`queue`, `map-ticks`).
[TestFixture]
public class IncidentRowsTest
{
    private const string RunDir = "/runs/r";
    private const int Start = 39000;
    private const string OwnTick = "incident-owntick", Held = "incident-held";
    private const string Count = "18:ResourcePodCrash";

    private static SeedInfo SeedNamed(string name) => new(name, true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static Dictionary<string, string> FactValues() => new()
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1",
    };

    private static ScenarioPlan Build(string name, SeedInfo? seed = null, Dictionary<string, string>? facts = null) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? SeedNamed("dlc-two-colony"), RunDir,
            Scenarios.DefaultTicks(name), Facts: new SeedFacts(facts ?? FactValues()), DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    private static int T(int timer) => Start + timer;

    // ---- the rows' frame ----

    [Test]
    public void BothRows_AreRegistered_OnTheDlcSeed_WithTheBaseFacts()
    {
        foreach (var name in new[] { OwnTick, Held })
        {
            Scenarios.AllNames.Should().Contain(name);
            DlcScenarios.SeedOf(name).Should().Be("dlc-two-colony", name);
            Scenarios.NeedsDebugMode(name).Should().BeTrue(name);
            DlcScenarios.NeedsUnsafeActions(name).Should().BeFalse(name);
            DlcScenarios.Required[name].Should().Equal(["aFaction", "bFaction", "aMap", "bMap"], name);
            DlcScenarios.MissingFact(name, new SeedFacts(new Dictionary<string, string> { ["aFaction"] = "16" }))
                .Should().Be("bFaction", name);
            Build(name).Name.Should().Be(name);
            var other = () => Build(name, SeedNamed("dlc-day6"));
            other.Should().Throw<ArgumentException>().WithMessage($"{name} runs on the seed dlc-two-colony*");
        }

        Scenarios.DefaultTicks(OwnTick).Should().Be(12000);
        Scenarios.DefaultTicks(Held).Should().Be(18000);
        DlcScenarios.QueuedDef.Should().Be("ResourcePodCrash");
        DlcScenarios.QueueDelay.Should().Be(600);
    }

    [Test]
    public void BothRows_WithoutBsMapFact_AreRefused()
    {
        var facts = FactValues();
        facts.Remove("bMap");
        foreach (var name in new[] { OwnTick, Held })
        {
            var act = () => Build(name, facts: facts);
            act.Should().Throw<ArgumentException>().WithMessage($"{name} reads the fact bMap*");
        }
    }

    // ---- R-INCIDENT-OWNTICK ----

    // B pauses its own map 1,200 timers before A queues; A queues for B's map from the world's command context and
    // reads the queue and both clocks; B resumes 300 timers after the last check that the entry still waits.
    [Test]
    public void OwnTick_BPausesItsMap_ThenAQueuesForBsMap()
    {
        var p = Build(OwnTick);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);

        b.Should().Contain($"timer >= {T(2400)} speed 0 1");
        a.Should().ContainInOrder(
            $"timer >= {T(3600)} expect-read map-ticks 0 *",
            "playing expect-read map-ticks 1 *",
            "playing queue-incident 18 1 600 ResourcePodCrash");
        b.Should().NotContain(l => l.Contains("queue-incident"), "only A queues");
        a.Count(l => l.Contains("queue-incident")).Should().Be(1);

        // B's map is held at speed 0 on purpose, so A's resume watcher leaves it alone; A's own map keeps its own.
        a.Should().NotContain(l => l.StartsWith("playing resume-paused 1 "));
        a.Should().Contain(l => l.StartsWith("playing resume-paused 0 "));

        var resume = b.FindIndex(l => l.StartsWith($"timer >= {T(6900)} speed ") && l.EndsWith(" 1"));
        resume.Should().BeGreaterThan(-1, "B resumes its map at ActAt + 3,300");
        b[resume].Should().NotBe($"timer >= {T(6900)} speed 0 1");
    }

    // Both roles read the queue at the same timers: the entry waits after the queue and still waits 3,000 timers later,
    // when A's clock has run far past its fire tick; only then does a watcher wait for it to go.
    [Test]
    public void OwnTick_BothRoles_CheckTheEntryWaits_ThenWaitForTheFireOnBsClock()
    {
        var p = Build(OwnTick);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var lines = Lines(plan);
            lines.Should().ContainInOrder(
                $"timer >= {T(3900)} expect-read queue {Count} 1",
                "playing expect-read queue 18 *",
                $"timer >= {T(6600)} expect-read queue {Count} 1",
                "playing expect-read map-ticks 0 *",
                "playing expect-read map-ticks 1 *",
                $"playing wait-read queue {Count} 0 fired",
                "event fired expect-read map-ticks 1 *",
                "playing expect-read queue 18 *");
            lines.Count(l => l.Contains("wait-read queue")).Should().Be(1, plan.Role);
        }

        // The watcher starts after the last "still waits" check, so an entry that is not queued yet cannot match it.
        var b = Lines(p.PlanB);
        b.FindIndex(l => l.Contains("wait-read queue")).Should()
            .BeGreaterThan(b.FindIndex(l => l.StartsWith($"timer >= {T(6900)} speed ")));
    }

    // R6: both roles keep the entry's fire tick F, and at the end A's clock must be past F and B's below it, so a run in
    // which A's clock is not past F fails its check instead of passing without testing the skip.
    [Test]
    public void OwnTick_BothRolesKeepTheFireTick_AndCompareTheirClocksWithIt()
    {
        var p = Build(OwnTick);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        a.Should().ContainInOrder(
            $"timer >= {T(3900)} expect-read queue {Count} 1",
            $"playing expect-read queue-fire {Count} *>fireAt",
            $"timer >= {T(6600)} expect-read queue {Count} 1",
            "playing expect-read map-ticks 1 *",
            "playing expect-read map-ticks 0 >$fireAt");
        b.Should().ContainInOrder(
            $"timer >= {T(3900)} expect-read queue {Count} 1",
            $"playing expect-read queue-fire {Count} *>fireAt",
            $"timer >= {T(6600)} expect-read queue {Count} 1",
            "playing expect-read map-ticks 1 *",
            "playing expect-read map-ticks 1 <$fireAt");
        a.Should().NotContain(l => l.Contains("<$fireAt"));
        b.Should().NotContain(l => l.Contains(">$fireAt"));
        // B resumes its map only after its own compare, so its clock is still paused below F when it reads.
        b.FindIndex(l => l.Contains("<$fireAt")).Should()
            .BeLessThan(b.FindIndex(l => l.StartsWith($"timer >= {T(6900)} speed ")));
    }

    // ---- R-INCIDENT-HELD ----

    [Test]
    public void Held_QueuesWhileBIsAway_AndHashesBsHeldMapAroundIt()
    {
        var p = Build(Held);
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
        p.HeldHashes.Should().ContainSingle().Which.Should()
            .Be(new HeldHash("a", 1, T(7200), T(9000), Required: true));
        p.Actions.OfType<ConsoleAt>().Where(c => c.Command == "joinpoint").Should()
            .Equal(new ConsoleAt(T(6600), "joinpoint"), new ConsoleAt(T(8400), "joinpoint"));
        p.Actions.OfType<RestartInstanceAfterQuit>().Should().ContainSingle(r => r.Role == "b");

        var b = Lines(p.PlanB);
        b.Should().ContainInOrder($"timer >= {T(6000)} quit-save", "menu quit");
        b.Should().NotContain(l => l.Contains("queue"));

        var a = Lines(p.PlanA);
        a.Should().ContainInOrder(
            $"tick == {T(7200)} savehash xml",
            $"timer >= {T(7500)} queue-incident 18 1 600 ResourcePodCrash",
            $"timer >= {T(7800)} expect-read queue {Count} 1",
            "playing expect-read queue 18 *>waiting",
            $"tick == {T(9000)} savehash xml",
            $"timer >= {T(9300)} expect-read queue {Count} 1",
            "playing expect-read queue 18 $waiting",
            $"playing wait-read queue {Count} 0 fired",
            "event fired expect-read map-ticks 1 *",
            "playing expect-read queue 18 *",
            "event fired mark settled");
        a.Count(l => l.Contains("queue-incident")).Should().Be(1);
    }

    // R1Q 3.1: with the 8,400 join point alone the held hash pair spanned the first reload of the held map, which sets
    // pawn fields only a map tick clears (lifeStageChange, recentMemory.lastLightTick), so maps/1/things differed and
    // the verdict's H4 skipped the pair. As offline-hold, a join point after B's leave pause and before the first hash
    // makes both hashes reloaded states with a reload between them, so H4 compares the pair.
    [Test]
    public void Held_JoinPoints_BracketTheHeldHashes_AsH4Needs()
    {
        var p = Build(Held);
        var hash = p.HeldHashes!.Single();
        var quit = p.PlanB.Steps.Single(s => s.Verb == "quit-save").Condition.Number;
        var joins = p.Actions.OfType<ConsoleAt>().Where(c => c.Command == "joinpoint").Select(c => c.Tick).ToList();
        joins.Should().Contain(t => t > quit && t < hash.TickA, "a reload after the leave and before the first hash");
        joins.Should().Contain(t => t > hash.TickA && t < hash.TickB, "a reload between the hashes");
        // The queue readings still bracket the join point that carries the entry.
        joins.Should().Contain(t => t > T(7800) && t < T(9300));
    }

    // The hold check over HELD's own schedule (pause 4 timers after B's quit save, each console join point taken 100
    // timers after its step, B back at 10,500): the pair is judged, equal hashes pass, a changed map 1 element fails.
    // Without the 6,600 join point (R1Q's frame) the pair cannot be judged; it is required, so it is missing (the run
    // inconclusive) where it used to be skipped and the run passed.
    [TestCase(true, true, null)]
    [TestCase(true, false, "H4: maps/1/things differs")]
    [TestCase(false, true, null)]
    public void Held_HoldCheck_JudgesTheHeldHashes(bool withEarlyJoinPoint, bool equal, string? violation)
    {
        var p = Build(Held);
        var joins = p.Actions.OfType<ConsoleAt>().Where(c => c.Command == "joinpoint").Select(c => c.Tick)
            .Where(t => withEarlyJoinPoint || t != T(6600)).ToList();
        var result = HoldCheck.Of(HeldRun(p, joins, equal));

        if (!withEarlyJoinPoint)
        {
            result.Violations.Should().BeEmpty();
            result.Skipped.Should().NotContain(s => s.StartsWith("H4", StringComparison.Ordinal));
            result.Missing.Should().ContainSingle().Which.Should()
                .Be($"H4 missing: held hash of a for map 1 at {T(7200)} and {T(9000)} lacks a join point reload " +
                    "before and between them, and the row requires the pair");
            return;
        }
        result.Skipped.Should().NotContain(s => s.StartsWith("H4", StringComparison.Ordinal));
        result.Missing.Should().BeEmpty();
        if (violation == null)
            result.Violations.Should().BeEmpty();
        else
            result.Violations.Should().ContainSingle().Which.Should().StartWith(violation);
    }

    // M-7: B's return is wall-clock driven. R1Q's HELD came back about 1,500 timers after the 9,000 hash. A return
    // before the second hash leaves the pair outside the absence: missing, so the run is inconclusive, never a pass.
    [Test]
    public void Held_BBackBeforeTheSecondHash_IsMissing()
    {
        var p = Build(Held);
        var joins = p.Actions.OfType<ConsoleAt>().Where(c => c.Command == "joinpoint").Select(c => c.Tick).ToList();
        var result = HoldCheck.Of(HeldRun(p, joins, equalHashes: true, backAt: T(8800)));
        result.Violations.Should().BeEmpty();
        result.Missing.Should().ContainSingle().Which.Should()
            .Be($"H4 missing: held hash of a for map 1 at {T(7200)} and {T(9000)} lies outside the absence of the " +
                "colony, and the row requires the pair");
    }

    private static HoldFacts HeldRun(ScenarioPlan p, List<int> joinSteps, bool equalHashes, int? backAt = null)
    {
        var t0 = new DateTime(2026, 11, 26, 3, 0, 0, DateTimeKind.Utc);
        int left = T(6000), paused = T(6004), back = backAt ?? T(10500), resume = back + 600,
            end = T(18000);
        int Map1(int t) => t <= paused ? t : t < resume ? paused : paused + (t - resume);
        List<string> Lines(int from, int to)
        {
            var lines = new List<string>();
            for (var t = from; t <= to; t += 100)
                lines.Add($"t={t} w=1:2 m0={t}:5 m1={Map1(t)}:7");
            return lines;
        }
        HarnessEvent Playing(int timer) => HarnessEvent.Create(t0, "playing", ("timer", timer.ToString()));
        var connecting = HarnessEvent.Create(t0, "connecting");

        var server = new List<string> { $"Offline: sent a pause for map 1 of faction 18 at tick {paused} (hold)." };
        server.AddRange(joinSteps.Select(t => $"Join point started at tick {t + 100} by HarnessA."));
        var hash = p.HeldHashes!.Single();
        IReadOnlyList<KeyValuePair<string, string>> Sha(int tick) =>
        [
            new("maps/1/things", equalHashes || tick == hash.TickA ? "aa" : "bb"),
            new("maps/1/compressedPlantsDeflate", "cc"),
            new("maps/0/things", tick.ToString()),
        ];
        return new HoldFacts(
            new Dictionary<string, IReadOnlyList<string>>
            {
                ["a"] = Lines(T(0), T(16000)),
                ["b"] = Lines(T(0), left).Concat(Lines(back, T(16000))).ToList(),
            },
            server,
            new Dictionary<string, IReadOnlyList<HarnessEvent>>
            {
                ["a"] = [connecting, Playing(T(100))],
                ["b"] = [connecting, Playing(T(100)), HarnessEvent.Create(t0, "done"), connecting, Playing(back)],
            },
            new Dictionary<string, IReadOnlyList<int>> { ["a"] = [0], ["b"] = [1] },
            new Dictionary<string, IReadOnlyList<int>> { ["b"] = [resume] },
            end, p.HeldHashes!, (role, tick) => role == "a" ? Sha(tick) : null);
    }

    // B's return plan watches for the fire too, on its own map's clock, after it has joined its colony again.
    [Test]
    public void Held_BsReturn_WaitsForTheFireOnItsMap()
    {
        var p = Build(Held);
        var b2 = Lines(p.Actions.OfType<RestartInstanceAfterQuit>().Single().Plan);
        b2.Should().ContainInOrder(
            "playing join-faction 18",
            "playing mark start",
            $"playing wait-read queue {Count} 0 fired",
            "event fired expect-read map-ticks 1 *",
            "playing expect-read queue 18 *",
            $"timer >= {T(18000 - 120)} expect-no-error");
    }

    // ---- R-INCIDENT-ROUTE ----

    private const string Route = "incident-route";

    [Test]
    public void IncidentRoute_ReadsTheSpectatorsQueue()
    {
        Scenarios.AllNames.Should().Contain(Route);
        DlcScenarios.SeedOf(Route).Should().Be("dlc-two-colony");
        DlcScenarios.Required[Route].Should().Equal(["aFaction", "bFaction", "aMap", "bMap"]);
        Scenarios.DefaultTicks(Route).Should().Be(24000);
        Scenarios.NeedsDebugMode(Route).Should().BeTrue();
        DlcScenarios.NeedsUnsafeActions(Route).Should().BeFalse();
        var other = () => Build(Route, SeedNamed("dlc-day6"));
        other.Should().Throw<ArgumentException>().WithMessage($"{Route} runs on the seed dlc-two-colony*");

        var p = Build(Route);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            Lines(plan).Should().ContainInOrder(
                $"timer >= {T(3600)} expect-read queue spectator *",
                $"timer >= {T(4200)} expect-read queue spectator:HarbingerTreeSpawn 0",
                "playing expect-read queue 16:HarbingerTreeSpawn 2",
                "playing expect-read queue 18:HarbingerTreeSpawn 2",
                $"timer >= {T(24000 - 120)} expect-read queue spectator:HarbingerTreeSpawn 0",
                "playing expect-read queue 16 *",
                "playing expect-read queue 18 *",
                $"timer >= {T(24000 - 120)} expect-no-error");
    }

    // A alone queues four harbinger checks into the spectator's queue through queue-incident, which names the map: two
    // for A's map and two for B's. Each must still wait at the ActAt + 600 read, when a map at speed 3 has run 3,600
    // ticks (6 a timer).
    [Test]
    public void IncidentRoute_AQueuesFourHarbingerChecksIntoTheSpectatorsQueue()
    {
        var p = Build(Route);
        Lines(p.PlanA).Should().ContainInOrder(
            $"timer >= {T(3600)} expect-read queue spectator *",
            "playing bind-spectators",
            "playing queue-incident $spectators 0 6000 HarbingerTreeSpawn",
            "playing queue-incident $spectators 0 9000 HarbingerTreeSpawn",
            "playing queue-incident $spectators 1 12000 HarbingerTreeSpawn",
            "playing queue-incident $spectators 1 15000 HarbingerTreeSpawn",
            $"timer >= {T(4200)} expect-read queue spectator:HarbingerTreeSpawn 0");
        Lines(p.PlanA).Count(l => l.Contains("queue-incident")).Should().Be(4);
        Lines(p.PlanB).Should().NotContain(l => l.Contains("queue-incident"));
        DlcScenarios.RoutedDef.Should().Be("HarbingerTreeSpawn");
        DlcScenarios.RoutedDelays.Should().OnlyContain(d => d > 600 * 6);
    }

    // The picker in game: A forces the world's harbinger check twice; both roles keep the cursor after the first and
    // expect a different one after the second, so the two checks went to two different colonies. The forced checks
    // come after the last queued entry has fired (15,000 ticks at 6 a timer).
    [Test]
    public void IncidentRoute_ForcesTwoHarbingerChecks_AndReadsTheCursorMove()
    {
        var p = Build(Route);
        var at = DlcScenarios.ForcedCheckAt;
        at.Should().BeGreaterThan(DlcScenarios.ActAt + DlcScenarios.RoutedDelays.Max() / 6);
        Lines(p.PlanA).Should().ContainInOrder(
            $"timer >= {T(at)} expect-read route-cursor - *",
            "playing harbinger-check",
            $"timer >= {T(at + 300)} expect-read route-cursor - *>pick1",
            "playing expect-read queue spectator:HarbingerTreeSpawn 0",
            "playing harbinger-check",
            $"timer >= {T(at + 600)} expect-read route-cursor - !$pick1",
            "playing expect-read queue spectator:HarbingerTreeSpawn 0");
        Lines(p.PlanA).Count(l => l.EndsWith("harbinger-check")).Should().Be(2);
        Lines(p.PlanB).Should().ContainInOrder(
            $"timer >= {T(at)} expect-read route-cursor - *",
            $"timer >= {T(at + 300)} expect-read route-cursor - *>pick1",
            "playing expect-read queue spectator:HarbingerTreeSpawn 0",
            $"timer >= {T(at + 600)} expect-read route-cursor - !$pick1",
            "playing expect-read queue spectator:HarbingerTreeSpawn 0");
        Lines(p.PlanB).Should().NotContain(l => l.Contains("harbinger-check"), "only A forces the checks");
    }

    // expect-no-error counts known errors too (a start logs many known lines), so each role has only the usual end
    // check, after its mark start. A transpiler's error at patch time shows in the run's verdict as an unknown error.
    [Test]
    public void IncidentRoute_ChecksForErrorsOnlyAfterTheMark()
    {
        var p = Build(Route);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var lines = Lines(plan);
            lines.Count(l => l.EndsWith("expect-no-error")).Should().Be(1, plan.Role);
            lines.FindIndex(l => l.EndsWith("expect-no-error")).Should()
                .BeGreaterThan(lines.FindIndex(l => l.EndsWith("mark start")), plan.Role);
        }
    }

    [Test]
    public void HarbingerCheck_IsAPlanVerbWithoutArguments_AndRouteCursorAReadKey()
    {
        PlanVerbs.ArgCounts["harbinger-check"].Should().Be((0, 0));
        PlanVerbs.TickVerbs.Should().NotContain("harbinger-check");
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "route-cursor", DlcChecks.ReadSubject.None));
        DlcChecks.CheckRead("expect-read", "route-cursor - *>pick1".Split(' ')).Should().BeNull();
        DlcChecks.CheckRead("expect-read", "route-cursor - !$pick1".Split(' ')).Should().BeNull();
        DlcChecks.CheckRead("expect-read", "route-cursor 5 1".Split(' ')).Should()
            .Be("expect-read: route-cursor takes - as its subject, got '5'");
        var act = () => PlanParser.Parse("role = a\nevents = e.log\nwhen playing do harbinger-check now\n");
        act.Should().Throw<PlanException>().WithMessage("*harbinger-check takes 0 arguments, got 1");
    }

    // ---- the verb and the reads ----

    [Test]
    public void QueueIncident_IsAPlanVerbOfFourArguments()
    {
        PlanVerbs.ArgCounts["queue-incident"].Should().Be((4, 4));
        PlanVerbs.TickVerbs.Should().NotContain("queue-incident");
    }

    [TestCase("18 1 600 ResourcePodCrash", null)]
    [TestCase("$bFaction $bMap 0 RaidEnemy", null)]
    [TestCase("18 1 600000 ResourcePodCrash", null)]
    [TestCase("x 1 600 ResourcePodCrash", "queue-incident: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("18 here 600 ResourcePodCrash", "queue-incident: the map must be a map id or a $name, got 'here'")]
    [TestCase("18 1 -5 ResourcePodCrash", "queue-incident: the delay must be 0 to 600000 ticks, got '-5'")]
    [TestCase("18 1 600001 ResourcePodCrash", "queue-incident: the delay must be 0 to 600000 ticks, got '600001'")]
    [TestCase("18 1 600 Resource.Pod", "queue-incident: the incident must be one def name, got 'Resource.Pod'")]
    [TestCase("18 1 600", "queue-incident takes 4 arguments, got 3")]
    public void QueueIncident_Arguments(string args, string? reason) =>
        DlcChecks.CheckQueueIncident(args.Split(' ')).Should().Be(reason);

    [Test]
    public void QueueIncident_RefusalsFailThePlanParse()
    {
        var text = "role = a\nevents = e.log\nwhen playing do queue-incident 18 1 600 Resource.Pod\n";
        var act = () => PlanParser.Parse(text);
        act.Should().Throw<PlanException>()
            .WithMessage("*queue-incident: the incident must be one def name, got 'Resource.Pod'");
    }

    [TestCase("queue 18 *", null)]
    [TestCase("queue $bFaction empty", null)]
    [TestCase("queue 18:ResourcePodCrash 1", null)]
    [TestCase("queue $bFaction:ResourcePodCrash 0", null)]
    [TestCase("queue x 1", "expect-read: queue needs <factionId> or spectator, alone or with :<IncidentDef>, got 'x'")]
    [TestCase("queue 18:Resource.Pod 1", "expect-read: queue needs <factionId> or spectator, alone or with :<IncidentDef>, got '18:Resource.Pod'")]
    [TestCase("queue 18: 1", "expect-read: queue needs <factionId> or spectator, alone or with :<IncidentDef>, got '18:'")]
    [TestCase("map-ticks $bMap *", null)]
    [TestCase("map-ticks 1 204000", null)]
    [TestCase("map-ticks here *", "expect-read: map-ticks needs a map id, got 'here'")]
    public void QueueAndMapTicks_ValidateTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void QueueSubject_ParsesTheFactionAndTheOptionalDef()
    {
        DlcChecks.ParseQueueSubject("18", out var faction, out var def);
        faction.Should().Be(18);
        def.Should().BeNull();
        DlcChecks.ParseQueueSubject("18:ResourcePodCrash", out faction, out def);
        faction.Should().Be(18);
        def.Should().Be("ResourcePodCrash");
        var act = () => DlcChecks.ParseQueueSubject("$bFaction", out _, out _);
        act.Should().Throw<ArgumentException>();
        DlcChecks.ParseQueueSubject("spectator:HarbingerTreeSpawn", out faction, out def);
        faction.Should().BeNull("spectator is the spectator faction of the reading PC");
        def.Should().Be("HarbingerTreeSpawn");
    }

    // The listing keeps the queue's order (the game's queue sorts by fire tick); a tried entry is marked. With a def
    // the read is the count of that def's entries, so a row can check that an entry waits (1) or has gone (0).
    [Test]
    public void QueueText_ListsEachEntry_OrCountsOneDef()
    {
        QueueEntry[] entries =
        [
            new("ResourcePodCrash", "1", 204600, false),
            new("RaidEnemy", "world", 210000, true),
            new("ResourcePodCrash", "caravan", 220000, false),
        ];
        DlcChecks.QueueText(entries, null).Should()
            .Be("ResourcePodCrash@1@204600,RaidEnemy@world@210000@tried,ResourcePodCrash@caravan@220000");
        DlcChecks.QueueText(entries, "ResourcePodCrash").Should().Be("2");
        DlcChecks.QueueText(entries, "WandererJoin").Should().Be("0");
        DlcChecks.QueueText([], null).Should().Be("empty");
        DlcChecks.QueueText([], "ResourcePodCrash").Should().Be("0");
    }

    [Test]
    public void BothPlans_Parse()
    {
        foreach (var name in new[] { OwnTick, Held, Route })
        {
            var p = Build(name);
            var plans = new List<Plan> { p.PlanA, p.PlanB };
            plans.AddRange(p.Actions.OfType<RestartInstanceAfterQuit>().Select(r => r.Plan));
            foreach (var plan in plans)
            {
                var text = PlanText.Format(plan);
                PlanText.Format(PlanParser.Parse(text)).Should().Be(text, name);
            }
        }
    }
}
