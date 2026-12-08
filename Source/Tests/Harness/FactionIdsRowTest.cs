using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// Row R-FID1 `faction-ids` (task F4): B forges moves into a faction (an NPC faction, an id below the world's counter that no
/// faction holds, an id far above it), then makes an honest new colony. The pieces: the verb's argument check and its id pick
/// (pure rules), the check of the server log (FactionListCheck), the plan walked through the cursor against a model of the
/// game, and the guard that nothing outside the harness can send the forged packet.
/// </summary>
[TestFixture]
public class FactionIdsRowTest
{
    private const int Start = 500;

    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    private static readonly SeedInfo Mf = new("mf", true, true, 16, [0], null, Start, 1000);

    private static ScenarioPlan Build(SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions("faction-ids", seed ?? Mf, "/runs/r", Scenarios.DefaultTicks("faction-ids")));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    // ---- the verb ----

    [TestCase("npc", null)]
    [TestCase("stale", null)]
    [TestCase("high", null)]
    [TestCase("pirate", "forge-set-faction: the kind must be one of npc, stale, high, got 'pirate'")]
    public void TheVerb_TakesOneOfThreeKinds(string kind, string? reason)
    {
        ForgedFaction.Check([kind]).Should().Be(reason);
        var plan = () => PlanParser.Parse(Header + $"when playing do forge-set-faction {kind}\n");
        if (reason == null)
            plan.Should().NotThrow();
        else
            plan.Should().Throw<PlanException>().Where(e => e.Reason == reason);
    }

    [Test]
    public void TheVerb_TakesExactlyOneArgument()
    {
        ForgedFaction.Check([]).Should().Be("forge-set-faction takes 1 arguments, got 0");
        var none = () => PlanParser.Parse(Header + "when playing do forge-set-faction\n");
        none.Should().Throw<PlanException>().Where(e => e.Reason == "forge-set-faction takes 1 arguments, got 0");
        var two = () => PlanParser.Parse(Header + "when playing do forge-set-faction npc stale\n");
        two.Should().Throw<PlanException>();
        PlanVerbs.ArgCounts["forge-set-faction"].Should().Be((1, 1));
    }

    [Test]
    public void ThePick_NpcIsAnExistingNonPlayerFaction()
    {
        ForgedFaction.Pick("npc", 20, [0, 1, 2, 16, 17], [2, 1], out var refusal).Should().Be(1);
        refusal.Should().BeNull();
        ForgedFaction.Pick("npc", 20, [16], [], out refusal).Should().BeNull();
        refusal.Should().Contain("no NPC faction");
    }

    [Test]
    public void ThePick_StaleIsTheHighestFreeIdBelowTheCounter_AndNeverAHeldOne()
    {
        // 19, 18 and 16 are held; 17 is a gap: handed out and gone.
        ForgedFaction.Pick("stale", 20, [0, 1, 16, 18, 19], [0, 1], out _).Should().Be(17);
        // A world with no gap has no stale id: the verb fails the step with the reason instead of sending a held id.
        ForgedFaction.Pick("stale", 3, [0, 1, 2], [0], out var refusal).Should().BeNull();
        refusal.Should().Contain("no gap");
        ForgedFaction.Pick("stale", 0, [], [], out refusal).Should().BeNull();
    }

    [Test]
    public void ThePick_HighIsFarAboveTheServersWindow_AndBelowTheOldRule()
    {
        ForgedFaction.Pick("high", 20, [], [], out _).Should().Be(20 + ForgedFaction.HighGap);
        ForgedFaction.HighGap.Should().BeGreaterThan(10000 * 2 - 1, "the server's window above the counter is 10,000");
        ForgedFaction.HighGap.Should().BeLessThan(100000, "a server without the list still accepts it, so the row can fail on one");
        ForgedFaction.Pick("high", int.MaxValue - 5, [], [], out var refusal).Should().BeNull();
        refusal.Should().Contain("no room");
        ForgedFaction.Pick("high", -1, [], [], out refusal).Should().BeNull();
        refusal.Should().Contain("counter");
    }

