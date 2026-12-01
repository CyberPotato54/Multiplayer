using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rig rows of the pod gift (R-GIFT1 to R-GIFT5) and of "my pawns" (R-CLAIM1 to R-CLAIM4), their verbs and read keys.
/// They pin each row's facts, the verbs it sends and the reads it checks, and that the three tables of the rig agree.
/// </summary>
[TestFixture]
public class GiftClaimRowsTest
{
    private const string RunDir = "/runs/r";
    private const int Start = 39000;
    private static readonly string[] Gifts = ["gift-note", "gift-forged", "gift-forged-launch", "gift-plain", "gift-joinpoint"];
    private static readonly string[] Claims = ["claim-table", "claim-foreign", "claim-gate", "claim-slips"];
    private static readonly string[] All = [.. Gifts, .. Claims];

    private static SeedInfo SeedNamed(string name) => new(name, true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static Dictionary<string, string> Facts() => new()
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200",
        ["pod1"] = "301", ["pod2"] = "302", ["pod1Allowed"] = "303", ["pod2Item"] = "304", ["aLandX"] = "10", ["aLandZ"] = "11",
        ["yardX"] = "20", ["yardZ"] = "21",
    };

    private static ScenarioPlan Build(string name, Dictionary<string, string>? facts = null, string seed = "two-colony-trade") =>
        Scenarios.Build(new ScenarioOptions(name, SeedNamed(seed), RunDir, Scenarios.DefaultTicks(name),
            Facts: new SeedFacts(facts ?? Facts()), DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    private static int T(int n) => Start + n;

    private static string Source(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Test]
    public void TheRowsAreRegistered_NeedDebugMode_AndBuild()
    {
        foreach (var name in All)
        {
            GameStateScenarios.Names.Should().Contain(name);
            Scenarios.AllNames.Should().Contain(name);
            Scenarios.NeedsDebugMode(name).Should().BeTrue(name);
            Build(name).Name.Should().Be(name);
            foreach (var plan in new[] { Build(name).PlanA, Build(name).PlanB })
                PlanParser.Parse(PlanText.Format(plan)).Steps.Should().HaveCount(plan.Steps.Count, name);
        }
    }

    [Test]
    public void TheGiftRowsNeedThePodFacts_TheClaimRowsTheBaseFacts()
    {
        foreach (var name in Gifts)
        {
            GameStateScenarios.Required[name].Should().Contain(["pod2", "pod2Item", "bTile", "yardX", "yardZ"]);
            var facts = Facts();
            facts.Remove("pod2");
            var act = () => Build(name, facts);
            act.Should().Throw<ArgumentException>().WithMessage($"{name} reads the fact pod2*");
        }

        foreach (var name in Claims)
            GameStateScenarios.Required[name].Should().Equal(["aFaction", "bFaction", "aMap", "bMap"]);
    }

    [Test]
    public void EveryVerbIsInThePlanTable_WithTheRightCounts()
    {
        foreach (var name in All)
        {
            var built = Build(name);
            foreach (var step in built.PlanA.Steps.Concat(built.PlanB.Steps))
            {
                PlanVerbs.ArgCounts.Should().ContainKey(step.Verb, name);
                step.Args.Count.Should().BeInRange(PlanVerbs.ArgCounts[step.Verb].Min, PlanVerbs.ArgCounts[step.Verb].Max,
                    $"{name}: {Line(step)}");
            }
        }

        PlanVerbs.ArgCounts["launch-pods"].Should().Be((4, 5));
        PlanVerbs.ArgCounts["forge-launch-pods"].Should().Be((6, 6));
        PlanVerbs.ArgCounts["forge-launch-other"].Should().Be((4, 4));
        PlanVerbs.ArgCounts["forge-claim"].Should().Be((2, 2));
        foreach (var verb in new[] { "claim", "release", "take-over", "forge-order", "order-pawn" })
            PlanVerbs.ArgCounts[verb].Should().Be((1, 1));
    }

    [Test]
    public void TheNewReadKeysAreInTheKeyTable()
    {
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>("claims", DlcChecks.ReadSubject.None));
        foreach (var key in new[] { "claim-reason", "letter-text", "letter-note", "letter-from" })
            DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(key, DlcChecks.ReadSubject.Thing));
        var drivers = Source("Source/HarnessDriver/DevActionVerbs.cs");
        foreach (var key in new[] { "claims", "claim-reason", "letter-text", "letter-note", "letter-from" })
            drivers.Should().Contain($"case \"{key}\":");
    }

