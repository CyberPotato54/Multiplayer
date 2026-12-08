using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The colony sitter rows R-SIT1 to R-SIT6 (`sitter-take`, `sitter-back`, `sitter-refuse`, `sitter-grant`, `sitter-join`,
/// `sitter-guards`): new and unproven until rig round 5. The plans are walked through the cursor rule against a model of the game;
/// each wrong product the rows must catch (the hold that does not lift for the sitter, a banish that goes through, a refusal judged
/// twice or never shown, a missing guard, a clamp that is not said) is a model, and the walk must fail on it. The refusal lines, the
/// chat texts and the verb arguments are the ones the product writes (compared with SitterTexts and the client source).
/// </summary>
[TestFixture]
public class SitterRowsTest
{
    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    private const int Start = 39000;

    private static readonly SeedInfo Seed = new("two-colony-trade", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static SeedFacts Facts() => new(new Dictionary<string, string>
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200", ["caravan"] = "5000",
    });

    private static readonly string[] Rows = ["sitter-take", "sitter-back", "sitter-refuse", "sitter-grant", "sitter-join", "sitter-guards"];

    private static ScenarioPlan Build(string row) =>
        Scenarios.Build(new ScenarioOptions(row, Seed, "/runs/r", Scenarios.DefaultTicks(row), Facts: Facts()));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static int T(int timer) => Start + timer;

    private static RestartInstanceAfterQuit ARestart(ScenarioPlan plan) => plan.Actions.OfType<RestartInstanceAfterQuit>().Single();

    private static string Root(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative);
    }

    // ---- registration ----

    [Test]
    public void TheRows_AreRegistered_NeedNoDebugMode_AndTheirFramesFit()
    {
        foreach (var row in Rows)
        {
            Scenarios.AllNames.Should().Contain(row);
            Scenarios.DefaultTicks(row).Should().Be(SitterScenarios.DefaultTicks(row));
            Scenarios.TicksRefusal(row, SitterScenarios.MinTicks(row) - 1).Should().NotBeNull();
            Scenarios.TicksRefusal(row, SitterScenarios.MinTicks(row)).Should().BeNull();
            Scenarios.NeedsDebugMode(row).Should().BeFalse();
            Build(row).Name.Should().Be(row);
            Scenarios.PlannedMinutes(row, Scenarios.DefaultTicks(row)).Should().BeGreaterThan(0);
        }
    }

    [Test]
    public void TheRows_NeedASeedWithTwoAsyncColonies_AndTheRefuseRowNeedsTheCaravanFact()
    {
        foreach (var row in Rows)
        {
            var one = new SeedInfo("mf", true, true, 16, [0], null, 0, 0);
            Scenarios.Refusal(row, one).Should().Contain("async time, multifaction and two colonies");
            var noMf = new SeedInfo("x", false, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], 0, 0);
            Scenarios.Refusal(row, noMf).Should().NotBeNull();
            Scenarios.Refusal(row, Seed).Should().BeNull();
        }

        SitterScenarios.MissingFact("sitter-refuse", null).Should().Be("caravan");
        SitterScenarios.MissingFact("sitter-refuse", Facts()).Should().BeNull();
        SitterScenarios.MissingFact("sitter-take", null).Should().BeNull();
    }

    [Test]
    public void TheServerRunsOwned_WithHoldMaps_AndBothPlayersAreAddedToTheirColonies()
    {
        foreach (var row in Rows)
        {
            var p = Build(row);
            p.Settings.ExtraToml.Should().Contain("factions = \"Owned\"").And.Contain("holdMaps = true");
            p.Actions.OfType<ConsoleAt>().Select(c => c.Command).Should().Contain(["faction add HarnessA 16", "faction add HarnessB 18"]);
        }
    }

    // ---- the keys and the verb ----

    [TestCase("sitters - none", null)]
    [TestCase("sitting - 16", null)]
    [TestCase("pawn-alive $ap 1", null)]
    [TestCase("sitter-guards - ok", null)]
    [TestCase("sitter-refusals banish 1", null)]
    [TestCase("sitter-refusals owner >=1", null)]
    [TestCase("sitter-messages - 1", null)]
    [TestCase("chat-lines (a_member_was_back) >=1", null)]
    [TestCase("sitters x none", "expect-read: sitters takes - as its subject, got 'x'")]
    [TestCase("pawn-alive - 1", "expect-read: pawn-alive needs a thing id, got '-'")]
    [TestCase("sitter-refusals trade 1", "expect-read: sitter-refusals needs one of any, banish, abandon, enter, settle, owner, guard, got 'trade'")]
    [TestCase("chat-lines a;b 1", "expect-read: chat-lines needs a text of letters, digits and _ ( ) . , ' : / -, got 'a;b'")]
    public void TheNewKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheNewKeys_AreOneBlockOfTheTable_AndReadThroughMpOnly()
    {
        var keys = DlcChecks.ReadKeys.Select(k => k.Key).ToList();
        keys.Skip(keys.IndexOf("sitters")).Take(7).Should().Equal("sitters", "sitting", "pawn-alive", "sitter-guards", "sitter-refusals",
            "sitter-messages", "chat-lines");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        foreach (var key in new[] { "sitters", "sitting", "pawn-alive", "sitter-guards", "sitter-refusals", "sitter-messages", "chat-lines" })
            verbs.Should().Contain($"case \"{key}\":");
        // Pure reads: no command and no send. The verb is the only writer, and it sends the product's own synced methods.
        var driver = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        driver.Should().Contain("SitterGuard.MissingGuards").And.Contain("PawnBanishUtility.Banish(").And.Contain("SettleInEmptyTileUtility.Settle(");
        driver.Should().NotContain("Rand.").And.NotContain(".Send(");
    }

    [TestCase("banish 5", null)]
    [TestCase("banish $ap", null)]
    [TestCase("abandon 0", null)]
    [TestCase("enter $caravan 1", null)]
    [TestCase("settle 5000", null)]
    [TestCase("", "sitter-try takes a kind: banish, abandon, enter, settle")]
    [TestCase("trade 1", "sitter-try: the kind must be one of banish, abandon, enter, settle, got 'trade'")]
    [TestCase("banish", "sitter-try banish takes 1 argument, got 0")]
    [TestCase("enter 1", "sitter-try enter takes 2 arguments, got 1")]
    [TestCase("banish x-y", "sitter-try banish: argument 1 must be an id or a $name, got 'x-y'")]
    public void TheVerb_TakesItsKinds(string args, string? reason) =>
        SitterRows.CheckSitterTry(args.Length == 0 ? [] : args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheVerb_IsWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["sitter-try"].Should().Be((2, 3));
        var act = () => PlanParser.Parse(Header + "when playing do sitter-try trade 1\n");
        act.Should().Throw<PlanException>().WithMessage("*the kind must be one of*");
        PlanParser.Parse(Header + "when playing do sitter-try banish $ap\n").Steps.Single().Verb.Should().Be("sitter-try");
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"sitter-try\"] = runner => new SitterTryVerb(runner)");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("`sitter-try");
    }

    // ---- the lines and the texts are the product's ----

    [Test]
    public void TheRefusalLines_AreTheOnesTheProductWrites()
    {
        SitterRows.IsSitterRefusal(SitterTexts.RefusedLog("Trade", 17)).Should().BeTrue();
        SitterRows.KeysOf(SitterTexts.RefusedLog("SyncMethod RimWorld.PawnBanishUtility::Banish(Verse.Pawn)", 17)).Should().Equal("any", "banish");
        SitterRows.KeysOf(SitterTexts.RefusedLog("SyncMethod RimWorld.Planet.SettlementAbandonUtility::Abandon(X)", 17)).Should().Equal("any", "abandon");
        SitterRows.KeysOf(SitterTexts.RefusedLog("Caravan order to another colony's map", 17)).Should().Equal("any", "enter");
        SitterRows.KeysOf(SitterTexts.RefusedLog("SyncMethod RimWorld.Planet.SettleInEmptyTileUtility::Settle(X)", 17)).Should().Equal("any", "settle");
        SitterRows.KeysOf(SitterTexts.RefusedLog("Trade", 17)).Should().Equal("any");

        // SessionIssuer.Allows writes `<what>: refused a command from faction N, the owner's faction is M.`
        var issuer = File.ReadAllText(Root("Source/Client/Persistent/SessionIssuer.cs"));
        issuer.Should().Contain("{what}: refused a command from faction {id}, the owner's faction is {Id(owner)}.");
        var owner = "SyncMethod RimWorld.PawnBanishUtility::Banish(Verse.Pawn): refused a command from faction 18, the owner's faction is 16.";
        // The owner check's line counts under `owner` alone: the kind keys count the sitter's refusals, so the phase 2 count of one
        // banish is not 2 after the phase 1 owner refusal (rig round 6: `sitter-refusals banish` expected 1, read 2)
        SitterRows.KeysOf(owner).Should().Equal("owner");
        SitterRows.KeysOf("Colony difficulty: refused a command from faction 18, the owner's faction is 16.").Should().BeEmpty();
        SitterRows.KeysOf("something else").Should().BeEmpty();
        SitterRows.Prefix.Should().Be("Sitter: refused ");
    }

    [Test]
    public void TheChatTexts_AreTheProductsWords()
    {
        string F(string text) => text.Replace(' ', '_');
        SitterScenarios.ClampText.Should().Be(F(SitterTexts.Clamped(48)));
        SitterTexts.AccountsOff("HarnessB").Should().StartWith(SitterScenarios.AccountsOffText.Replace('_', ' '));
        SitterTexts.ColonyHasSitter.Should().StartWith(SitterScenarios.HasSitterText.Replace('_', ' '));
        SitterScenarios.NoGrantText.Should().Be(F(SitterTexts.NoGrantToEnd));
        SitterTexts.GrantedToSitter("HarnessA", "Colony", DateTime.UtcNow).Should().Contain(SitterScenarios.GrantedToSitterText.Replace('_', ' '));
        SitterScenarios.SitterCannotGrantText.Should().Be(F(SitterTexts.SitterCannotGrant));
        SitterScenarios.NotInColonyText.Should().Be(F(SitterTexts.Spectators));
        File.ReadAllText(Root("Source/Common/ChatCommands/BuiltIn/FactionCommand.cs")).Should().Contain(SitterScenarios.NotInColonyText.Replace('_', ' '));
        SitterTexts.Mail("HarnessB", "Colony", true, 5, SitterEndReason.OwnerBack, null, 0, 0).Should().Contain("(a member was back)");
        foreach (var text in new[] { SitterScenarios.ClampText, SitterScenarios.AccountsOffText, SitterScenarios.HasSitterText,
                     SitterScenarios.NoGrantText, SitterScenarios.GrantedToSitterText, SitterScenarios.SitterCannotGrantText,
                     SitterScenarios.NotInColonyText, "(a_member_was_back)" })
            SitterRows.IsChatText(text).Should().BeTrue(text);
        SitterTexts.Clamped(48).Should().Contain("48", "the default sitterMaxHours of the server is 48");
    }

    [Test]
    public void TheMessageThatTheMessageKeyCounts_IsTheSitterRefusalText()
    {
        var text = SitterTexts.Refused(null);
        text.Substring(0, text.IndexOf('.') + 1).Should().Be("A colony sitter cannot do this.");
    }

    // ---- the plans ----

    [Test]
    public void EveryPlan_ParsesBack_HasNoStepThatWaitsOnASignal_AndEndsWithTheCheckAndTheMark()
    {
        foreach (var row in Rows)
        {
            var p = Build(row);
            var restart = p.Actions.OfType<RestartInstanceAfterQuit>().FirstOrDefault();
            var plans = new List<Plan> { p.PlanB };
            // A's first plan ends with its quit save when A leaves: its checks are in the plan of its return
            plans.Add(restart?.Plan ?? p.PlanA);
            if (restart != null)
                plans.Add(p.PlanA);
            foreach (var plan in plans)
            {
                PlanParser.Parse(PlanText.Format(plan)).Steps.Count.Should().Be(plan.Steps.Count, row);
                // R-SIT3's second plan waits for the results of its own steps: the caravan's walk to the settle tile is as long as the
                // world makes it, so each step after it runs on the signal of the one before (raised by that plan's wait-caravan and
                // wait-read), never on a rig signal and never on a signal that no earlier step of the plan raises.
                var own = plan == restart?.Plan && row == "sitter-refuse";
                var raised = new List<string> { "end" };
                foreach (var step in plan.Steps)
                {
                    if (step.Condition.Kind == ConditionKind.Event)
                        (own ? raised : ["end"]).Should().Contain(step.Condition.Name, row);
                    if (own && step.Verb == "wait-caravan") raised.Add(step.Args[2]);
                    if (own && step.Verb == "wait-read") raised.Add(step.Args[3]);
                }

                if (plan != p.PlanA || restart == null)
                    plan.Steps.Should().Contain(s => s.Verb == "expect-no-error", row);
            }
        }
    }

    [Test]
    public void EveryPlan_RunsItsStepsInTimerOrder()
    {
        foreach (var row in Rows)
        {
            var p = Build(row);
            foreach (var plan in new[] { p.PlanA, p.PlanB })
            {
                var timers = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Select(s => s.Condition.Number).ToList();
                timers.Should().BeInAscendingOrder($"{row}: a step that waits for a later timer holds every step after it");
            }
        }
    }

    [Test]
    public void SitterRefuse_ConfirmsTheLeaveList_WhichStopsAWindowedQuitSaveAtTheCaravanWarning()
    {
        // Rig round 8 (S2): A's quit-save hit the leave list (`leavecheck via=quit-save kinds=caravan`); a windowed instance leaves that
        // list to a person, so A never left and phase 2 never began. `quit-save anyway` presses its Leave anyway.
        var quits = Build("sitter-refuse").PlanA.Steps.Where(s => s.Verb == "quit-save").ToList();
        quits.Should().ContainSingle().Which.Args.Should().Equal("anyway");
        var steps = Build("sitter-refuse").PlanA.Steps.Select(Line).ToList();
        steps.IndexOf(steps.Single(l => l.EndsWith("quit-save anyway"))).Should().BeLessThan(steps.FindIndex(l => l.EndsWith(" quit")));
        // The written step parses back, and only `anyway` is an argument.
        var plan = PlanParser.Parse(Header + "when playing do quit-save anyway\n");
        plan.Steps.Should().ContainSingle().Which.Args.Should().Equal("anyway");
        var act = () => PlanParser.Parse(Header + "when playing do quit-save now\n");
        act.Should().Throw<PlanException>().Where(e => e.Reason == "quit-save: the argument must be anyway, got 'now'");
        // The driver presses the list in a windowed instance only when the step said so.
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/LeaveVerbs.cs"));
        verbs.Should().Contain("Application.isBatchMode || PressWhenWindowed");
        File.ReadAllText(Root("Source/HarnessDriver/GameVerbs.cs")).Should().Contain("LeaveEvents.PressWhenWindowed = args.Count == 1");
        // The other sitter rows (batch-capable) keep the plain quit save.
        foreach (var row in Rows.Where(r => r != "sitter-refuse" && r != "sitter-guards"))
            Build(row).PlanA.Steps.Where(s => s.Verb == "quit-save").Should().OnlyContain(s => s.Args.Count == 0, row);
    }

    [Test]
    public void TheRowsThatLeave_HaveARestartOfAWithTheReturnDelay_AndTheOthersHaveNone()
    {
        foreach (var row in Rows.Where(r => r != "sitter-guards"))
        {
            var p = Build(row);
            ARestart(p).DelaySeconds.Should().Be(SitterScenarios.ReturnDelaySeconds(row));
            p.PlanA.Steps.Select(Line).Should().Contain(l => l.EndsWith("quit-save") || l.EndsWith("quit-save anyway"));
            p.PlanA.Steps.Select(Line).Should().Contain(l => l.Contains("chat /sitter HarnessB"));
        }

        Build("sitter-guards").Actions.OfType<RestartInstanceAfterQuit>().Should().BeEmpty();
        Build("sitter-join").JoinPointBeforeRejoin.Should().BeTrue();
        Build("sitter-join").Actions.OfType<ConsoleAt>().Should()
            .Contain(new ConsoleAt(T(SitterScenarios.TakeAt + SitterScenarios.JoinPointAfterTake), "joinpoint"));
        (SitterScenarios.JoinRejoinGap).Should().BeGreaterThanOrEqualTo(800, "the join point must complete before the rejoin");
    }

    [Test]
    public void TheReturnOfA_FitsInTheRun_AtTheFastestPaceOfTheRig()
    {
        // A's exit, the delay and the load (90 s) at 53 timers a second, then the steps A has after it, must end before the run does.
        foreach (var row in Rows.Where(r => r != "sitter-guards"))
        {
            var ticks = SitterScenarios.DefaultTicks(row);
            var returnAt = SitterScenarios.QuitAt + 53 * (SitterScenarios.ReturnDelaySeconds(row) + 90);
            (ticks - returnAt).Should().BeGreaterThanOrEqualTo(3200, row);
        }
    }

    [Test]
    public void ARowThatNeedsTheSitOpen_ReadsItWhileAIsAway_AndAReturnsAfterBHasFinished()
    {
        // B's last read of a row that has the sit open lies before A can be back at the slowest pace of the rig (30 timers a second).
        foreach (var (row, lastSat) in new[]
                 {
                     ("sitter-take", SitterScenarios.TakeAt + 2400 + 600), ("sitter-grant", SitterScenarios.TakeAt + 600 + 800 + 600),
                     ("sitter-refuse", SitterScenarios.TakeAt + 600 + 4 * 700),
                 })
        {
            var back = SitterScenarios.QuitAt + 30 * SitterScenarios.ReturnDelaySeconds(row);
            lastSat.Should().BeLessThan(back, row);
        }
    }

    // ---- the walk against a model ----

    [Flags]
    private enum Wrong
    {
        None = 0, HoldNeverLifts = 1, BanishGoesThrough = 2, RefusedTwice = 4, NoMessage = 8, GuardMissing = 16, NoClampText = 32,
        TakeNeverHappens = 64, OwnerCheckMissing = 128, SettleGoesThrough = 256, OwnerBlocked = 512, CaravanStaysPut = 1024,
    }

    private sealed class Model
    {
        public Wrong Wrong;
        public int Start, Ticks;
        public bool Sitting, Lifted, Away, Sat;
        // After /sitter back the sitter's own colony stays held until its player presses the speed on its map (rig round 6)
        public bool Backed, OwnLifted;
        public string Own = "18";
        public int Any, Owner, Messages;
        public Dictionary<string, int> Kinds = new();
        public bool PawnAlive = true, CaravanThere = true, MapThere = true;
        // The seed's caravan stands on B's settlement tile, where vanilla's Settle cannot work (the synced command refuses it): an owner's
        // settle sets CaravanThere false only after a caravan-goto moved it to a valid empty tile.
        public bool OnSettlement = true, NewMap;
        public int Guard;
        public bool Owners;
        public bool Banished;
        public int MapTicks;
        public bool ClampSaid, HasSitterSaid;
        public int CannotGrant, NotInColony;

        public int Rel(int timer) => timer - Start;

        public void Step(int timer, PlanStep step)
        {
            var args = step.Args;
            if (step.Verb == "chat" && args.Count >= 2 && args[0] == "/sitter" && args[1] == "take" && !Wrong.HasFlag(Wrong.TakeNeverHappens))
                Sitting = Sat = true;
            else if (step.Verb == "chat" && args.Count >= 2 && args[0] == "/sitter" && args[1] == "back")
            {
                Sitting = false;
                Backed = true;
            }
            else if (step.Verb == "chat" && args.Count >= 3 && args[1] == "HarnessB" && args[2] == "999")
                ClampSaid = !Wrong.HasFlag(Wrong.NoClampText);
            else if (step.Verb == "chat" && args.Count >= 3 && args[1] == "HarnessB" && args[2] == "5")
                HasSitterSaid = true;
            // The product's answers while B sits (SitterServiceTest): a grant with the colony's id reaches the sitter rule, a grant
            // without it and the invite find a sitter in no colony of his own.
            else if (step.Verb == "chat" && args.Count == 4 && args[0] == "/sitter" && args[1] == "HarnessA")
                CannotGrant++;
            else if (step.Verb == "chat" && args.Count == 3 && args[0] == "/sitter" && args[1] == "HarnessA")
                NotInColony++;
            else if (step.Verb == "chat" && args.Count == 3 && args[0] == "/faction" && args[1] == "invite")
                NotInColony++;
            else if (step.Verb == "speed" && args.Count == 2 && args[1] == "0" && Sitting && !Wrong.HasFlag(Wrong.HoldNeverLifts))
                Lifted = true;
            else if (step.Verb == "speed" && args.Count == 2 && args[1] == "1" && Backed)
                OwnLifted = true;
            else if (step.Verb == "caravan-goto" && !Wrong.HasFlag(Wrong.CaravanStaysPut))
                OnSettlement = false;
            else if (step.Verb == "sitter-try")
                Try(args[0]);
        }

        private void Try(string kind)
        {
            if (!Sitting)
            {
                if (Owners)
                {
                    // the owner's own command: it works
                    if (kind == "banish") PawnAlive = false;
                    if (kind == "settle" && !OnSettlement)
                    {
                        CaravanThere = false;
                        NewMap = true;
                    }
                    else if (kind == "settle")
                        Guard++; // the product's guard refuses a settle from the settlement tile (the forced one of the row)

                    if (kind == "abandon") MapThere = false;
                    return;
                }

                // a player of another colony, no sitter: the owner check refuses it
                if (Wrong.HasFlag(Wrong.OwnerCheckMissing))
                {
                    if (kind == "banish") PawnAlive = false;
                    return;
                }

                Owner++;
                return;
            }

            var lines = Wrong.HasFlag(Wrong.RefusedTwice) ? 2 : 1;
            Any += lines;
            Kinds[kind] = Kinds.GetValueOrDefault(kind) + lines;
            if (!Wrong.HasFlag(Wrong.NoMessage)) Messages = 1;
            if (kind == "banish" && Wrong.HasFlag(Wrong.BanishGoesThrough)) PawnAlive = false;
            if (kind == "settle" && Wrong.HasFlag(Wrong.SettleGoesThrough)) CaravanThere = false;
        }

        public string Read(int timer, string key, string subject)
        {
            var rel = Rel(timer);
            var late = rel >= Ticks - 1000; // A is back and has run its own commands
            switch (key)
            {
                case "sitter-guards": return Wrong.HasFlag(Wrong.GuardMissing) ? "Caravan_PathFollower.StartPath" : "ok";
                case "sitters": return Sitting && !late ? "7:16" : "none";
                case "sitting": return Sitting && !late ? "16" : "none";
                case "own-faction": return Sitting && !late ? "16" : Own;
                case "held-maps":
                    if (late) return "none";
                    if (Sitting) return Lifted ? "1" : "0,1";
                    return Backed && !OwnLifted ? "0,1" : "0";
                case "map-ticks": return Lifted ? (++MapTicks).ToString() : "5";
                case "pawn-alive": return late && !Wrong.HasFlag(Wrong.OwnerBlocked) ? "0" : PawnAlive ? "1" : "0";
                // FreeColonistsSpawnedCount counts the viewer's own colony: B reads 0 on A's map until it sits A's colony (rig round 6)
                case "colonists": return late && !Wrong.HasFlag(Wrong.OwnerBlocked) ? "none" : MapThere ? (Sat ? "4" : "0") : "none";
                case "caravan-pos": return late && !Wrong.HasFlag(Wrong.OwnerBlocked) ? "none" : CaravanThere ? "tile=1,next=2,left=4.000" : "none";
                case "sitter-messages": return Messages.ToString();
                case "sitter-refusals":
                    var n = subject switch { "owner" => Owner, "any" => Any, _ => Kinds.GetValueOrDefault(subject) };
                    return n.ToString();
                case "chat-lines":
                    if (subject.StartsWith("The_longest")) return ClampSaid ? "1" : "0";
                    if (subject.StartsWith("This_colony_has_a_sitter")) return HasSitterSaid ? "1" : "0";
                    if (subject == SitterScenarios.SitterCannotGrantText) return CannotGrant.ToString();
                    if (subject == SitterScenarios.NotInColonyText) return NotInColony.ToString();
                    return "1";
                default: return "none";
            }
        }
    }

    private static RowWalker.Walked WalkB(string row, Wrong wrong, out Model model)
    {
        var p = Build(row);
        model = new Model { Wrong = wrong, Start = Start, Ticks = Scenarios.DefaultTicks(row) + Start };
        var m = model;
        m.Ticks = Scenarios.DefaultTicks(row);
        return RowWalker.Walk(p.PlanB, Start, (timer, key, subject) => m.Read(timer, key, subject), m.Step);
    }

    private static string Failures(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [TestCase("sitter-take")]
    [TestCase("sitter-refuse")]
    [TestCase("sitter-grant")]
    [TestCase("sitter-guards")]
    public void TheRightProduct_PassesEveryCheck_AndTheWalkFinishes(string row)
    {
        var w = WalkB(row, Wrong.None, out _);
        w.Finished.Should().BeTrue(row);
        w.Failed.Where(s => s.Step.Verb != "precondition").Should().BeEmpty(Failures(w));
        w.Steps.Where(s => s.Step.Verb == "precondition").Should().OnlyContain(s => s.Ok, "the preconditions come about on the right product");
    }

    [Test]
    public void ATakeThatNeverHappens_FailsTheTakeRowOnTheFactionItReads_AndEndsTheRefuseRowInconclusive()
    {
        var take = WalkB("sitter-take", Wrong.TakeNeverHappens, out _);
        take.Failed.Should().Contain(s => s.Step.Verb == "expect-read" && s.Text.Contains("own-faction"));
        var refuse = WalkB("sitter-refuse", Wrong.TakeNeverHappens, out _);
        refuse.Failed.Should().Contain(s => s.Step.Verb == "precondition", "the row needs the sit and does not test the take");
    }

    [Test]
    public void AHoldThatNeverLifts_FailsTheTakeRowOnTheHeldMapsAndTheClock()
    {
        var w = WalkB("sitter-take", Wrong.HoldNeverLifts, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("held-maps"));
        w.Failed.Should().Contain(s => s.Text.Contains("map-ticks"));
    }

    [Test]
    public void ABanishThatGoesThroughForASitter_FailsTheRefuseRow()
    {
        var w = WalkB("sitter-refuse", Wrong.BanishGoesThrough, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("pawn-alive"));
    }

    [Test]
    public void ARefusalJudgedTwice_FailsTheRefuseRowOnTheLineCount()
    {
        var w = WalkB("sitter-refuse", Wrong.RefusedTwice, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("sitter-refusals banish"));
    }

    [Test]
    public void ARefusalThatShowsNoMessageToTheActor_FailsTheRefuseRow()
    {
        var w = WalkB("sitter-refuse", Wrong.NoMessage, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("sitter-messages"));
    }

    [Test]
    public void ASettleThatGoesThroughForASitter_FailsTheRefuseRow()
    {
        var w = WalkB("sitter-refuse", Wrong.SettleGoesThrough, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("caravan-pos"));
    }

    [Test]
    public void AMissingOwnerCheck_LetsAnotherColonyBanish_AndFailsTheRefuseRow()
    {
        var w = WalkB("sitter-refuse", Wrong.OwnerCheckMissing, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("pawn-alive"));
        w.Failed.Should().Contain(s => s.Text.Contains("sitter-refusals owner"));
    }

    [Test]
    public void AnOwnerWhoseOwnCommandsAreBlocked_FailsTheEndReadsOfTheRefuseRow()
    {
        var w = WalkB("sitter-refuse", Wrong.OwnerBlocked, out _);
        w.Failed.Should().Contain(s => s.Text.Contains("pawn-alive")).And.Contain(s => s.Text.Contains("colonists"))
            .And.Contain(s => s.Text.Contains("caravan-pos"));
    }

    [Test]
    public void AMissingGuard_FailsTheGuardsRowOnBothRoles_AndNamesIt()
    {
        var p = Build("sitter-guards");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var m = new Model { Wrong = Wrong.GuardMissing, Start = Start, Ticks = Scenarios.DefaultTicks("sitter-guards"), Own = plan == p.PlanA ? "16" : "18" };
            var w = RowWalker.Walk(plan, Start, (t, k, s) => m.Read(t, k, s), m.Step);
            w.Failed.Should().ContainSingle(s => s.Text.Contains("sitter-guards")).Which.Text.Should().Contain("Caravan_PathFollower.StartPath");
        }
    }

    [Test]
    public void AMissingGuard_EndsTheGuardsRowFailCheck_NotInconclusive_AndOnlyThatRow()
    {
        const string line = "Sitter guard Caravan_PathFollower.StartPath is not applied: the method was not found. " +
                            "A sitter can still send a caravan to attack or to enter another colony's map.";
        string Error(string text) => $"error key={ErrorKey.Hex(Fnv64.Of(text))} text={text}";
        RunFacts Run(string scenario, bool missing, bool oneSide = false)
        {
            // What the row's plan writes for a missing guard on a role: the error line and the failed `sitter-guards - ok` check.
            string[] Events(bool bad) => !bad ? Recordings.CleanEvents() : Recordings.CleanEvents(Error(line),
                "check verb=expect-read ok=false text=sitter-guards - ok: read Caravan_PathFollower.StartPath");
            var run = Recordings.CleanPairRun() with { Scenario = scenario };
            return run with
            {
                Instances = [Recordings.Instance("a", LaunchMode.Batch, Events(missing)),
                    Recordings.Instance("b", LaunchMode.Batch, Events(missing && !oneSide))]
            };
        }

        var verdict = Verdict.Decide(Run("sitter-guards", true), Recordings.Known);
        verdict.Result.Should().Be("fail");
        verdict.Reason.Should().Be("check");
        verdict.Detail.Should().Contain("sitter-guards - ok").And.Contain("Caravan_PathFollower.StartPath");
        verdict.Errors.Reasons.Should().BeEmpty();
        verdict.Errors.ByRole["a"].Should().Be(new ErrorCounts(2, 0), "the atlas line and the guard line are both known on this row");
        // A guard missing on one role only still fails that role's check and is not a one-sided error.
        Verdict.Decide(Run("sitter-guards", true, oneSide: true), Recordings.Known).Reason.Should().Be("check");
        Verdict.Decide(Run("sitter-guards", false), Recordings.Known).Result.Should().Be("pass");

        // Every other row, and a run that names no row, still reads the line as an unknown error.
        foreach (var other in new[] { "sitter-take", "sitter-refuse", "sitter-grant", "sitter-join", "sitter-back", "pair-run" })
        {
            var v = Verdict.Decide(Run(other, true), Recordings.Known);
            v.Result.Should().Be("inconclusive", other);
            v.Reason.Should().Contain("error-unknown", other);
        }

        RowKnownErrors.Covers("sitter-guards", line).Should().BeTrue();
        RowKnownErrors.Covers("sitter-guards", "Sitter guard X is not applied: why.").Should().BeTrue();
        RowKnownErrors.Covers("sitter-guards", "Something else is not applied: the field").Should().BeFalse();
        RowKnownErrors.Covers("sitter-guards", "Exception during ticking. Sitter guard X is not applied: ").Should().BeFalse();
        RowKnownErrors.Covers(null, line).Should().BeFalse();
        RowKnownErrors.ByScenario.Keys.Should().Equal("sitter-guards");
    }

    [Test]
    public void EveryMissingGuardLineOfTheClient_IsCoveredByTheGuardsRowsPattern()
    {
        // The three places that log a missing guard (SitterCaravanPath, SitterDialogOptions, PodGiftPatches): the texts are built there
        // from a name and a reason; the pattern must cover each form, and the source must still write them.
        var caravan = File.ReadAllText(Root("Source/Client/Factions/SitterCaravanPath.cs"));
        var dialog = File.ReadAllText(Root("Source/Client/Factions/SitterDialogOptions.cs"));
        var pods = File.ReadAllText(Root("Source/Client/Persistent/PodGiftPatches.cs"));
        caravan.Should().Contain("Sitter guard {action.Name}.{name} is not applied: the field was not found.")
            .And.Contain("Sitter guard Caravan_PathFollower.StartPath is not applied: the method was not found.");
        dialog.Should().Contain("Sitter guard {name} is not applied: {why}.");
        pods.Should().Contain("Sitter guard TransportersArrivalAction_GiveToCaravan.caravan is not applied: the field was not found.");
        foreach (var text in new[]
                 {
                     "Sitter guard Page_Foo.name is not applied: the field was not found. A sitter can still send a caravan.",
                     "Sitter guard Caravan_PathFollower.StartPath is not applied: the method was not found. A sitter",
                     "Sitter guard Dialog_Trade (Accept) is not applied: 0 lambdas call X.Y, one was expected. A sitter's click",
                     "Sitter guard TransportersArrivalAction_GiveToCaravan.caravan is not applied: the field was not found. A sitter's",
                 })
            RowKnownErrors.Covers("sitter-guards", text).Should().BeTrue(text);
        // The guard rows' pattern is not in the reviewed list, so the other rows and the server never see it as known.
        File.ReadAllText(Root("tools/harness/known-errors.txt")).Should().NotContain("Sitter guard");
    }

    [Test]
    public void TheGrantRow_SendsTheGrantWithTheColonyId_AndTheTextsAreTheServicesRealAnswers()
    {
        var p = Build("sitter-grant");
        var b = p.PlanB.Steps.Select(Line).ToList();
        var explicitGrant = b.FindIndex(l => l.EndsWith("chat /sitter HarnessA 2 16"));
        var invite = b.FindIndex(l => l.EndsWith("chat /faction invite HarnessA"));
        var plain = b.FindIndex(l => l.EndsWith("chat /sitter HarnessA 2"));
        new[] { explicitGrant, invite, plain }.Should().BeInAscendingOrder().And.NotContain(-1);
        b.Should().ContainSingle(l => l.EndsWith("expect-read chat-lines A_sitter_cannot_let_anyone_sit. 1"));
        b.Should().Contain(l => l.EndsWith("expect-read chat-lines You_are_not_in_a_colony_of_your_own. 1"));
        b.Should().Contain(l => l.EndsWith("expect-read chat-lines You_are_not_in_a_colony_of_your_own. 2"));
        // The row's texts and the service's answers are compared in SitterServiceTest.TheSitterGrantRow...
        SitterScenarios.SitterCannotGrantText.Should().Be(SitterTexts.SitterCannotGrant.Replace(' ', '_'));
    }

    [Test]
    public void TheRefuseRow_ReadsTheMessage200TimersAfterTheRefusal_AndEnterWithoutAnOptionIsAPrecondition()
    {
        var p = Build("sitter-refuse");
        var b = p.PlanB.Steps.ToList();
        var banish = b.Last(s => s.Verb == "sitter-try" && s.Args[0] == "banish");
        var message = b.Single(s => s.Verb == "expect-read" && s.Args[0] == "sitter-messages" && s.Args[2] == "1");
        (message.Condition.Number - banish.Condition.Number).Should().Be(200);
        b.IndexOf(message).Should().BeLessThan(b.FindIndex(s => s.Verb == "expect-read" && s.Args[0] == "sitter-refusals" && s.Args[1] == "banish" && s.Args[2] == "1"));

        var verbs = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        verbs.Should().Contain("Mp.CanEnterCaravan(caravan, map, out var reason)")
            .And.Contain("Checks.WritePrecondition(runner, \"enter-option\", false, \"run\"");
    }

    [Test]
    public void AClampThatIsNotSaid_FailsTheGrantRow_AndTheOtherTextsAreChecked()
    {
        var w = WalkB("sitter-grant", Wrong.None, out _);
        w.Steps.Should().Contain(s => s.Step.Verb == "expect-read" && s.Step.Args[0] == "chat-lines");
        // A's plan carries the clamp, the accounts-off warning and the second grant's refusal.
        var p = Build("sitter-grant");
        var m = new Model { Wrong = Wrong.NoClampText, Start = Start, Ticks = Scenarios.DefaultTicks("sitter-grant") };
        var a = RowWalker.Walk(p.PlanA, Start, (t, k, s) => m.Read(t, k, s), m.Step);
        a.Failed.Should().ContainSingle(s => s.Text.Contains("The_longest"));
        new Model { Start = Start }.Read(0, "chat-lines", "x").Should().Be("1");
        var right = new Model { Start = Start, Ticks = Scenarios.DefaultTicks("sitter-grant") };
        RowWalker.Walk(p.PlanA, Start, (t, k, s) => right.Read(t, k, s), right.Step).Failed.Should().BeEmpty();
    }

    [Test]
    public void TheRefuseRow_NeedsAWindowedB_BecauseTheEnterOrderBuildsFloatMenuOptions()
    {
        SitterScenarios.ModeRefusal("sitter-refuse", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--windowed").And.Contain("Verse.Text");
        SitterScenarios.ModeRefusal("sitter-refuse", LaunchMode.Windowed, LaunchMode.Batch).Should().NotBeNull("--mixed makes only A windowed");
        SitterScenarios.ModeRefusal("sitter-refuse", LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull();
        foreach (var row in Rows.Where(r => r != "sitter-refuse"))
            SitterScenarios.ModeRefusal(row, LaunchMode.Batch, LaunchMode.Batch).Should().BeNull(row);
        File.ReadAllText(Root("Source/Harness/RunCommand.cs")).Should().Contain("SitterScenarios.ModeRefusal(scenario, launchA, launchB)");
    }

    [Test]
    public void TheRefuseRow_ReadsAMapsColonistsOnBOnlyAsAMapThatStands_UntilBSitsTheColony()
    {
        // B's own colony is not A's, so `colonists` (the viewer's free colonists) reads 0 on A's map in phase 1
        var b = Build("sitter-refuse").PlanB.Steps.Select(Line).ToList();
        var take = b.FindIndex(l => l.Contains("chat /sitter take"));
        b.Take(take).Where(l => l.Contains("expect-read colonists 0")).Should().ContainSingle().Which.Should().EndWith("colonists 0 !none");
        b.Skip(take).Where(l => l.Contains("expect-read colonists 0 >=1")).Should().ContainSingle();
    }

    [Test]
    public void TheSitterIsRefusedBeforeItsOwnerCommands_InTheRefusePlansOrder()
    {
        var p = Build("sitter-refuse");
        var b = p.PlanB.Steps.Select(Line).ToList();
        var forged = b.FindIndex(l => l.Contains("sitter-try banish $ap"));
        var take = b.FindIndex(l => l.Contains("chat /sitter take"));
        var sat = b.FindIndex(l => l.Contains("precondition sitting - 16 sat-in"));
        var banish2 = b.FindIndex(take, l => l.Contains("sitter-try banish $ap"));
        var abandon = b.FindIndex(banish2, l => l.Contains("sitter-try abandon 0"));
        var enter = b.FindIndex(abandon, l => l.Contains("sitter-try enter 5000 1"));
        var settle = b.FindIndex(enter, l => l.Contains("sitter-try settle 5000"));
        new[] { forged, take, sat, banish2, abandon, enter, settle }.Should().BeInAscendingOrder().And.NotContain(-1);
        // the owner's side: settle, banish, abandon in that order (the colony keeps a settlement, so the game does not end)
        var a2 = ARestart(p).Plan.Steps.Select(Line).ToList();
        var s2 = a2.FindLastIndex(l => l.Contains("sitter-try settle 5000"));
        var b2 = a2.FindIndex(l => l.Contains("sitter-try banish $ap"));
        var c2 = a2.FindIndex(l => l.Contains("sitter-try abandon 0"));
        new[] { s2, b2, c2 }.Should().BeInAscendingOrder().And.NotContain(-1);
        // the caravan leaves B's settlement tile first: the seed's caravan stands on it and a settle there is refused
        var bind = a2.FindIndex(l => l.EndsWith("bind-settle-tile settleTile 5000"));
        var go = a2.FindIndex(l => l.EndsWith("caravan-goto 5000 $settleTile"));
        var wait = a2.FindIndex(l => l.EndsWith("wait-caravan 5000 $settleTile onsettletile"));
        new[] { bind, go, wait, s2 }.Should().BeInAscendingOrder().And.NotContain(-1);
        a2[s2].Should().StartWith("event onsettletile ");
        a2.Should().Contain(l => l.EndsWith("expect-read sitter-refusals any $r0"));
    }

    // The owner's plan of R-SIT3 against a small model: the settle works only once the caravan has left the settlement tile, and the
    // row then reads a new map and the caravan gone. The sitter's settles are in B's plan and are untouched (WalkB above).
    private static RowWalker.Walked WalkOwner(Wrong wrong, out Model model)
    {
        var p = Build("sitter-refuse");
        var m = model = new Model { Wrong = wrong, Start = Start, Owners = true, Ticks = Scenarios.DefaultTicks("sitter-refuse") };
        string Read(int timer, string key, string subject) => key switch
        {
            "caravan-pos" => m.CaravanThere ? "tile=1,next=2,left=4.000" : "none",
            "next-map-id" => m.NewMap ? "3" : "2",
            "pawn-alive" => m.PawnAlive ? "1" : "0",
            "colonists" => m.MapThere ? "4" : "none",
            "sitter-refusals" => subject == "guard" ? m.Guard.ToString() : "0",
            "own-faction" => "16",
            "sitters" => "none",
            _ => "none",
        };
        return RowWalker.Walk(ARestart(p).Plan, Start, Read, m.Step, rigSignals: ["onsettletile"]);
    }

    [Test]
    public void TheOwnersPlan_SettlesOnAValidTileAfterTheWalk_AndReadsANewMapAndNoCaravan()
    {
        var w = WalkOwner(Wrong.None, out var model);
        w.Finished.Should().BeTrue();
        w.Failed.Should().BeEmpty(Failures(w));
        model.NewMap.Should().BeTrue();
        w.Steps.Should().Contain(s => s.Step.Verb == "expect-read" && s.Step.Args[0] == "next-map-id");
    }

    [Test]
    public void ASettleFromTheSettlementTile_IsNoSettle_SoTheOwnersPlanCannotFinishWithoutTheWalk()
    {
        var w = WalkOwner(Wrong.CaravanStaysPut, out var model);
        model.NewMap.Should().BeFalse("the model refuses a settle on the settlement tile, as the product does");
        w.Finished.Should().BeFalse("the caravan never goes, so the wait-read of the settle never matches");
    }

    [Test]
    public void TheSettleVerb_WritesAPreconditionOnlyForThePlayerWhoRunsTheCaravan_AndTheSitterStillSends()
    {
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        verbs.Should().Contain("Mp.RunsCaravanItself(settler) && Mp.SettleTileProblem(settler) is { } problem")
            .And.Contain("Checks.WritePrecondition(runner, \"settle-tile\", false, \"run\"");
        // the owner-only test: no sitter, and the caravan's faction is the player's own
        verbs.Should().Contain("SittingText() == \"none\" && caravan.Faction != null && caravan.Faction.loadID == MyFactionId()");
        // the problem is the game's own: the button's validity test and the map
        verbs.Should().Contain("TileFinder.IsValidTileForNewSettlement(caravan.Tile, reason)").And.Contain("Current.Game.FindMap(caravan.Tile)");
    }

    [Test]
    public void TheSitterSettleIsSentFromTheSettlementTile_SoThePhaseTwoRefusalIsCounted()
    {
        // B sits A's colony while the caravan still stands on B's tile: the settle must be sent (the sitter guard refuses it) and the
        // refusal is read as `sitter-refusals settle 1`; the verb's precondition is only for the owner.
        var b = Build("sitter-refuse").PlanB.Steps.Select(Line).ToList();
        var send = b.FindIndex(l => l.EndsWith("sitter-try settle 5000"));
        send.Should().BePositive();
        b.Should().Contain(l => l.EndsWith("expect-read sitter-refusals settle 1"));
        b.Should().NotContain(l => l.Contains("bind-settle-tile") || l.Contains("caravan-goto"), "B never moves the caravan");
    }

    [Test]
    public void BindSettleTile_TakesANameAndACaravan()
    {
        PlanVerbs.ArgCounts["bind-settle-tile"].Should().Be((2, 4));
        var act = () => PlanParser.Parse(Header + "when playing do bind-settle-tile Tile 5000\n");
        act.Should().Throw<PlanException>().Where(e => e.Reason.StartsWith("bind-settle-tile: the name must be a bind name"));
        act = () => PlanParser.Parse(Header + "when playing do bind-settle-tile t x\n");
        act.Should().Throw<PlanException>().Where(e => e.Reason.StartsWith("bind-settle-tile: the caravan must be"));
        PlanParser.Parse(Header + "when playing do bind-settle-tile t $caravan\n").Steps.Should().ContainSingle();
    }

    [Test]
    public void TheOwnersPlan_ProvesTheGuardFirst_WithAForcedSettleFromTheSettlementTile_AndReadsTheNewMapRelativeToIt()
    {
        var a2 = ARestart(Build("sitter-refuse")).Plan.Steps.Select(Line).ToList();
        var keep = a2.FindIndex(l => l.EndsWith("expect-read next-map-id - *>m1"));
        var pos = a2.FindIndex(l => l.EndsWith("expect-read caravan-pos 5000 *>c0"));
        var forced = a2.FindIndex(l => l.EndsWith("sitter-try settle 5000 force"));
        var unchanged = a2.FindIndex(l => l.EndsWith("expect-read caravan-pos 5000 $c0"));
        var noMap = a2.FindIndex(l => l.EndsWith("expect-read next-map-id - $m1"));
        var guard = a2.FindIndex(l => l.EndsWith("expect-read sitter-refusals guard 1"));
        var bind = a2.FindIndex(l => l.Contains("bind-settle-tile"));
        new[] { keep, forced, unchanged, noMap, guard, bind }.Should().BeInAscendingOrder().And.NotContain(-1);
        pos.Should().BeLessThan(forced).And.BeGreaterThanOrEqualTo(0);
        // the real settle reads a map counter above the kept one, not above a constant
        a2.Should().Contain(l => l.EndsWith("expect-read next-map-id - >$m1"));
        a2.Should().NotContain(l => l.Contains(">=3"));
        // the forced settle counts no sitter or owner refusal
        a2.Should().Contain(l => l.EndsWith("expect-read sitter-refusals any $r0"));
        a2.Where(l => l.Contains("sitter-try settle")).Should().HaveCount(2);
    }

    [Test]
    public void SitterTrySettle_TakesAnOptionalForce_AndTheVerbSkipsItsPreconditionForIt()
    {
        SitterRows.CheckSitterTry(["settle", "5", "force"]).Should().BeNull();
        SitterRows.CheckSitterTry(["settle", "$caravan", "force"]).Should().BeNull();
        SitterRows.CheckSitterTry(["settle", "5", "now"]).Should().Contain("must be force");
        SitterRows.CheckSitterTry(["banish", "5", "force"]).Should().Contain("takes 1 argument");
        SitterRows.CheckSitterTry(["settle", "5"]).Should().BeNull();
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        verbs.Should().Contain("args.Count == 2 && Mp.RunsCaravanItself(settler)");
        PlanParser.Parse(Header + "when playing do sitter-try settle 5 force\n").Steps.Should().ContainSingle();
    }

    [Test]
    public void TheGuardKey_IsDocumentedAndTheLinePrefixIsTheTextsOwn()
    {
        SitterRows.Keys.Should().Contain("guard");
        SitterRows.SettleGuardPrefix.Should().Be(SettleTexts.RefusedLog(1, false).Split("tile")[0]);
        SettleTexts.RefusedLog(1, true).Should().StartWith(SitterRows.SettleGuardPrefix);
        DlcChecks.CheckRead("expect-read", ["sitter-refusals", "guard", "1"]).Should().BeNull();
        SitterRows.IsGuardRefusal("Settle refused: tile 3 is not a valid tile for a new settlement.").Should().BeTrue();
        // only the two Settle lines have a key (`guard`); no other key reads them, and the camp, colony and message texts have none
        SitterRows.KeysOf(SettleTexts.RefusedLog(17, false)).Should().Equal("guard");
        SitterRows.KeysOf(SettleTexts.RefusedLog(17, true)).Should().Equal("guard");
        SitterRows.KeysOf(SettleTexts.CampRefusedLog(17)).Should().BeEmpty();
        SitterRows.KeysOf(SettleTexts.ColonyTileRefusedLog(17)).Should().BeEmpty();
        SitterRows.KeysOf(SettleTexts.RefusedMessage).Should().BeEmpty();
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("`guard`");
    }

    // Rig round 10: A's rejoin replays B's four phase 2 refusals into A's counter (A's log: `sitter-refusal keys=any,settle ... faction 16`
    // at the rejoin), so `any` is not 0 on A after the return. The plan keeps what it read right after the return and expects it
    // unchanged; `owner` stays 0 and `guard` 1.
    [Test]
    public void ARejoinReplaysBsRefusals_SoAPhase3ReadsAnyAgainstABaselineTakenAfterTheReturn()
    {
        var a2 = ARestart(Build("sitter-refuse")).Plan.Steps.Select(Line).ToList();
        var baseline = a2.FindIndex(l => l.EndsWith("expect-read sitter-refusals any *>r0"));
        var forced = a2.FindIndex(l => l.Contains("sitter-try settle") && l.EndsWith("force"));
        baseline.Should().BeGreaterThanOrEqualTo(0);
        baseline.Should().BeLessThan(forced);
        a2.Should().NotContain(l => l.EndsWith("expect-read sitter-refusals any 0"));
        a2.Where(l => l.EndsWith("expect-read sitter-refusals any $r0")).Should().HaveCountGreaterThanOrEqualTo(3);
        a2.Should().Contain(l => l.EndsWith("expect-read sitter-refusals owner 0"));
        a2.Should().Contain(l => l.EndsWith("expect-read sitter-refusals guard 1"));
    }

    // Rig round 10: the walk's estimate was 23,092 ticks against a budget of 20,000, so a healthy run ended inconclusive (`settle-walk`),
    // though the walk took about 70 s of play. The budget has a margin over that estimate and the plan is as long as the budget.
    [Test]
    public void TheSettleWalkBudget_CoversTheRound10Estimate_WithAMargin_AndThePlanIsAsLong()
    {
        const int round10Estimate = 23092;
        SitterRows.SettleWalkTimers.Should().BeGreaterThanOrEqualTo(round10Estimate * 5 / 4);
        SitterScenarios.DefaultTicks("sitter-refuse").Should().BeGreaterThan(SitterRows.SettleWalkTimers + 5200);
    }

    [Test]
    public void TheSettleTileIsRankedByTheGamesArrivalEstimate_AndALongWalkIsAPrecondition()
    {
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/SitterVerbs.cs"));
        verbs.Should().Contain("CaravanArrivalTimeEstimator.EstimatedTicksToArrive(from, candidate.Value, caravan)");
        var bind = File.ReadAllText(Root("Source/HarnessDriver/PodVerbs.cs"));
        bind.Should().Contain("(\"eta\", eta.ToString(CultureInfo.InvariantCulture))")
            .And.Contain("if (!teleport && eta > SitterRows.SettleWalkTimers)")
            .And.Contain("Checks.WritePrecondition(runner, \"settle-walk\", false, \"run\"");
        SitterScenarios.SettleWalkTimers.Should().Be(SitterRows.SettleWalkTimers);
        File.ReadAllText(Root("Source/Harness/SitterScenarios.cs")).Should().NotContain("took 14,837 timers");
        File.ReadAllText(Root("docs/harness.md")).Should().NotContain("took 14,837 timers");
    }

    [Test]
    public void TheJoinRow_TakesAgainAfterTheReloadAndReadsTheRefusalAgain()
    {
        var p = Build("sitter-join");
        var b = p.PlanB.Steps.Select(Line).ToList();
        var rejoin = b.FindIndex(l => l.EndsWith("rejoin"));
        var after = b.Skip(rejoin).ToList();
        after.Should().Contain(l => l.EndsWith("expect-read sitting - *"));
        after.Should().Contain(l => l.EndsWith("expect-read sitters - *"));
        after.Should().Contain(l => l.EndsWith("chat /sitter take"));
        after.Should().Contain(l => l.EndsWith("expect-read sitting - $s0"));
        after.Should().Contain(l => l.EndsWith("expect-read sitter-guards - ok"));
        after.Should().Contain(l => l.EndsWith("expect-read sitter-refusals banish 2"));
        after.Should().Contain(l => l.EndsWith("expect-read pawn-alive $ap 1"));
        // B takes its own map's speed after the reload, never A's (pressing speed on the held map would lift the hold)
        after.Where(l => l.Contains(" speed ")).Should().OnlyContain(l => !l.Contains(" speed 3 0"));
    }

    [Test]
    public void TheTakeRow_ReadsBothMapsHeldRightAfterBack_AndTheOwnMapStartsWhenBPressesItsSpeed()
    {
        // Rig round 6: B's own colony was held while B sat and starts again only when a player of it plays and starts a map
        // ("Welcome back ... It is paused. Unpause it when you are ready."), so the read after /sitter back is both maps.
        var b = Build("sitter-take").PlanB.Steps.Select(Line).ToList();
        var back = b.FindIndex(l => l.Contains("chat /sitter back"));
        var both = b.FindIndex(back, l => l.EndsWith("expect-read held-maps - 0,1"));
        var press = b.FindIndex(both, l => l.Contains(" speed ") && l.EndsWith(" 1"));
        var then = b.FindIndex(press, l => l.EndsWith("expect-read held-maps - 0"));
        new[] { back, both, press, then }.Should().BeInAscendingOrder().And.NotContain(-1);
    }

    [Test]
    public void TheBackRow_EndsTheSitByAReturn_AndReadsTheMailAsALegPrecondition()
    {
        var p = Build("sitter-back");
        var a2 = ARestart(p).Plan.Steps.Select(Line).ToList();
        a2.Should().Contain(l => l.EndsWith("precondition chat-lines (a_member_was_back) >=1 mail-live leg"));
        var b = p.PlanB.Steps.Select(Line).ToList();
        b.Should().NotContain(l => l.Contains("/sitter back"), "A's return ends the sit");
        b.Should().Contain(l => l.Contains("wait-read own-faction - 18 back"));
        b.Should().Contain(l => l.EndsWith("expect-read own-faction - 18"));
        b.Should().Contain(l => l.EndsWith("expect-read sitters - none"));
    }

    [Test]
    public void TheDocs_NameEveryRow_EveryNewKey_AndTheVerb()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        foreach (var row in Rows)
            docs.Should().Contain($"run {row}");
        foreach (var key in new[] { "sitters", "sitting", "pawn-alive", "sitter-guards", "sitter-refusals", "sitter-messages", "chat-lines" })
            docs.Should().Contain($"`{key}`");
        docs.Should().Contain("R-SIT1").And.Contain("R-SIT6");
    }
}
