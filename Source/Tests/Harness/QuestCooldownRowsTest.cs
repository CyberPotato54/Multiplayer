using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Stage 3 of the quest owner plan, task T6: the read keys `quest-cooldown`, `quest-weight`, `epic-open`, `epic-gate-last` and
/// `colony-stamp`, and the rows `dlc-qcd1` to `dlc-qcd4` (R-QCD1 to R-QCD4): a rare quest's cooldown is a colony's own.
/// </summary>
[TestFixture]
public class QuestCooldownRowsTest
{
    private const string One = "dlc-qcd1", Join = "dlc-qcd2", Old = "dlc-qcd3", Epic = "dlc-qcd4";
    private const string Root = "SanguophageShip", EpicRoot = "RelicHunt";

    private static string T(int t) => $"timer >= {Start + t}";

    private static readonly string[] Rows = [One, Join, Old, Epic];

    // ---- the read keys ----

    [Test]
    public void TheKeys_AreInTheTable_WithTheirSubjects()
    {
        var keys = DlcChecks.ReadKeys.ToDictionary(k => k.Key, k => k.Value);
        keys["quest-cooldown"].Should().Be(DlcChecks.ReadSubject.FactionQueueDef);
        keys["quest-weight"].Should().Be(DlcChecks.ReadSubject.FactionQueueDef);
        keys["epic-open"].Should().Be(DlcChecks.ReadSubject.Colony);
        keys["epic-gate-last"].Should().Be(DlcChecks.ReadSubject.Colony);
        keys["colony-stamp"].Should().Be(DlcChecks.ReadSubject.ColonyStamp);

        DlcChecks.CheckRead("expect-read", ["quest-cooldown", "16:" + Root, ">0"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["quest-weight", "$bFaction:" + Root, "positive"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["quest-cooldown", "16", "0"]).Should().NotBeNull();
        DlcChecks.CheckRead("expect-read", ["epic-open", "$aFaction", "1"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["epic-gate-last", "18", "none"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["colony-stamp", "16:quest:" + Root, "*>stamp"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["colony-stamp", "$aFaction:incident:GiveQuest_DistressCall", "!none"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["colony-stamp", "16:" + Root, "1"]).Should().NotBeNull();
        DlcChecks.CheckRead("expect-read", ["colony-stamp", "16:psychic:" + Root, "1"]).Should().NotBeNull();
        DlcChecks.CheckRead("expect-read", ["colony-stamp", "16:quest:Bad Name", "1"]).Should().NotBeNull();
    }

    [Test]
    public void TheDriverReadsThem_AndOnlyReadsThem()
    {
        var verbs = File.ReadAllText(Root_("Source/HarnessDriver/QuestCooldownVerbs.cs"));
        verbs.Should().Contain("QuestCooldownText").And.Contain("colonyStamps?.Table").And.Contain("QuestCooldownKeys.Quest(root)")
            .And.Contain("ClockStamps.WorldClock()").And.Contain("QuestWeightText")
            .And.Contain("NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight(def, 600f, Find.World.StoryState)")
            .And.Contain("MpScope.PushFaction(faction)").And.Contain("EpicOpenText").And.Contain("EpicQuestGate.OpenEpicQuests(Find.QuestManager)")
            .And.Contain("EpicGateLastText").And.Contain("EpicQuestGate.Shown").And.Contain("ColonyStampText");
        verbs.Should().NotContain("Rand.").And.NotContain("Find.CurrentMap").And.NotContain("Multiplayer.RealPlayerFaction")
            .And.NotContain("DevActionVerb").And.NotContain("Send").And.NotContain(".Set(").And.NotContain("DebugAction");
        var switchText = File.ReadAllText(Root_("Source/HarnessDriver/DevActionVerbs.cs"));
        switchText.Should().Contain("case \"quest-cooldown\":").And.Contain("Mp.QuestCooldownText(subject)")
            .And.Contain("case \"quest-weight\":").And.Contain("Mp.QuestWeightText(subject)")
            .And.Contain("case \"epic-open\":").And.Contain("Mp.EpicOpenText(subject)")
            .And.Contain("case \"epic-gate-last\":").And.Contain("Mp.EpicGateLastText(subject)")
            .And.Contain("case \"colony-stamp\":").And.Contain("Mp.ColonyStampText(subject)");
    }

    [Test]
    public void TheKeysLiveInTheDriverOnly_NoModCodeNamesThem()
    {
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Root_("Source/" + dir), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                    continue;
                var text = File.ReadAllText(file);
                text.Should().NotContain("QuestCooldownText", file).And.NotContain("QuestWeightText", file)
                    .And.NotContain("EpicOpenText", file).And.NotContain("\"epic-gate-last\"", file).And.NotContain("\"colony-stamp\"", file);
            }
    }

    private static string Root_(string path) => DlcRowsScenariosTest.Root(path);

    // ---- the rows ----

    [Test]
    public void TheRows_AreRegistered_WithTheirSeedsTicksAndDebugMode()
    {
        foreach (var row in Rows)
        {
            DlcRowsScenarios.Names.Should().Contain(row);
            Scenarios.AllNames.Should().Contain(row);
            Build(row).Name.Should().Be(row);
            DlcRowsScenarios.NeedsDebugMode(row).Should().Be(row != Old, row);
            DlcRowsScenarios.SeedOf(row).Should().Be(row == Old ? "dlc-two-colony-qcd-old" : "dlc-two-colony", row);
        }

        DlcRowsScenarios.ExtraMinutes(Join).Should().BeGreaterThan(0);
        DlcRowsScenarios.DefaultTicks(One).Should().BeGreaterThan(DlcRowsScenarios.QcdReadB + 1000);
    }

    [Test]
    public void TheOldWorldRow_RunsOnItsOwnSeedOnly()
    {
        var other = new SeedInfo("dlc-two-colony", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);
        Scenarios.Refusal(Old, other).Should().Contain("dlc-two-colony-qcd-old");
        Scenarios.Refusal(Old, SeedOf(Old)).Should().BeNull();
    }

    [Test]
    public void TheDropped_R0Row_IsGone_AndTheBaselineReadComesBeforeTheGeneration()
    {
        DlcRowsScenarios.Names.Should().NotContain("dlc-qcd0");
        var plan = Build(One);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var baseline = $"{T(DlcRowsScenarios.QcdBaselineAt)} precondition quest-weight 18:{Root} positive weight-baseline";
            lines.Should().Contain(baseline);
            if (role == plan.PlanA)
                lines.IndexOf(baseline).Should().BeLessThan(lines.FindIndex(l => l.Contains("quest-generate")));
        }
    }

    [Test]
    public void TheGeneratePoints_AreAChildOfTheDebugNode_AndEnoughForTheScript()
    {
        const int rootMinPoints = 300; // SanguophageShip and RelicHunt, Data/Biotech and Data/Ideology Script_*.xml
        QuestGenerateArgs.DebugPointsChildren.Should().Equal(35, 70, 100, 150, 200, 350, 500, 700, 1000, 1200, 1500, 2000, 3000, 4000, 5000,
            6000, 7000, 8000, 9000, 10000);
        DlcRowsScenarios.QcdPoints.Should().Be("500points").And.BeOneOf(QuestGenerateArgs.DebugPointsChildren.Select(QuestGenerateArgs.PointsToken));
        QuestGenerateArgs.DebugPointsChildren.Should().NotContain(600);
        int.Parse(DlcRowsScenarios.QcdPoints.Replace("points", "")).Should().BeGreaterThanOrEqualTo(rootMinPoints);
        GameStateScenarios.HandOffPoints.Should().BeOneOf(QuestGenerateArgs.DebugPointsChildren.Select(QuestGenerateArgs.PointsToken));
        foreach (var row in new[] { One, Join, Epic })
            foreach (var role in new[] { Build(row).PlanA, Build(row).PlanB })
                foreach (var line in Lines(role).Where(l => l.Contains(" quest-generate ")))
                    line.Should().EndWith(" " + DlcRowsScenarios.QcdPoints);
    }

    [Test]
    public void TheGeneratePreconditions_AreRunScope_SoAnUnmadeQuestEndsInconclusive_NotFailCheck()
    {
        foreach (var row in Rows)
            foreach (var role in new[] { Build(row).PlanA, Build(row).PlanB })
                foreach (var line in Lines(role).Where(l => l.Contains(" precondition ")))
                    line.Should().NotEndWith(" leg", row);
    }

    [Test]
    public void R1_AThenBGenerate_AndEachColonyReadsItsOwnCooldownAndWeight()
    {
        var plan = Build(One);
        Lines(plan.PlanA).Should().Contain($"{T(DlcRowsScenarios.QcdGenerateAt)} quest-generate {Root} 500points");
        Lines(plan.PlanB).Should().Contain($"{T(DlcRowsScenarios.QcdGenerateB)} quest-generate {Root} 500points");
        Lines(plan.PlanA).Should().NotContain(l => l.Contains($"{T(DlcRowsScenarios.QcdGenerateB)} quest-generate"));
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var first = T(DlcRowsScenarios.QcdReadA);
            lines.Should().Contain($"{first} precondition quests {Root} >=1 root-made");
            lines.Should().Contain($"{first} expect-read quest-owner {Root} 16");
            lines.Should().Contain($"{first} expect-read quest-cooldown 16:{Root} >0");
            lines.Should().Contain($"{first} expect-read quest-cooldown 16:{Root} *>aLeft");
            lines.Should().Contain($"{first} expect-read quest-cooldown 18:{Root} 0");
            lines.Should().Contain($"{first} expect-read quest-weight 16:{Root} zero");
            lines.Should().Contain($"{first} expect-read quest-weight 18:{Root} positive");
            var second = T(DlcRowsScenarios.QcdReadB);
            lines.Should().Contain($"{second} precondition quests {Root} >=2 b-root-made");
            lines.Should().Contain($"{second} expect-read quest-owner {Root} 18");
            lines.Should().Contain($"{second} expect-read quest-cooldown 18:{Root} >0");
            lines.Should().Contain($"{second} expect-read quest-cooldown 16:{Root} ~$aLeft/1");
            lines.Should().Contain($"{second} expect-read quest-weight 18:{Root} zero");
            lines.Should().Contain($"{second} expect-read quest-weight 16:{Root} zero");
        }
    }

    [Test]
    public void R2_TheJoinPointRow_RepeatsR1_AndReadsAgainAfterBsRejoin()
    {
        var plan = Build(Join);
        var one = Build(One);
        var oneLines = Lines(one.PlanA).Where(l => l.Contains("expect-read") || l.Contains("precondition")).ToList();
        foreach (var line in oneLines.Where(l => !l.Contains("~$aLeft")))
            Lines(plan.PlanA).Should().Contain(line);

        plan.JoinPointBeforeRejoin.Should().BeTrue("the rig raises the signal that the join point completed");
        plan.Actions.OfType<ConsoleAt>().Should().ContainSingle().Which.Command.Should().Be("joinpoint");
        var b = Lines(plan.PlanB);
        b.Should().Contain(l => l.Contains(JoinOrderCheck.DoneSignal) && l.Contains("rejoin"));
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var after = T(DlcRowsScenarios.QcdAfterJoin);
            lines.Should().Contain($"{after} expect-read quest-cooldown 16:{Root} >0");
            lines.Should().Contain($"{after} expect-read quest-cooldown 18:{Root} >0");
            lines.Should().Contain($"{after} expect-read quest-cooldown 16:{Root} ~$aLeft/1");
            lines.Should().Contain($"{after} expect-read quest-weight 16:{Root} zero");
            lines.Should().Contain($"{after} expect-read quest-weight 18:{Root} zero");
        }
    }

    [Test]
    public void R3_TheOldWorldRow_OnlyReads_TheStampOfEachColonyAndTheWeight()
    {
        var plan = Build(Old);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            lines.Should().NotContain(l => l.Contains("quest-generate") || l.Contains("devaction"));
            var at = T(DlcRowsScenarios.QcdOldReadAt);
            lines.Should().Contain($"{at} precondition quests {Root} >=1 old-quest-present");
            lines.Should().Contain($"{at} expect-read colony-stamp 16:quest:{Root} !none");
            lines.Should().Contain($"{at} expect-read colony-stamp 18:quest:{Root} !none");
            lines.Should().Contain($"{at} expect-read colony-stamp 16:quest:{Root} *>oldStamp");
            lines.Should().Contain($"{at} expect-read colony-stamp 18:quest:{Root} $oldStamp");
            lines.Should().Contain($"{at} expect-read quest-weight 16:{Root} zero");
            lines.Should().Contain($"{at} expect-read quest-weight 18:{Root} zero");
        }
    }

    [Test]
    public void R4_TheEpicRow_ReadsTheColonyViewOnly()
    {
        var plan = Build(Epic);
        Lines(plan.PlanA).Should().Contain($"{T(DlcRowsScenarios.QcdGenerateAt)} quest-generate {EpicRoot} 500points");
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var at = T(DlcRowsScenarios.QcdOldReadAt);
            lines.Should().Contain($"{at} precondition quests {EpicRoot} >=1 relic-made");
            lines.Should().Contain($"{at} expect-read epic-open 16 1");
            lines.Should().Contain($"{at} expect-read epic-open 18 0");
        }
    }

    [Test]
    public void TheRowsEnd_WithTheNoErrorCheck_AndTheirDocsNameThemAndTheirControls()
    {
        foreach (var row in Rows)
            foreach (var role in new[] { Build(row).PlanA, Build(row).PlanB })
                Lines(role).Should().Contain(l => l.Contains("expect-no-error"), row);

        var docs = File.ReadAllText(Root_("docs/harness.md"));
        foreach (var key in new[] { "quest-cooldown", "quest-weight", "epic-open", "epic-gate-last", "colony-stamp" })
            docs.Should().Contain("| `" + key + "` |");
        foreach (var (row, id) in new[] { (One, "R-QCD1"), (Join, "R-QCD2"), (Old, "R-QCD3"), (Epic, "R-QCD4") })
            docs.Should().Contain("| " + id + " `" + row + "`");
        docs.Should().Contain("cannot fire the comp").And.Contain("dlc-two-colony-qcd-old");
    }
}