    [Test]
    public void TheVerbsAreRegisteredInTheDriver()
    {
        var verbs = Source("Source/HarnessDriver/Verbs.cs");
        foreach (var verb in new[]
                 {
                     "forge-launch-pods", "forge-launch-other", "claim", "release", "take-over", "forge-claim", "forge-order",
                     "order-pawn",
                 })
            verbs.Should().Contain($"[\"{verb}\"]");

        // The mod types stay inside the Mp class (a partial class in ClaimVerbs.cs).
        var claims = Source("Source/HarnessDriver/ClaimVerbs.cs");
        claims.Should().Contain("internal static partial class Mp");
        var outside = claims.Substring(0, claims.IndexOf("internal static partial class Mp", StringComparison.Ordinal));
        outside = string.Join("\n", outside.Split('\n').Where(l => !l.TrimStart().StartsWith("using ") && !l.TrimStart().StartsWith("///")));
        outside.Should().NotContain("PawnClaims.").And.NotContain("PawnClaimGate").And.NotContain("MP.");
    }

    // ---- the gift rows ----

    [Test]
    public void GiftNote_ALaunchesWithANote_BothRolesReadTheLetterOfBsArchive()
    {
        var p = Build("gift-note");
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);

        a.Should().Contain($"timer >= {T(GameStateScenarios.ActAt)} launch-pods 302 200 1 20,21 note:thanks");
        foreach (var role in new[] { a, b })
        {
            role.Should().Contain(l => l.Contains("wait-thing 1 304"));
            role.Should().Contain(l => l.Contains("expect-archive 18 letter any 1 label:gift"));
            role.Should().Contain(l => l.Contains("expect-archive 16 letter any 0 0 label:gift"));
            role.Should().Contain(l => l.Contains("expect-read letter-from 18 16"));
            role.Should().Contain(l => l.Contains("expect-read letter-note 18 thanks"));
            role.Should().Contain(l => l.Contains("expect-read letter-text 18 *"));
        }

