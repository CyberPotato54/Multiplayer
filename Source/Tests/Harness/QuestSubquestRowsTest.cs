using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// v0.1.3 quests for the owning colony, task C4 (the rest of it after R-QCTX1): the verb `quest-subquest`, the debug action it sends, the row
/// `dlc-qctx2` (a sub-quest made in the spectator's context is owned and generated for the parent's colony) and the world tick row `dlc-qctx3`
/// (a long run with a mid-run join: the storyteller still makes quests, none under the spectator, the digests stay equal).
/// </summary>
[TestFixture]
public class QuestSubquestRowsTest
{
    private const string Two = "dlc-qctx2", World = "dlc-qctx3", Parent = "PollutionDump", Child = "TradeRequest";

    private static string T(int t) => $"timer >= {Start + t}";

    // ---- the verb ----

    [Test]
    public void TheVerb_TakesTwoRootsAndAnOptionalSend_AndIsWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["quest-subquest"].Should().Be((2, 3));
        var send = PlanParser.Parse($"role = a\nevents = X:\\e.log\nwhen playing do quest-subquest {Parent} {Child} send\n");
        send.Steps.Single().Args.Should().Equal(Parent, Child, "send");
        PlanParser.Parse($"role = b\nevents = X:\\e.log\nwhen playing do quest-subquest {Parent} {Child}\n").Steps.Single().Args.Should().Equal(Parent, Child);
        var one = () => PlanParser.Parse($"role = a\nevents = X:\\e.log\nwhen playing do quest-subquest {Parent}\n");
        one.Should().Throw<PlanException>();
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"quest-subquest\"] = runner => new QuestSubquestVerb(runner)");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/QuestContextVerbs.cs"));
        verbs.Should().Contain("class QuestSubquestVerb").And.Contain("harnessspectatorsubquest").And.Contain("DlcChecks.LegScope");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("| `quest-subquest` |");
    }

    [Test]
    public void TheDebugAction_OpensTheSpectatorsContext_SetsTheParentThroughTheScopeHelper_AndGeneratesTheChild()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/QuestContextReads.cs"));
        reads.Should().Contain("DebugAction(\"Multiplayer\", \"harnessspectatorsubquest\"")
            .And.Contain("MpScope.PushFaction(").And.Contain("spectatorFaction")
            .And.Contain("EnterParent").And.Contain("LeaveParent")
            .And.Contain("GenerateQuestAndMakeAvailable").And.Contain("\"points\"");
        reads.Should().NotContain("Rand.");
        var action = reads[reads.IndexOf("public static void HarnessSpectatorSubquest", StringComparison.Ordinal)..];
        var push = action.IndexOf("using (MpScope.PushFaction(", StringComparison.Ordinal);
        var enter = action.IndexOf("enter.Invoke(", StringComparison.Ordinal);
        var generate = action.IndexOf("GenerateQuestAndMakeAvailable(child", StringComparison.Ordinal);
        push.Should().BePositive();
        push.Should().BeLessThan(enter);
        enter.Should().BeLessThan(generate);
    }

    [Test]
    public void TheDriverOnly_NoModCodeNamesTheVerbOrTheAction()
    {
        foreach (var dir in new[] { "Client", "Common", "Server" })
            foreach (var file in Directory.EnumerateFiles(Root("Source/" + dir), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                    continue;
                File.ReadAllText(file).Should().NotContain("harnessspectatorsubquest", file).And.NotContain("QuestSubquestVerb", file);
            }
    }

    // ---- R-QCTX2 ----

    [Test]
    public void Qctx2_IsRegistered_OnTheTwoColonySeed_AndNeedsDebugMode()
    {
        DlcRowsScenarios.Names.Should().Contain(Two);
        Scenarios.AllNames.Should().Contain(Two);
        DlcRowsScenarios.SeedOf(Two).Should().Be("dlc-two-colony");
        DlcRowsScenarios.NeedsDebugMode(Two).Should().BeTrue();
        Scenarios.NeedsDebugMode(Two).Should().BeTrue();
    }

    [Test]
    public void Qctx2_AGeneratesTheParent_BothStoreTheArguments_ASends_AndBothReadTheOwnerAndTheGenerationFaction()
    {
        var plan = Build(Two);
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.QctxGenerateAt)} quest-generate {Parent} 500points");
        a.Should().Contain($"{T(DlcRowsScenarios.QctxSendAt)} quest-subquest {Parent} {Child} send");
        a.Should().Contain($"{T(DlcRowsScenarios.QctxStoreAt)} quest-subquest {Parent} {Child}");
        b.Should().Contain($"{T(DlcRowsScenarios.QctxStoreAt)} quest-subquest {Parent} {Child}");
        b.Should().NotContain(l => l.Contains("quest-generate") || l.EndsWith(" send"));
        DlcRowsScenarios.QctxStoreAt.Should().BeLessThanOrEqualTo(DlcRowsScenarios.QctxGenerateAt, "both store before A makes the parent");
        DlcRowsScenarios.QctxStoreAt.Should().BeLessThan(DlcRowsScenarios.QctxSendAt, "both store before the command can run");
        a.ToList().IndexOf($"{T(DlcRowsScenarios.QctxStoreAt)} quest-subquest {Parent} {Child}").Should().BeLessThan(a.ToList().IndexOf($"{T(DlcRowsScenarios.QctxGenerateAt)} quest-generate {Parent} 500points"));
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.QctxParentRead)} precondition quests {Parent} >=1 parent-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.QctxChildRead)} precondition quests {Child} >=1 child-made leg");
            foreach (var at in new[] { DlcRowsScenarios.QctxChildRead, DlcRowsScenarios.QctxChildReadAgain })
            {
                lines.Should().Contain($"{T(at)} expect-read quest-owner {Child} 16");
                lines.Should().Contain($"{T(at)} expect-read quest-gen-faction {Child} 16");
                lines.Should().Contain($"{T(at)} expect-read quest-gen-mode {Child} cmd");
            }

            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        DlcRowsScenarios.QctxChildRead.Should().BeGreaterThan(DlcRowsScenarios.QctxSendAt + 300);
        DlcRowsScenarios.QctxChildReadAgain.Should().BeLessThan(DlcRowsScenarios.DefaultTicks(Two) - 500);
    }

    // ---- R-QCTX3 ----

    [Test]
    public void Qctx3_IsRegistered_OnDay6_ForALongRunWithAMidRunJoin()
    {
        DlcRowsScenarios.Names.Should().Contain(World);
        DlcRowsScenarios.SeedOf(World).Should().Be("dlc-day6");
        DlcRowsScenarios.DefaultTicks(World).Should().BeGreaterThanOrEqualTo(150000);
        DlcRowsScenarios.NeedsDebugMode(World).Should().BeTrue();
        var seed = new SeedInfo("dlc-two-colony", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        DlcRowsScenarios.Refusal(World, seed).Should().Contain("runs on the seed dlc-day6");
    }

    [Test]
    public void Qctx3_ReadsTheSpectatorCountBeforeAndAfterTheJoin_AndTheSampleAtTheEnd_WithoutARawCompare()
    {
        var plan = Build(World);
        var ticks = DlcRowsScenarios.DefaultTicks(World);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            foreach (var at in new[] { DlcRowsScenarios.QctxBeforeJoin, DlcRowsScenarios.QctxAfterJoin, ticks - 400 })
                lines.Should().Contain($"{T(at)} expect-read quest-gen-story-spectator - 0");
            lines.Should().Contain($"{T(ticks - 400)} precondition quest-gen-story - >=1 storyteller-made-a-quest");
            lines.Where(l => l.Contains("quest-gen-")).Should().NotContain(l => l.EndsWith(" *"), "the counts differ across a rejoin");
        }

        Lines(plan.PlanA).Should().NotContain(l => l.EndsWith(" rejoin"));
        plan.Actions.Should().ContainSingle().Which.Should().Be(new ConsoleAt(Start + DlcRowsScenarios.QctxJoinPointAt, "joinpoint"));
        DlcRowsScenarios.QctxBeforeJoin.Should().BeLessThan(DlcRowsScenarios.QctxJoinPointAt);
        DlcRowsScenarios.QctxAfterJoin.Should().BeGreaterThan(DlcRowsScenarios.QctxJoinPointAt + 1000);
    }

    // Rig round 7: B's rejoin sat on a timer 100 timers after the join point, ran before the join point was done and B replayed the
    // old base save. The rejoin now waits for the rig's signal that the join point completed, and the plan asks the rig for it.
    [Test]
    public void Qctx3_BRejoinsOnlyOnTheSignalThatTheJoinPointCompleted_AfterTheBeforeRead_AndBeforeTheAfterRead()
    {
        var plan = Build(World);
        plan.JoinPointBeforeRejoin.Should().BeTrue("the rig then raises the signal and judges the order");
        var steps = plan.PlanB.Steps.ToList();
        var rejoin = steps.FindIndex(s => s.Verb == "rejoin");
        rejoin.Should().BeGreaterThan(0);
        steps.Count(s => s.Verb == "rejoin").Should().Be(1);
        steps[rejoin].Condition.Kind.Should().Be(ConditionKind.Event);
        steps[rejoin].Condition.Name.Should().Be(JoinOrderCheck.DoneSignal);
        steps.FindIndex(s => s.Verb == "expect-read" && s.Condition.Number == Start + DlcRowsScenarios.QctxBeforeJoin).Should().BeLessThan(rejoin);
        steps.FindIndex(s => s.Verb == "expect-read" && s.Condition.Number == Start + DlcRowsScenarios.QctxAfterJoin).Should().BeGreaterThan(rejoin);
        plan.PlanA.Steps.Should().NotContain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == JoinOrderCheck.DoneSignal);
    }

    [Test]
    public void TheJoinPointDone_ReadsTheSentStartedCompletedOrderOfTheLog_AndTheRigRaisesTheSignalInItsLoop()
    {
        JoinOrderCheck.Done([]).Should().BeFalse();
        JoinOrderCheck.Done([JoinOrderCheck.Sent]).Should().BeFalse();
        JoinOrderCheck.Done([JoinOrderCheck.Sent, JoinOrderCheck.Started]).Should().BeFalse();
        JoinOrderCheck.Done([JoinOrderCheck.Sent, JoinOrderCheck.Started, JoinOrderCheck.Completed]).Should().BeTrue();
        JoinOrderCheck.Done([JoinOrderCheck.Started, JoinOrderCheck.Completed, JoinOrderCheck.Sent]).Should().BeFalse("the completed line was of an earlier join point");
        JoinOrderCheck.Done([JoinOrderCheck.Sent, JoinOrderCheck.Started, JoinOrderCheck.Aborted, JoinOrderCheck.Completed]).Should().BeFalse();
        var rig = File.ReadAllText(Root("Source/Harness/Rig.cs")).Replace("\r\n", "\n");
        var loop = rig.IndexOf("if (!HandleActions()) return;", StringComparison.Ordinal);
        rig.IndexOf("OpenJoinPointSignal();", loop, StringComparison.Ordinal).Should().BeInRange(loop, loop + 120);
        rig.Should().Contain("role.Process.Signal(JoinOrderCheck.DoneSignal)");
    }

    [Test]
    public void TheDocs_NameTheControlsExpectedErrors()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace(((char)13).ToString(), "");
        var two = docs.Split((char)10).Single(l => l.StartsWith("| R-QCTX2 `dlc-qctx2`", StringComparison.Ordinal));
        two.Should().Contain("red read plus these errors").And.Contain("QuestNode_GetNearbySettlement").And.Contain("QuestNode_GetMapWealth")
            .And.Contain("QuestNode_TradeRequest_RandomOfferDuration").And.Contain("QuestNode_TradeRequest_GetRequestedThing")
            .And.Contain("`inconclusive error-unknown`");
    }

    [Test]
    public void TheDocs_SayTheRejoinOfQctx3WaitsForTheJoinPoint()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace(((char)13).ToString(), "");
        var three = docs.Split((char)10).Single(l => l.StartsWith("| R-QCTX3 `dlc-qctx3`", StringComparison.Ordinal));
        three.Should().Contain("`joinpoint-done`").And.Contain("`JoinPointBeforeRejoin`").And.Contain("unproven until a rig run");
    }

    [Test]
    public void TheRows_AreDocumented_AsUnprovenWithTheirControl()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("| R-QCTX2 `dlc-qctx2`").And.Contain("| R-QCTX3 `dlc-qctx3`");
    }
}