    [Test]
    public void TheForgingVerb_LivesInTheHarnessOnly()
    {
        // A client that is not a harness build holds no driver, so nothing there can send the forged packet. The names must not
        // appear under Client, Common or Server at all.
        foreach (var dir in new[] { "Source/Client", "Source/Common", "Source/Server" })
            foreach (var file in Directory.EnumerateFiles(Root(dir), "*.cs", SearchOption.AllDirectories))
                File.ReadAllText(file).Should().NotContain("forge-set-faction").And.NotContain("ForgeSetFaction", file);
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"forge-set-faction\"]");
        File.ReadAllText(Root("Source/HarnessDriver/FactionForgeVerbs.cs")).Should().Contain("Mp.ForgeSetFaction");
        File.ReadAllText(Root("Source/HarnessDriver/FactionForgeVerbs.cs")).Should().Contain("ForgedFaction.Pick");
    }

    // ---- the server log check ----

    private const string Npc = "Refused: HarnessB tried to move HarnessB into faction 4, which is not a colony of the world (join point list).";
    private const string Stale = "Refused: HarnessB tried to move HarnessB into faction 17, which is not a colony of the world (join point list).";
    private const string High = "Refused: HarnessB tried to move HarnessB into faction 20020, which the server does not know and which is far above the ones it knows.";

    private static string ListLine(int players, int next) =>
        $"Join point faction list: 20 factions, {players} player colonies, next id {next}.";

    private static readonly FactionListExpect Expect = new(3, 1);

    private static FactionListResult Check(params string[] lines) => FactionListCheck.Check(lines, Expect);

    private static FactionListResult CheckSkipping(int skipped, params string[] lines) => FactionListCheck.Check(lines, Expect, skipped);

    [Test]
    public void TheLogCheck_AcceptsTheRunOfACorrectServer()
    {
        var r = Check(ListLine(2, 20), ListLine(2, 20), Npc, Stale, High, ListLine(3, 21), ListLine(3, 21));

        r.Violations.Should().BeEmpty();
        r.Lists.Should().Be(4);
        r.Refused.Should().Be(3);
    }

    [Test]
    public void TheLogCheck_A012Server_LogsNoListAndNoRefusal_AndFails()
    {
        // A 0.1.2 server reads no list and accepts the NPC and stale ids: no list line, no refusal (the high id is accepted too).
        var r = Check("Join point started at tick 100 by HarnessA.");

        r.Violations.Should().Contain(x => x.Contains("logged no \"Join point faction list:\" line"));
        r.Violations.Should().Contain(x => x.Contains("expected 3 refused moves into a faction, found 0"));
    }

    [Test]
    public void TheLogCheck_AServerThatAcceptsTheNpcId_LogsTwoRefusals_AndFails()
    {
        var r = Check(ListLine(2, 20), Stale, High, ListLine(3, 21));

        r.Violations.Should().ContainSingle().Which.Should().Contain("expected 3 refused moves into a faction, found 2");
    }

    [Test]
    public void TheLogCheck_AColonyThatIsNotListedAsAPlayerFaction_FailsTheGrowth()
    {
        // This also settles the open question whether the fork's colonies are listed as player factions.
        var r = Check(ListLine(2, 20), Npc, Stale, High, ListLine(2, 21));

        r.Violations.Should().ContainSingle().Which.Should().Contain("went from 2 to 2, expected 3");
    }

    [Test]
    public void TheLogCheck_AListThatIsOlderThanTheHonestColony_FailsBoth()
    {
        var r = Check(ListLine(2, 20), Npc, Stale, High);

        r.Violations.Should().ContainSingle().Which.Should().Contain("no faction list line follows the last refused move");
    }

    [Test]
    public void TheLogCheck_RefusalsBeforeAnyList_AreTheOldRule()
    {
        var r = Check(Npc, Stale, High, ListLine(3, 21));

        r.Violations.Should().ContainSingle().Which.Should().Contain("no faction list line precedes the first refused move");
    }

    [Test]
    public void TheLogCheck_ANextIdThatDidNotRise_Fails()
    {
        var r = Check(ListLine(2, 20), Npc, Stale, High, ListLine(3, 20));

        r.Violations.Should().ContainSingle().Which.Should().Contain("next id of the list did not rise");
    }

    [Test]
    public void TheLogCheck_AnIgnoredList_IsAViolation()
    {
        var r = Check(ListLine(2, 20), "Ignored the faction list of the join point upload: it declares 5000 factions.", Npc, Stale, High,
            ListLine(3, 21));

        r.Violations.Should().ContainSingle().Which.Should().Contain("was ignored");
    }

    [Test]
    public void TheLogCheck_TheSameIdTwice_IsOneForgeryCountedTwice()
    {
        var r = Check(ListLine(2, 20), Npc, Npc, High, ListLine(3, 21));

        r.Violations.Should().ContainSingle().Which.Should().Contain("the same faction id twice");
    }

    [Test]
    public void TheRigKeepsOnlyTheLinesTheCheckReads()
    {
        FactionListCheck.Wanted(ListLine(2, 20)).Should().BeTrue();
        FactionListCheck.Wanted(Npc).Should().BeTrue();
        FactionListCheck.Wanted(High).Should().BeTrue();
        FactionListCheck.Wanted("Ignored the faction list of the join point upload: short.").Should().BeTrue();
        FactionListCheck.Wanted("Refused a connection from 1.2.3.4: too many.").Should().BeFalse();
        FactionListCheck.Wanted("Join point started at tick 5 by HarnessA.").Should().BeFalse();
    }

    // ---- the stale leg: a world with no free id below the counter ----

    [Test]
    public void TheLogCheck_ASkippedLeg_LowersTheRefusalsItExpects_AndExcusesNoOtherMissingOne()
    {
        // The stale leg found no free id (a precondition event), so two moves were forged and two refusals are due.
        CheckSkipping(1, ListLine(2, 20), Npc, High, ListLine(3, 21)).Violations.Should().BeEmpty();
        Check(ListLine(2, 20), Npc, High, ListLine(3, 21)).Violations.Should().ContainSingle().Which.Should().Contain("expected 3 refused");
        // The skipped leg does not excuse the refusal of another: the NPC move was accepted.
        CheckSkipping(1, ListLine(2, 20), High, ListLine(3, 21)).Violations.Should().ContainSingle()
            .Which.Should().Contain("expected 2 refused moves into a faction, found 1");
    }

    private static HarnessEvent Pre(string name, bool ok) => HarnessEvent.Create(DateTime.UtcNow, "precondition", ("name", name),
        ("ok", ok ? "true" : "false"), ("scope", "leg"), (EventLine.TextKey, name + ": no free id"));

    [Test]
    public void TheSkippedLegs_AreTheForgePreconditionsThatDidNotHold()
    {
        FactionListCheck.SkippedLegs([Pre("forge-stale", false), Pre("forge-npc", true), Pre("forge-high", false), Pre("other", false)])
            .Should().Be(2, "only a forge-* precondition that did not hold skips a forged move");
        FactionListCheck.SkippedLegs([]).Should().Be(0);
    }

    [Test]
    public void TheStaleLeg_WithNoFreeId_WritesALegPrecondition_InsteadOfFailingTheStep()
    {
        var src = File.ReadAllText(Root("Source/HarnessDriver/FactionForgeVerbs.cs"));
        src.Should().Contain("Checks.WritePrecondition").And.Contain("\"forge-\" + args[0]").And.Contain("DlcChecks.LegScope");
        src.Should().NotContain("throw new InvalidOperationException(\"forge-set-faction \" + kind");
        src.Should().Contain("public static bool ForgeSetFaction(");
    }

    [Test]
    public void TheVerdict_AStaleLegWithNoFreeId_IsInconclusive_WhenTheOtherLegsPass_AndAFailedLegStillFails()
    {
        var run = Tests.Recordings.CleanPairRun();
        var withMiss = run with
        {
            Instances = run.Instances.Select(i => i.Role == "b"
                ? Tests.Recordings.Instance("b", i.Mode, Tests.Recordings.CleanEvents(
                    "precondition name=forge-stale ok=false scope=leg text=forge-stale: no faction id below the counter 20 is free")) : i).ToList(),
            ServerLog = new FactionListResult([], 4, 2),
        };

        var v = Verdict.Decide(withMiss, Tests.Recordings.Known);
        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
        v.Detail.Should().Contain("forge-stale").And.Contain("no faction id below the counter 20 is free");

        var failed = Verdict.Decide(withMiss with { ServerLog = new FactionListResult(["expected 2 refused moves into a faction, found 1"], 4, 1) },
            Tests.Recordings.Known);
        failed.Result.Should().Be("fail");
        failed.Reason.Should().Be("log");
    }

    // The verdict: a violation of the log is a failed check of the product, with its own reason.
    [Test]
    public void TheVerdict_ALogViolation_IsAFailWithTheReasonLog_AndACleanLogPasses()
    {
        var clean = Tests.Recordings.CleanPairRun();
        Verdict.Decide(clean with { ServerLog = new FactionListResult([], 4, 3) }, Tests.Recordings.Known).Result.Should().Be("pass");

        var v = Verdict.Decide(clean with { ServerLog = new FactionListResult(["expected 3 refused moves into a faction, found 0"], 0, 0) },
            Tests.Recordings.Known);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("log");
        v.Detail.Should().Contain("expected 3 refused moves");
        v.Findings.Should().Contain("log: expected 3 refused moves into a faction, found 0");
    }

    // ---- the plan ----

    [Test]
    public void TheRow_IsRegistered_NeedsDebugModeNot_AndRunsOnAMultifactionSeed()
    {
        Scenarios.AllNames.Should().Contain("faction-ids");
        Scenarios.NeedsDebugMode("faction-ids").Should().BeFalse();
        Scenarios.DefaultTicks("faction-ids").Should().Be(RowsAScenarios.DefaultTicks("faction-ids"));
        Build().Name.Should().Be("faction-ids");
        var plain = new SeedInfo("plain", false, false, 16, [], null, 0, null);
        Scenarios.Refusal("faction-ids", plain).Should().Be("faction-ids needs a seed with multifaction");
        Build().Output.Should().BeNull("the row writes no seed");
        Build().FactionList.Should().Be(new FactionListExpect(3, 1));
    }

    [Test]
    public void ThePlan_ListsTheWorldBeforeTheForgeries_ForgesThreeIds_ThenMakesAnHonestColony()
    {
        var built = Build();
        var b = built.PlanB.Steps.Select(Line).ToList();
        int T(int t) => Start + t;
        var record = b.IndexOf("event faction-list expect-read own-faction - *>f0");
        var npc = b.IndexOf($"timer >= {T(RowsAScenarios.ForgeAt)} forge-set-faction npc");
        var stale = b.IndexOf($"timer >= {T(RowsAScenarios.ForgeAt + 100)} forge-set-faction stale");
        var high = b.IndexOf($"timer >= {T(RowsAScenarios.ForgeAt + 200)} forge-set-faction high");
        var unchanged = b.IndexOf($"timer >= {T(RowsAScenarios.ReadAfterAt)} expect-read own-faction - $f0");
        var select = b.FindIndex(l => l.Contains("select-tile"));
        var create = b.FindIndex(l => l.Contains("create-faction"));
        new[] { record, npc, stale, high, unchanged, select, create }.Should().BeInAscendingOrder().And.NotContain(-1);
        b.Should().Contain(l => l.EndsWith("expect-read own-faction - !$f0"), "the honest colony moves B off its first faction");
        // The end read comes after the creation and before the end mark.
        b.FindIndex(l => l.EndsWith("expect-read own-faction - !$f0")).Should().BeGreaterThan(create);

        // The join points: a console join point before the forgeries (the list), and the creation's own, which the base plan keeps.
        built.Actions.OfType<ConsoleAt>().Should().Contain(new ConsoleAt(T(RowsAScenarios.ListAt), "joinpoint"))
            .And.Contain(new ConsoleAt(T(RowsAScenarios.ListAt + 300), "joinpoint"));
        RowsAScenarios.ListAt.Should().BeLessThan(RowsAScenarios.RecordAt - 300);
        record.Should().Be(0, "B's first step is the read at the signal: no forged move is due before the server has its list");
        built.Actions.OfType<ConsoleAfterEvent>().Should().Contain(a => a.Event == "colony" && a.Command == "joinpoint");
        built.PlanA.DigestPath.Should().NotBeNull();
        built.PlanB.DigestPath.Should().NotBeNull();
        built.Timings.Should().NotBeNull("the colony's map generation needs the long limits of second-colony");
    }

    /// <summary>A model of B's faction: `accepts` says which forged kinds the server lets through, and `creates` whether the
    /// honest colony is accepted. B's reading is its faction id.</summary>
    private static RowWalker.Walked WalkB(bool acceptsNpc, bool acceptsStale, bool acceptsHigh, bool creates)
    {
        var built = Build();
        var faction = 30;
        var forge = new Dictionary<string, (bool Accepts, int Id)>
        {
            ["npc"] = (acceptsNpc, 4), ["stale"] = (acceptsStale, 17), ["high"] = (acceptsHigh, 20020)
        };
        return RowWalker.Walk(built.PlanB, Start, (_, key, _) =>
        {
            key.Should().Be("own-faction");
            return faction.ToString();
        }, (_, step) =>
        {
            if (step.Verb == "forge-set-faction" && forge[step.Args[0]] is { Accepts: true } f)
                faction = f.Id;
            if (step.Verb == "create-faction" && creates)
                faction = 40;
        }, rigSignals: [FactionListCheck.GateSignal]);
    }

    [Test]
    public void OnACorrectServer_TheRowPasses()
    {
        var w = WalkB(false, false, false, true);

        w.Finished.Should().BeTrue();
        w.Passed.Should().BeTrue(string.Join("; ", w.Failed.Select(f => f.Text)));
    }

    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void OnAServerThatAcceptsAForgedKind_TheRowFails_OnB(bool npc, bool stale, bool high)
    {
        var w = WalkB(npc, stale, high, true);

        w.Passed.Should().BeFalse();
        w.Failed.Should().Contain(f => f.Text.StartsWith("own-faction -: expected 30, read "), "B's faction moved");
    }

    [Test]
    public void OnAServerThatRefusesTheHonestColony_TheRowFails_OnB()
    {
        var w = WalkB(false, false, false, creates: false);

        w.Passed.Should().BeFalse();
        w.Failed.Should().ContainSingle().Which.Text.Should().Contain("expected !30, read 30");
    }

    [Test]
    public void TheCursor_GetsToTheEnd_AndNoEventStepBlocksIt()
    {
        foreach (var plan in new[] { Build().PlanA, Build().PlanB })
        {
            plan.Steps.Where(s => s.Condition.Kind == ConditionKind.Event).Select(s => s.Condition.Name)
                .Should().OnlyContain(n => n == "end" || n == FactionListCheck.GateSignal);
            RowWalker.Walk(plan, Start, (_, _, _) => "30", (_, _) => { }, rigSignals: [FactionListCheck.GateSignal])
                .Finished.Should().BeTrue();
        }
    }

    // Rig B: B plays late, its timers are past, and the console join points run only after both roles play. Until the rig's
    // `faction-list` signal comes, B makes no forged move and no creation: the whole plan waits behind the read at the signal.
    [Test]
    public void WithoutTheRigsSignal_BForgesNothing_AndWithItBRunsTheRow()
    {
        var late = RowWalker.Walk(Build().PlanB, Start, (_, _, _) => "30", (_, _) => { }, firstTimer: 9000);
        late.Reached("forge-set-faction").Should().BeFalse();
        late.Reached("expect-read").Should().BeFalse();
        late.Finished.Should().BeFalse();

        var signalled = RowWalker.Walk(Build().PlanB, Start, (_, _, _) => "30", (_, _) => { },
            rigSignals: [FactionListCheck.GateSignal], firstTimer: 9000);
        signalled.Reached("forge-set-faction").Should().BeTrue();
    }

    // ---- the gate the rig opens ----

    private static readonly string[] OneList = [FactionListCheck.ListPrefix + "5 factions, 2 player colonies, next id 40."];

    [Test]
    public void TheGate_OpensOnAListLine_OrAnIgnoredOne_OrAfterTheGraceFromTheSendOfTheLastConsoleJoinPoint()
    {
        FactionListCheck.GateOpen([], null, null).Should().BeFalse("no list line yet and no clock");
        FactionListCheck.GateOpen([], 99999, null).Should().BeFalse("the join points were not sent yet, however late the clock is");
        FactionListCheck.GateOpen([], 5617 + FactionListCheck.GateGraceTimers - 1, 5617).Should().BeFalse();
        FactionListCheck.GateOpen(OneList, null, null).Should().BeTrue();
        FactionListCheck.GateOpen([FactionListCheck.IgnoredPrefix + ": it is cut short."], 0, null).Should().BeTrue();
        FactionListCheck.GateOpen(["Refused: a tried to move b into faction 3, x"], 0, null).Should().BeFalse("a refusal is no list");
        FactionListCheck.GateOpen([], 5617 + FactionListCheck.GateGraceTimers, 5617).Should().BeTrue(
            "a server that sends no list is the control: B forges anyway and the check says what is missing");
    }

    [Test]
    public void TheRig_RecordsTheClockOfTheLastJoinPointSend_NotThePlansTick_ForTheGraceOfTheGate()
    {
        // Rig round 7, rig B: B joined late (clock 5,617), the grace was counted from the plan's tick (1,800) and had passed
        // when the join points were sent, so the gate opened before the server's first list line.
        var rig = File.ReadAllText(Root("Source/Harness/Rig.cs")).Replace("\r\n", "\n");
        rig.Should().Contain("joinPointsSentAt = clockValue");
        rig.Should().Contain("FactionListCheck.GateOpen(factionListLines, clockSeen ? clockValue : null, joinPointsSentAt)");
        rig.Should().Contain("joinPointsSentAt = null;");
    }

    [Test]
    public void TheRig_OpensTheGateInItsLoop_AfterTheActions_AndSignalsEveryRole()
    {
        var rig = File.ReadAllText(Root("Source/Harness/Rig.cs")).Replace("\r\n", "\n");
        var loop = rig.IndexOf("if (!HandleActions()) return;", StringComparison.Ordinal);
        loop.Should().BeGreaterThan(0);
        rig.IndexOf("OpenFactionListGate();", loop, StringComparison.Ordinal).Should().BeInRange(loop, loop + 120);
        rig.Should().Contain("role.Process.Signal(FactionListCheck.GateSignal)");
        rig.Should().Contain("factionListGateOpened = false;");
    }

    // ---- the read key and the docs ----

    [Test]
    public void TheReadKeyOwnFaction_TakesNoSubject_AndGoesThroughMp()
    {
        DlcChecks.CheckRead("expect-read", ["own-faction", "-", "16"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["own-faction", "16", "16"]).Should().Be("expect-read: own-faction takes - as its subject, got '16'");
        var keys = DlcChecks.ReadKeys.Select(k => k.Key).ToList();
        keys.IndexOf("own-faction").Should().Be(keys.IndexOf("viewers") + 1, "a new key goes at the end of the table, after the last key of the branch's base");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        verbs.Should().Contain("case \"own-faction\":").And.Contain("Mp.MyFactionId()");
    }

    [Test]
    public void TheDocs_NameTheRowItsVerbItsControlAndTheLimits()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("R-FID1").And.Contain("forge-set-faction").And.Contain("own-faction")
            .And.Contain("Join point faction list").And.Contain("a 0.1.2 server");
        docs.Should().Contain("no gap").And.Contain("fork's colonies");
    }

    [Test]
    public void TheDocs_SayWhatAForgeBeforeTheFirstListDoes_AndHowManyRefusalsAreExpected()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace(((char)13).ToString(), "");
        var start = docs.IndexOf("### Forged faction ids", StringComparison.Ordinal);
        var section = docs.Substring(start, docs.IndexOf("### Held caravans", start, StringComparison.Ordinal) - start);
        section.Should().Contain("neither refused nor ignored").And.Contain("two on `mf`").And.Contain("`Moved <name> out of faction")
            .And.Contain("after the rig sent the last console join point").And.Contain("unproven until a rig run");
    }

    [Test]
    public void TheDocs_SayWhatAMissingStaleIdMeans_AndWhenTheColonyIsFounded()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("### Forged faction ids", StringComparison.Ordinal);
        var section = docs.Substring(start, docs.IndexOf("### Held caravans", start, StringComparison.Ordinal) - start);
        section.Should().Contain("forge-stale").And.Contain("`inconclusive`").And.Contain("leg").And.Contain("no free id");
        section.Should().Contain("after timer 2,650").And.Contain("`tile` event");
        section.Should().NotContain("which is a row failure on a correct product");
        section.Should().Contain("run faction-ids --seed mf");
    }

    private static string Root(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative);
    }
}