        b.Should().NotContain(l => l.Contains("launch-pods"), "only A launches");
    }

    [Test]
    public void GiftForged_AForgesTheSenderAndA5000CharacterNote_TheLetterNamesAAndHasA120CharacterNote()
    {
        var p = Build("gift-forged");
        var a = Lines(p.PlanA);

        a.Should().Contain(l => l.Contains("forge-launch-pods 302 200 1 20,21 18 len:5000"));
        foreach (var role in new[] { a, Lines(p.PlanB) })
        {
            role.Should().Contain(l => l.Contains("expect-read letter-from 18 16"));
            role.Should().Contain(l => l.Contains("expect-read letter-note 18 " + new string('x', 120)));
        }
    }

    [Test]
    public void GiftForgedLaunch_BLaunchesAPodOfA_ThePodStays()
    {
        var p = Build("gift-forged-launch");
        var b = Lines(p.PlanB);

        b.Should().Contain(l => l.Contains("forge-launch-other 302 200 1 20,21"));
        foreach (var role in new[] { Lines(p.PlanA), b })
        {
            role.Should().Contain(l => l.Contains("expect-read thing-cell 302 !gone"));
            role.Should().Contain(l => l.Contains("expect-archive 18 letter any 0 0 label:gift"));
        }
    }

    [Test]
    public void GiftPlain_APlainLandingOnItsOwnMapMakesNoLetter()
    {
        var p = Build("gift-plain");
        var a = Lines(p.PlanA);

        a.Should().Contain(l => l.Contains("launch-pods 301 100 0 10,11"));
        a.Should().NotContain(l => l.Contains("note:"));
        foreach (var role in new[] { a, Lines(p.PlanB) })
        {
            role.Should().Contain(l => l.Contains("expect-archive 16 letter any 0 0 label:gift"));
            role.Should().Contain(l => l.Contains("expect-archive 18 letter any 0 0 label:gift"));
        }
    }

    [Test]
    public void GiftJoinPoint_AConsoleJoinPointFollowsTheLaunchAndBRejoinsBeforeTheLetter()
    {
        var p = Build("gift-joinpoint");
        var b = Lines(p.PlanB);

        p.Actions.OfType<ConsoleAt>().Should().ContainSingle(c => c.Command == "joinpoint");
        var rejoin = b.FindIndex(l => l.EndsWith(" rejoin"));
        rejoin.Should().BeGreaterThan(-1);
        b.Skip(rejoin).Should().Contain(l => l.Contains("expect-read letter-note 18 thanks"));
    }

    // ---- the claim rows ----

    [Test]
    public void ClaimTable_ClaimTakeOverRelease_TheTableIsEqualOnBothRolesAfterEachStep()
    {
        var p = Build("claim-table");
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);

        b.Should().Contain(l => l.Contains("join-faction 16"), "B is a second player of A's colony");
        a.Should().Contain(l => l.Contains(" claim $pawn") || l.Contains(" claim "));
        b.Should().Contain(l => l.Contains(" take-over "));
        a.Should().Contain(l => l.Contains(" release "));
        foreach (var role in new[] { a, b })
        {
            role.Count(l => l.Contains("expect-read claims - ")).Should().BeGreaterThanOrEqualTo(4);
            role.Should().Contain(l => l.Contains("expect-read claims - none"));
        }

        p.Actions.OfType<ConsoleAt>().Should().ContainSingle(c => c.Command == "joinpoint");
        b.Should().Contain(l => l.EndsWith(" rejoin"));
    }

    [Test]
    public void ClaimForeign_ColonyBForgesAClaimOnAsPawn_TheTableIsUnchanged()
    {
        var p = Build("claim-foreign");

        Lines(p.PlanB).Should().Contain(l => l.Contains("forge-claim ") && l.Contains(" Mallory"));
        Lines(p.PlanB).Should().NotContain(l => l.Contains("join-faction 16"), "B is a colony of its own here");
        foreach (var role in new[] { Lines(p.PlanA), Lines(p.PlanB) })
            role.Count(l => l.Contains("expect-read claims - ")).Should().BeGreaterThanOrEqualTo(2);
    }

    [Test]
    public void ClaimGate_BsGateGivesTheReasonAndItsOrderDoesNothing()
    {
        var p = Build("claim-gate");
        var b = Lines(p.PlanB);

        b.Should().Contain(l => l.Contains("expect-read claim-reason ") && l.Contains(" !none"));
        b.Should().Contain(l => l.Contains(" order-pawn "));
        b.Should().NotContain(l => l.Contains("forge-order"));
        foreach (var role in new[] { Lines(p.PlanA), b })
            role.Should().Contain(l => l.Contains("expect-read job-count Goto $base"));
    }

    [Test]
    public void ClaimSlips_ASentOrderPastTheGuardExecutes()
    {
        var p = Build("claim-slips");
        var b = Lines(p.PlanB);

        b.Should().Contain(l => l.Contains(" forge-order "));
        foreach (var role in new[] { Lines(p.PlanA), b })
            role.Should().Contain(l => l.Contains("expect-read job-count Goto >$base"));
    }

    // ---- rig round 2: the end check after a restart, and the order read ----

    private static IEnumerable<string> EndChecks(Plan plan) =>
        Lines(plan).Where(l => l.Contains(" expect-no-error"));

    [Test]
    public void ARoleThatRestarts_EndsWithTheUnknownErrorCheck()
    {
        // B's process restarts at the rejoin and repeats known startup lines (runs 20261130-050917 and -051358: "3 errors
        // since the mark: 4 at the mark, 7 now"), which the counting form takes as new errors.
        foreach (var name in new[] { "gift-joinpoint", "claim-table", "qh-joinpoint" })
        {
            var p = Build(name);
            Lines(p.PlanB).Should().Contain(l => l.EndsWith(" rejoin"), name);
            EndChecks(p.PlanB).Should().ContainSingle().Which.Should().EndWith("expect-no-error unknown", name);
        }
    }

    [Test]
    public void TheQuestSweeps_EndWithTheUnknownErrorCheckOnBothRoles()
    {
        // The sweep's TradeRequest root logs vanilla's `Grammar unresolvable. Root 'root'` (run 20261130-054754): known, so
        // the counting form must not count it.
        foreach (var name in new[] { "quest-sweep", "quest-sweep-violent" })
        {
            var p = Build(name, seed: "dlc-two-colony");
            foreach (var plan in new[] { p.PlanA, p.PlanB })
                EndChecks(plan).Should().ContainSingle().Which.Should().EndWith("expect-no-error unknown", name);
        }
    }

    [Test]
    public void ClaimSlips_WatchesTheJobEveryFrame_AndChecksItTheMomentItAppears()
    {
        // The Goto lasts a few dozen ticks; the read 700 timers after the order saw 0 (run 20261130-052645).
        var p = Build("claim-slips");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var role = Lines(plan);
            var forge = role.FindIndex(l => l.Contains(" forge-order ")) ;
            var watch = role.FindIndex(l => l.EndsWith("wait-read job-count Goto 1 slipped"));
            watch.Should().BeGreaterThan(-1);
            role.Should().Contain("event slipped expect-read job-count Goto >$base");
            role.Should().Contain(l => l.EndsWith("expect-read job-count Goto <=$slipped"), "a job that never appears fails the step");
            if (forge > -1)
                watch.Should().BeLessThan(forge, "the watch starts before the order is sent");
        }
    }

    [Test]
    public void ClaimGate_WatchesForAJobToo_AnOrderThatLandsFailsAtOnce()
    {
        var p = Build("claim-gate");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var role = Lines(plan);
            var watch = role.FindIndex(l => l.EndsWith("wait-read job-count Goto 1 leaked"));
            watch.Should().BeGreaterThan(-1);
            role.Should().Contain("event leaked expect-read job-count Goto $base");
            watch.Should().BeLessThan(role.FindIndex(l => l.Contains("expect-no-error")));
        }
        Lines(p.PlanB).FindIndex(l => l.EndsWith("wait-read job-count Goto 1 leaked"))
            .Should().BeLessThan(Lines(p.PlanB).FindIndex(l => l.Contains(" order-pawn ")));
    }

    // ---- the docs ----

    [Test]
    public void TheDocsHaveTheRowsAndTheVerbs()
    {
        var docs = Source("docs/harness.md");

        foreach (var row in All)
            docs.Should().Contain(row);
        foreach (var verb in new[] { "forge-launch-pods", "forge-launch-other", "forge-claim", "forge-order", "order-pawn" })
            docs.Should().Contain("`" + verb + "`");
        foreach (var key in new[] { "claims", "claim-reason", "letter-text", "letter-note", "letter-from" })
            docs.Should().Contain("`" + key + "`");
        docs.Should().Contain("R-CLAIM4").And.Contain("the gate is interface only");
    }

    [Test]
    public void TheClaimDocsSayTheNameIsWhatTheClaimingClientSays()
    {
        Source("docs/exchange.md").Should().Contain("what the claiming client says")
            .And.Contain("not a security boundary");
    }

    [Test]
    public void TheChangelogPutsGameStateBelowTheKnownLimits()
    {
        var log = Source("CHANGELOG.md");
        var release = log.Substring(log.IndexOf("## v0.1.2", StringComparison.Ordinal),
            log.IndexOf("## v0.1.1", StringComparison.Ordinal) - log.IndexOf("## v0.1.2", StringComparison.Ordinal));

        release.IndexOf("### Game state", StringComparison.Ordinal).Should()
            .BeGreaterThan(release.IndexOf("**Known limits**", StringComparison.Ordinal));
    }
}
