using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// v0.1.3 quests for the owning colony, task C4 as far as observation row R-QCTX1 needs it: the recorder's read keys, the row
/// `dlc-qctx1` on dlc-day6, and the rule that the recorder lives in the harness driver only.
/// </summary>
[TestFixture]
public class QuestContextRowsTest
{
    private const string Row = "dlc-qctx1";
    private const int Start = 39000;

    private static readonly string[] Keys =
        ["quest-gen-faction", "quest-gen-mode", "quest-gen-spectator", "quest-gen-story", "quest-gen-story-spectator"];

    private static readonly SeedInfo Seed = new("dlc-day6", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static ScenarioPlan Build(SeedInfo? seed = null, int? ticks = null) =>
        Scenarios.Build(new ScenarioOptions(Row, seed ?? Seed, "/runs/r", ticks ?? Scenarios.DefaultTicks(Row),
            Facts: new SeedFacts(new Dictionary<string, string>
                { ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1" }),
            DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Verb} {string.Join(" ", s.Args)}";

    // ---- the row ----

    [Test]
    public void TheRow_IsRegistered_RunsOnDlcDay6_ForOneHundredSixtyThousandTimers_AndNeedsDebugMode()
    {
        DlcScenarios.Names.Should().Contain(Row);
        Scenarios.AllNames.Should().Contain(Row);
        DlcScenarios.SeedOf(Row).Should().Be("dlc-day6");
        DlcScenarios.DefaultSeed(Row).Should().Be("dlc-day6");
        Scenarios.DefaultTicks(Row).Should().Be(160000);
        DlcScenarios.NeedsDebugMode(Row).Should().BeTrue();
        DlcScenarios.Required[Row].Should().Equal("aFaction", "bFaction", "aMap", "bMap");
    }

    [Test]
    public void TheRow_IsRefusedOnAnotherSeed() =>
        DlcScenarios.Refusal(Row, new SeedInfo("dlc-two-colony", true, true, 16, [0, 1],
                [new SeedColony(16, 0), new SeedColony(18, 1)], 39000, 218542))
            .Should().Contain("runs on the seed dlc-day6");

    [Test]
    public void BothRoles_AskThePreconditionFirst_ThenTheFalsifier_ThenKeepTheRawCount()
    {
        var p = Build();
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var reads = plan.Steps.Where(s => s.Args.Count > 0 && s.Args[0].StartsWith("quest-gen-")).ToList();
            reads.Select(Line).Should().Equal(
                "precondition quest-gen-story - >=1 storyteller-made-a-quest",
                "expect-read quest-gen-story-spectator - 0",
                "expect-read quest-gen-spectator - *");
        }
    }

    [Test]
    public void TheReads_ComeBeforeTheErrorCheck_AndTheEnd()
    {
        var p = Build();
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var verbs = plan.Steps.Select(s => s.Verb + " " + (s.Args.Count > 0 ? s.Args[0] : "")).ToList();
            verbs.IndexOf("precondition quest-gen-story").Should().BeLessThan(verbs.FindIndex(v => v.StartsWith("expect-no-error")));
            plan.Steps.First(s => s.Verb == "precondition").Condition.Number.Should().Be(Start + 160000 - DlcScenarios.QctxReadBefore, "the seed's start shifts every timer");
        }
    }

    [Test]
    public void AShortRun_ReadsAfterTheActFrame_NotBeforeTheStart() =>
        Build(ticks: 4000).PlanA.Steps.First(s => s.Verb == "precondition").Condition.Number
            .Should().BeGreaterThanOrEqualTo(Start + DlcScenarios.ActAt);

    [Test]
    public void ThePlans_RoundTripThroughThePlanText()
    {
        var p = Build();
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var text = PlanText.Format(plan);
            PlanText.Format(PlanParser.Parse(text)).Should().Be(text);
        }
    }

    // ---- the keys ----

    [TestCase("quest-gen-faction Intro_Wimp 16", null)]
    [TestCase("quest-gen-mode Intro_Wimp story-world", null)]
    [TestCase("quest-gen-spectator - 0", null)]
    [TestCase("quest-gen-story - >=1", null)]
    [TestCase("quest-gen-story-spectator - 0", null)]
    [TestCase("quest-gen-faction - 16", "expect-read: quest-gen-faction needs a quest root def name, got '-'")]
    [TestCase("quest-gen-spectator Intro_Wimp 0", "expect-read: quest-gen-spectator takes - as its subject, got 'Intro_Wimp'")]
    public void TheKeys_ValidateTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheKeys_AreInTheParserTable_AndTheDriversSwitch_AndTheDocs()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        var switchText = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "DevActionVerbs.cs"));
        var docs = File.ReadAllText(Path.Combine(root, "docs", "harness.md"));
        foreach (var key in Keys)
        {
            DlcChecks.ReadKeys.Select(k => k.Key).Should().Contain(key);
            switchText.Should().Contain($"case \"{key}\":");
            docs.Should().Contain($"| `{key}` |");
        }
        docs.Should().Contain("| R-QCTX1 `dlc-qctx1`");
    }

    // ---- the recorder is the harness driver's alone ----

    [Test]
    public void TheRecorder_IsInTheHarnessDriverOnly_AndNoModCodeNamesIt()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Source", dir), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                    continue;
                var text = File.ReadAllText(file);
                text.Should().NotContain("QuestGenRecorder", file).And.NotContain("quest-gen-", file);
            }
        var recorder = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "QuestContextVerbs.cs"));
        recorder.Should().Contain("QuestGen.Generate").And.Contain("Storyteller.StorytellerTick");
        File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "HarnessBoot.cs"))
            .Should().Contain("QuestGenRecorder.Wanted(plan)");
    }

    [Test]
    public void TheRecorder_DrawsNoRandomNumber_SendsNothing_AndTouchesNoModTypeOutsideMp()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        var recorder = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "QuestContextVerbs.cs"));
        var reads = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "QuestContextReads.cs"));
        foreach (var text in new[] { recorder, reads })
            text.Should().NotContain("Rand.").And.NotContain("SyncMethod").And.NotContain("Multiplayer.Client.Multiplayer.Client");
        recorder.Should().NotContain("using Multiplayer.Client").And.NotContain("AsyncWorldTimeComp");
    }
}
