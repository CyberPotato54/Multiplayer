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

    // ---- R-INCIDENT-HELD ----

    [Test]
    public void Held_QueuesWhileBIsAway_AndHashesBsHeldMapAroundIt()
    {
        var p = Build(Held);
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
        p.HeldHashes.Should().ContainSingle().Which.Should().Be(new HeldHash("a", 1, T(7200), T(9600)));
        p.Actions.Should().Contain(new ConsoleAt(T(8400), "joinpoint"));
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
            $"timer >= {T(9300)} expect-read queue {Count} 1",
            "playing expect-read queue 18 $waiting",
            $"tick == {T(9600)} savehash xml",
            $"playing wait-read queue {Count} 0 fired",
            "event fired expect-read map-ticks 1 *",
            "playing expect-read queue 18 *",
            "event fired mark settled");
        a.Count(l => l.Contains("queue-incident")).Should().Be(1);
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
    [TestCase("queue x 1", "expect-read: queue needs <factionId> or <factionId>:<IncidentDef>, got 'x'")]
    [TestCase("queue 18:Resource.Pod 1", "expect-read: queue needs <factionId> or <factionId>:<IncidentDef>, got '18:Resource.Pod'")]
    [TestCase("queue 18: 1", "expect-read: queue needs <factionId> or <factionId>:<IncidentDef>, got '18:'")]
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
        foreach (var name in new[] { OwnTick, Held })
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
