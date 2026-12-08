using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Stage 2 of the quest owner plan, task O4: the read keys `once-fired`, `home-age` and `free-colonists`, the verbs `set-map-ticks`
/// and `add-colonist` with the debug actions they send, and the row `dlc-roy-intro` (R-ROY-INTRO): Royalty's two opening quests are
/// offered once to every colony, on that colony's own days.
/// </summary>
[TestFixture]
public class ColonyOnceRowsTest
{
    private const string Row = "dlc-roy-intro", Wimp = "GiveQuest_Intro_Wimp", Deserter = "GiveQuest_Intro_Deserter";

    private static string T(int t) => $"timer >= {Start + t}";

    // ---- the read keys ----

    [Test]
    public void TheKeys_AreInTheTable_WithTheirSubjects()
    {
        var keys = DlcChecks.ReadKeys.ToDictionary(k => k.Key, k => k.Value);
        keys["once-fired"].Should().Be(DlcChecks.ReadSubject.FactionQueueDef);
        keys["home-age"].Should().Be(DlcChecks.ReadSubject.Colony);
        keys["free-colonists"].Should().Be(DlcChecks.ReadSubject.Colony);
        DlcChecks.CheckRead("expect-read", ["once-fired", "16:" + Deserter, "1"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["once-fired", "$aFaction:" + Deserter, "1"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["once-fired", "16", "1"]).Should().NotBeNull();
    }

    [Test]
    public void TheDriverReadsThem_FromTheRecordTheMapClockAndTheColonistsOfTheFaction()
    {
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/ColonyOnceVerbs.cs"));
        verbs.Should().Contain("OnceFiredText").And.Contain("colonyOnce?.Table").And.Contain("table.Has(").And.Contain("HomeAgeText")
            .And.Contain("MapRouting.IsHomeOf(").And.Contain("HeldMaps.IsHeld(").And.Contain("FreeColonistsText")
            .And.Contain("IsColonistOf(").And.Contain("HostFaction == null");
        verbs.Should().NotContain("Rand.");
        var switchText = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        switchText.Should().Contain("case \"once-fired\":").And.Contain("Mp.OnceFiredText(subject)")
            .And.Contain("case \"home-age\":").And.Contain("Mp.HomeAgeText(subject)")
            .And.Contain("case \"free-colonists\":").And.Contain("Mp.FreeColonistsText(subject)")
            .And.Contain("case \"home-extreme\":").And.Contain("case \"empire-hostile\":").And.Contain("case \"empire-favor\":").And.Contain("case \"title-holders\":");
    }

    // ---- the verbs ----

    [Test]
    public void TheVerbs_TakeTheirArguments_AndAreWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["set-map-ticks"].Should().Be((1, 2));
        PlanVerbs.ArgCounts["add-colonist"].Should().Be((0, 0));
        PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do set-map-ticks 510000 send\n").Steps.Single().Args.Should().Equal("510000", "send");
        PlanParser.Parse("role = b\nevents = X:\\e.log\nwhen playing do set-map-ticks 510000\n").Steps.Single().Args.Should().Equal("510000");
        PlanParser.Parse("role = b\nevents = X:\\e.log\nwhen playing do add-colonist\n").Steps.Single().Args.Should().BeEmpty();
        var none = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do set-map-ticks\n");
        none.Should().Throw<PlanException>();
        var verbsFile = File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs"));
        verbsFile.Should().Contain("[\"set-map-ticks\"] = runner => new SetMapTicksVerb(runner)")
            .And.Contain("[\"add-colonist\"] = runner => new AddColonistVerb(runner)");
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("| `set-map-ticks` |").And.Contain("| `add-colonist` |");
    }

    [Test]
    public void TheDebugActions_WriteTheCommandsFactionsHomeMap_AndDrawNoRandomNumberOfTheirOwn()
    {
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/ColonyOnceVerbs.cs"));
        verbs.Should().Contain("DebugAction(\"Multiplayer\", \"harnesssetmapticks\"")
            .And.Contain("DebugAction(\"Multiplayer\", \"harnessaddcolonist\"")
            .And.Contain("Faction.OfPlayer").And.Contain(".mapTicks = ").And.Contain("class SetMapTicksVerb")
            .And.Contain("class AddColonistVerb").And.Contain("DlcChecks.LegScope");
        verbs.Should().NotContain("Rand.").And.NotContain("Find.CurrentMap").And.NotContain("Multiplayer.RealPlayerFaction");
    }

    [Test]
    public void TheDriverOnly_NoModCodeNamesTheVerbsOrTheActions()
    {
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Root("Source/" + dir), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                    continue;
                File.ReadAllText(file).Should().NotContain("harnesssetmapticks", file).And.NotContain("harnessaddcolonist", file)
                    .And.NotContain("SetMapTicksVerb", file).And.NotContain("AddColonistVerb", file);
            }
    }

    // ---- R-ROY-INTRO ----

    [Test]
    public void TheRow_IsRegistered_OnTheTwoColonySeed_AndNeedsDebugMode()
    {
        DlcRowsScenarios.Names.Should().Contain(Row);
        Scenarios.AllNames.Should().Contain(Row);
        DlcRowsScenarios.SeedOf(Row).Should().Be("dlc-two-colony");
        DlcRowsScenarios.NeedsDebugMode(Row).Should().BeTrue();
        Scenarios.NeedsDebugMode(Row).Should().BeTrue();
        DlcRowsScenarios.DefaultTicks(Row).Should().BeGreaterThan(DlcRowsScenarios.RoyReadLate + 1000);
    }

    [Test]
    public void TheRow_ChecksTheSeedFirst_AsPreconditionsOfTheWholeRun()
    {
        foreach (var role in new[] { Build(Row).PlanA, Build(Row).PlanB })
        {
            var lines = Lines(role);
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition once-fired 16:{Deserter} 0 royalty-active");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition free-colonists 16 >=3 a-has-three");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition free-colonists 18 2 b-has-two");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition home-extreme 16 0 a-biome-not-extreme");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition home-extreme 18 0 b-biome-not-extreme");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition empire-hostile 16 0 empire-not-hostile-to-a");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition empire-hostile 18 0 empire-not-hostile-to-b");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition empire-favor - 1 empire-gives-favor");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition title-holders 16 0 a-no-title");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} precondition title-holders 18 0 b-no-title");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendWimp + 300)} precondition home-age 18 >=510000 clocks-wimp-b leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendNotYet + 300)} precondition home-age 18 >=1530000 clocks-not-yet-b leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} expect-read once-fired 16:{Wimp} 0");
            lines.Should().Contain($"{T(DlcRowsScenarios.ActAt)} expect-read once-fired 18:{Wimp} 0");
        }
    }

    [Test]
    public void TheRow_BothStoreTheClock_AndEachColonySendsItsOwn_AndAStaysAheadOfB()
    {
        var plan = Build(Row);
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        foreach (var (store, ticks) in new[]
                 {
                     (DlcRowsScenarios.RoyStoreWimp, "510000"), (DlcRowsScenarios.RoyStoreNotYet, "1530000"),
                     (DlcRowsScenarios.RoyStoreDeserter, "1590000"),
                 })
        {
            a.Should().Contain($"{T(store)} set-map-ticks {ticks}");
            b.Should().Contain($"{T(store)} set-map-ticks {ticks}");
        }

        // the first two jumps are sent by both colonies, the third one by A first and by B later
        a.Should().Contain($"{T(DlcRowsScenarios.RoySendWimp)} set-map-ticks 510000 send");
        b.Should().Contain($"{T(DlcRowsScenarios.RoySendWimp)} set-map-ticks 510000 send");
        a.Should().Contain($"{T(DlcRowsScenarios.RoySendNotYet)} set-map-ticks 1530000 send");
        b.Should().Contain($"{T(DlcRowsScenarios.RoySendNotYet)} set-map-ticks 1530000 send");
        a.Should().Contain($"{T(DlcRowsScenarios.RoySendDeserterA)} set-map-ticks 1590000 send");
        b.Should().NotContain($"{T(DlcRowsScenarios.RoySendDeserterA)} set-map-ticks 1590000 send");
        b.Should().Contain($"{T(DlcRowsScenarios.RoySendDeserterB)} set-map-ticks 1590000 send");
        a.Should().NotContain($"{T(DlcRowsScenarios.RoySendDeserterB)} set-map-ticks 1590000 send");
        DlcRowsScenarios.RoySendDeserterA.Should().BeLessThan(DlcRowsScenarios.RoySendDeserterB);
        // every store comes before the first send that uses it
        DlcRowsScenarios.RoyStoreWimp.Should().BeLessThan(DlcRowsScenarios.RoySendWimp);
        DlcRowsScenarios.RoyStoreNotYet.Should().BeLessThan(DlcRowsScenarios.RoySendNotYet);
        DlcRowsScenarios.RoyStoreDeserter.Should().BeLessThan(DlcRowsScenarios.RoySendDeserterA);
    }

    [Test]
    public void TheRow_ReadsTheOnceOnlyOutcomeOnBothRoles_AtEachStage()
    {
        var plan = Build(Row);
        foreach (var lines in new[] { Lines(plan.PlanA), Lines(plan.PlanB) })
        {
            // day 8.5: A (three colonists) has the noble, B (two) has not
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimp)} expect-quest Intro_Wimp 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimp)} expect-quest Intro_Wimp 18 0 0");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimp)} expect-read once-fired 16:{Wimp} 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimp)} expect-read once-fired 18:{Wimp} 0");
            // B's third colonist: B has its own noble, A still exactly one
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimpB)} expect-quest Intro_Wimp 18 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimpB)} expect-quest Intro_Wimp 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadWimpB)} expect-read once-fired 18:{Wimp} 1");
            // day 25.5: no deserter yet
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadNotYet)} expect-quest Intro_Deserter any 0 0");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadNotYet)} expect-read once-fired 16:{Deserter} 0");
            // day 26.5 of A only: A has it, B has not, the quest was made for A
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadA)} expect-quest Intro_Deserter 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadA)} expect-quest Intro_Deserter 18 0 0");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadA)} expect-read once-fired 16:{Deserter} 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadA)} expect-read once-fired 18:{Deserter} 0");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadA)} expect-read quest-gen-faction Intro_Deserter 16");
            // B's own day: each owns exactly one, made for it
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadB)} expect-quest Intro_Deserter 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadB)} expect-quest Intro_Deserter 18 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadB)} expect-read once-fired 18:{Deserter} 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadB)} expect-read quest-gen-faction Intro_Deserter 18");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadB)} expect-read quest-gen-story-spectator - 0");
            // later: still one each
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadLate)} expect-quest Intro_Deserter 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadLate)} expect-quest Intro_Deserter 18 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadLate)} expect-quest Intro_Wimp 16 1 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyReadLate)} expect-quest Intro_Wimp 18 1 1");
        }
    }

    [Test]
    public void TheRow_BGetsItsThirdColonistFromItsOwnCommand_AndALegPreconditionSeesIt()
    {
        var plan = Build(Row);
        Lines(plan.PlanB).Should().Contain($"{T(DlcRowsScenarios.RoyAddColonist)} add-colonist");
        Lines(plan.PlanA).Should().NotContain(l => l.Contains("add-colonist"));
        foreach (var lines in new[] { Lines(plan.PlanA), Lines(plan.PlanB) })
            lines.Should().Contain($"{T(DlcRowsScenarios.RoyAddColonist + 400)} precondition free-colonists 18 >=3 b-got-third leg");
        DlcRowsScenarios.RoyAddColonist.Should().BeGreaterThan(DlcRowsScenarios.RoyReadWimp);
        DlcRowsScenarios.RoyReadWimpB.Should().BeGreaterThan(DlcRowsScenarios.RoyAddColonist + 2000, "two intervals and a margin");
    }

    [Test]
    public void TheRow_ChecksThatTheClockJumpsHappened_AsLegPreconditions_AndLetsTwoIntervalsPass()
    {
        var plan = Build(Row);
        foreach (var lines in new[] { Lines(plan.PlanA), Lines(plan.PlanB) })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendWimp + 300)} precondition home-age 16 >=510000 clocks-wimp leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendNotYet + 300)} precondition home-age 16 >=1530000 clocks-not-yet leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendDeserterA + 300)} precondition home-age 16 >=1590000 clock-a leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.RoySendDeserterB + 300)} precondition home-age 18 >=1590000 clock-b leg");
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg") || l.Contains(T(DlcRowsScenarios.ActAt)));
        }

        // a firing needs a storyteller interval of 1,000 ticks: every wait is longer than two
        (DlcRowsScenarios.RoyReadWimp - DlcRowsScenarios.RoySendWimp).Should().BeGreaterThan(2000);
        (DlcRowsScenarios.RoyReadNotYet - DlcRowsScenarios.RoySendNotYet).Should().BeGreaterThan(1000);
        (DlcRowsScenarios.RoyReadA - DlcRowsScenarios.RoySendDeserterA).Should().BeGreaterThan(2000);
        (DlcRowsScenarios.RoyReadB - DlcRowsScenarios.RoySendDeserterB).Should().BeGreaterThan(2000);
        (DlcRowsScenarios.RoyReadLate - DlcRowsScenarios.RoyReadB).Should().BeGreaterThanOrEqualTo(3000);
    }

    [Test]
    public void TheDocs_TheRowKeysAndVerbs_AreDocumented_AsUnprovenWithTheirControl()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        docs.Should().Contain("| R-ROY-INTRO `dlc-roy-intro`").And.Contain("| `once-fired` |").And.Contain("| `home-age` |")
            .And.Contain("| `free-colonists` |").And.Contain("| `home-extreme` |").And.Contain("| `empire-hostile` |").And.Contain("| `empire-favor` |").And.Contain("| `title-holders` |");
        var row = docs.Split('\n').Single(l => l.StartsWith("| R-ROY-INTRO `dlc-roy-intro`", StringComparison.Ordinal));
        row.Should().Contain("unproven until a rig run").And.Contain("seed check");
    }
}
