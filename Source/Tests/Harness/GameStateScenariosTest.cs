using System.Text.RegularExpressions;
using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rig rows of the game state stream (v0.1.2): the quest hand-off rows R-QH1 to R-QH4 (G5), their verbs and their
/// read keys. They pin each row's seed, facts and verbs, and that the three tables of the rig agree.
/// </summary>
[TestFixture]
public class GameStateScenariosTest
{
    private const string RunDir = "/runs/r";
    private const string Handoff = "qh-handoff", Refusals = "qh-refusals", AcceptRefusal = "qh-accept-refusal",
        JoinPoint = "qh-joinpoint";
    private const string Sweep = "quest-sweep", SweepViolent = "quest-sweep-violent";
    private static readonly string[] Rows = [Handoff, Refusals, AcceptRefusal, JoinPoint, Sweep, SweepViolent];

    private static SeedInfo SeedNamed(string name) => new(name, true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], 39000, 218542);

    private static Dictionary<string, string> FactValues() => new()
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1",
    };

    private static ScenarioPlan Build(string name, SeedInfo? seed = null, Dictionary<string, string>? facts = null) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? SeedNamed(GameStateScenarios.SeedOf(name)!), RunDir,
            Scenarios.DefaultTicks(name), Facts: new SeedFacts(facts ?? FactValues()), DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    private static string Source(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "Source", relative));
    }

    // ---- registration ----

    [Test]
    public void TheRows_AreRegistered_NeedDebugMode_AndBuildOnTheirSeed()
    {
        GameStateScenarios.Names.Should().StartWith(Rows);
        foreach (var name in Rows)
        {
            Scenarios.AllNames.Should().Contain(name);
            Scenarios.NeedsDebugMode(name).Should().BeTrue(name);
            Build(name).Name.Should().Be(name);
            var other = () => Build(name, SeedNamed("other"));
            other.Should().Throw<ArgumentException>(name);
            Scenarios.DefaultTicks(name).Should().Be(GameStateScenarios.DefaultTicks(name));
        }

        GameStateScenarios.SeedOf(Handoff).Should().Be("two-colony-trade");
        GameStateScenarios.SeedOf(Refusals).Should().Be("dlc-two-colony");
        GameStateScenarios.SeedOf(AcceptRefusal).Should().Be("two-colony-trade");
        GameStateScenarios.SeedOf(JoinPoint).Should().Be("two-colony-trade");
    }

    [Test]
    public void TheRows_NeedTheBaseFacts()
    {
        foreach (var name in Rows)
        {
            GameStateScenarios.Required[name].Should().Equal(["aFaction", "bFaction", "aMap", "bMap"], name);
            var facts = FactValues();
            facts.Remove("bMap");
            var act = () => Build(name, facts: facts);
            act.Should().Throw<ArgumentException>().WithMessage($"{name} reads the fact bMap*");
        }
    }

    [Test]
    public void ThePlansRoundTripThroughThePlanText()
    {
        foreach (var name in Rows)
        {
            var built = Build(name);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
                PlanParser.Parse(PlanText.Format(plan)).Steps.Should().HaveCount(plan.Steps.Count, name);
        }
    }

    // ---- the verbs and the read keys ----

    [Test]
    public void TheThreeVerbsAreInThePlanTable_WithTheirArgumentCounts()
    {
        PlanVerbs.ArgCounts["quest-handoff"].Should().Be((2, 2));
        PlanVerbs.ArgCounts["forge-quest-handoff"].Should().Be((2, 2));
        PlanVerbs.ArgCounts["forge-quest-accept"].Should().Be((1, 1));
    }

    [Test]
    public void TheFiveReadKeysTakeAQuestRoot()
    {
        foreach (var key in new[] { "quest-owner", "quest-handed", "quest-offer-left", "quest-state", "quest-verdict" })
        {
            DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
                key, DlcChecks.ReadSubject.QuestRoot), key);
            DlcChecks.CheckRead("expect-read", ["quest-owner", "OpportunitySite_ItemStash", "16"]).Should().BeNull();
            DlcChecks.CheckRead("expect-read", [key, "-", "x"]).Should().Be(
                $"expect-read: {key} needs a quest root def name, got '-'");
        }
    }

    [Test]
    public void TheDriverRegistersTheVerbsInOneFile_AndTouchesTheModOnlyThroughMp()
    {
        var verbs = Source("HarnessDriver/QuestHandOffVerbs.cs");
        verbs.Should().Contain("internal static partial class Mp");
        foreach (var verb in new[] { "quest-handoff", "forge-quest-handoff", "forge-quest-accept" })
            Source("HarnessDriver/Verbs.cs").Should().Contain($"[\"{verb}\"]");

        // Outside the Mp part of the file, no mod type is named: the loading rule of Mp.cs.
        var outside = verbs.Substring(0, verbs.IndexOf("internal static partial class Mp", StringComparison.Ordinal));
        outside = string.Join("\n", outside.Split('\n').Where(l =>
            !l.TrimStart().StartsWith("using ") && !l.TrimStart().StartsWith("///")));
        outside.Should().NotContain("QuestHandOff.").And.NotContain("QuestOwners.")
            .And.NotContain("Multiplayer.Client").And.NotContain("MP.");
        Source("HarnessDriver/Mp.cs").Should().Contain("internal static partial class Mp");
    }

    [Test]
    public void TheDriverReadsTheFiveKeys()
    {
        var reads = Source("HarnessDriver/DevActionVerbs.cs");
        foreach (var key in new[] { "quest-owner", "quest-handed", "quest-offer-left", "quest-state", "quest-verdict" })
            reads.Should().Contain($"case \"{key}\":");
    }

    // ---- R-QH1 ----

    [Test]
    public void Handoff_BHoldsItsMap_AGivesTheQuest_BothReadTheNewOwner()
    {
        var p = Build(Handoff);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        var root = GameStateScenarios.HandOffRoot;
        var t = (int n) => 39000 + n;

        a.Should().ContainInOrder(
            $"timer >= {t(GameStateScenarios.ActAt)} quest-generate {root} {GameStateScenarios.HandOffPoints}",
            $"timer >= {t(GameStateScenarios.ActAt + 300)} expect-read quest-owner {root} 16",
            $"timer >= {t(GameStateScenarios.ActAt + 300)} expect-read quest-verdict {root} allowed",
            $"timer >= {t(GameStateScenarios.ActAt + 600)} expect-read quest-offer-left {root} *>left",
            $"timer >= {t(GameStateScenarios.ActAt + 600)} quest-handoff {root} 18");
        a.Count(l => l.Contains(" quest-handoff ")).Should().Be(1, "only A gives");
        b.Should().NotContain(l => l.Contains(" quest-handoff "));
        // Both bounds: the time left was read just before the give, B's map is frozen, so the offer lost only the ticks
        // between the read and the command. A kept stamp grows it by the clock gap, a wrong sign shrinks it by twice the gap.
        a.Should().Contain($"timer >= {t(GameStateScenarios.ActAt + 1500)} expect-read quest-offer-left {root} ~$left/600");

        // B holds its map at speed 0 so the clocks differ, and resumes it later.
        b.Should().Contain($"timer >= {t(GameStateScenarios.ActAt - 300)} speed 0 1");
        b.Should().Contain(l => l.StartsWith($"timer >= {t(GameStateScenarios.ActAt + 3300)} speed ") && l.EndsWith(" 1"));
        a.Should().NotContain(l => l.StartsWith("playing resume-paused 1 "), "B's map is held on purpose");

        foreach (var role in new[] { a, b })
        {
            role.Should().Contain($"timer >= {t(GameStateScenarios.ActAt + 1500)} expect-read quest-owner {root} 18");
            role.Should().Contain($"timer >= {t(GameStateScenarios.ActAt + 1500)} expect-read quest-handed {root} 16");
            role.Should().Contain(l => l.Contains("expect-archive 18 letter any 1 label:gave"));
            role.Should().Contain(l => l.Contains("expect-archive 16 letter any 0 0 label:gave"));
        }
    }

    [Test]
    public void TheHandOffRoot_IsAnOfferTheSweepShowedAllowed_NotAnAutoAcceptedRoot()
    {
        GameStateScenarios.HandOffRoot.Should().Be("PollutionDump");
        GameStateScenarios.SweepRoots.Should().Contain(GameStateScenarios.HandOffRoot);
        GameStateScenarios.AutoAcceptedRoots.Should().NotContain(GameStateScenarios.HandOffRoot);
        // The pods land 2,500 ticks after the accept (the quest's Delay enables on Initiate), so no row reads a reward at
        // the give; the rows read the owner, the giver, the state and the time left.
        Lines(Build(Handoff).PlanA).Should().NotContain(l => l.Contains("devaction generatequest..."));
    }

    // ---- R-QH2 ----

    [Test]
    public void Refusals_ARefusedPartAndAForgedGive_LeaveTheOwnerUnchanged()
    {
        var p = Build(Refusals);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        var root = GameStateScenarios.RefusedRoot;

        a.Should().Contain(l => l.Contains($"quest-handoff {root} 18"));
        b.Should().Contain(l => l.Contains($"forge-quest-handoff {root} 18"));
        GameStateScenarios.HandOffRootConfirmed.Should().BeTrue("the sweep showed PollutionDump allowed");
        GameStateScenarios.ForgedRoots(false).Should().Equal(root);
        GameStateScenarios.ForgedRoots(true).Should().Equal(root, GameStateScenarios.HandOffRoot);
        a.Should().Contain(l => l.Contains($"quest-generate {GameStateScenarios.HandOffRoot} "));
        b.Should().Contain(l => l.Contains($"forge-quest-handoff {GameStateScenarios.HandOffRoot} 18"));
        foreach (var role in new[] { a, b })
        {
            role.Should().Contain(l => l.Contains($"expect-read quest-owner {root} 16"));
            role.Should().Contain(l => l.Contains($"expect-read quest-handed {root} none"));
        }
    }

    // ---- R-QH3 ----

    [Test]
    public void AcceptRefusal_AForgedAcceptDoesNothing_BsAcceptWorks()
    {
        var p = Build(AcceptRefusal);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        var root = GameStateScenarios.HandOffRoot;

        a.Should().NotContain(l => l.Contains("thing-count"), "the reward leg is dropped: a site pays when it is cleared");
        b.Should().NotContain(l => l.Contains("thing-count"));
        a.Should().Contain(l => l.Contains($"forge-quest-accept {root}"));
        b.Should().Contain(l => l.Contains($"forge-quest-accept {root}"));
        a.Should().Contain(l => l.Contains($"expect-read quest-state {root} NotYetAccepted"));
        b.Should().Contain(l => l.Contains($"expect-read quest-state {root} NotYetAccepted"));
        b.Should().Contain(l => l.Contains($"expect-read quest-state {root} !NotYetAccepted"));
        a.IndexOf(a.First(l => l.Contains("forge-quest-accept"))).Should()
            .BeLessThan(a.IndexOf(a.First(l => l.Contains("quest-state") && l.Contains("!NotYetAccepted"))));
    }

    // ---- R-QH4 ----

    [Test]
    public void JoinPoint_AConsoleJoinPointFollowsTheGive_AndBRejoins()
    {
        var p = Build(JoinPoint);
        var b = Lines(p.PlanB);
        var root = GameStateScenarios.HandOffRoot;

        p.Actions.OfType<ConsoleAt>().Should().ContainSingle(c => c.Command == "joinpoint");
        b.Should().Contain(l => l.EndsWith(" rejoin"));
        var rejoin = b.FindIndex(l => l.EndsWith(" rejoin"));
        b.Skip(rejoin).Should().Contain(l => l.Contains($"expect-read quest-owner {root} 18"));
        b.Skip(rejoin).Should().Contain(l => l.Contains($"expect-read quest-handed {root} 16"));
        b.Skip(rejoin).Should().Contain(l => l.Contains($"expect-read quest-offer-left {root} >=0"));
    }

    // ---- the sweep ----

    [Test]
    public void Sweep_GeneratesEveryOfferedRoot_AndRecordsTheVerdictOnA()
    {
        var p = Build(Sweep);
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        var roots = GameStateScenarios.SweepRoots;

        roots.Should().OnlyHaveUniqueItems().And.HaveCountGreaterThan(20);
        roots.Should().Contain(["PollutionDump", "TradeRequest", "Hospitality_Refugee", "ThreatReward_Raid_Joiner",
            "Mission_BanditCamp"]);
        // The roots that the game's defs mark autoAccept are accepted at generation, so they are no offers.
        roots.Should().NotContain(GameStateScenarios.AutoAcceptedRoots);
        GameStateScenarios.AutoAcceptedRoots.Should().Contain(["OpportunitySite_ItemStash", "OpportunitySite_DownedRefugee",
            "OpportunitySite_PeaceTalks", "OpportunitySite_PrisonerWillingToJoin", "OpportunitySite_DistressCall"]);
        GameStateScenarios.SeedOf(Sweep).Should().Be("dlc-two-colony");
        foreach (var root in roots)
        {
            a.Should().Contain(l => l.Contains($" quest-generate {root} 500points"), root);
            a.Should().Contain(l => l.Contains($"expect-read quest-verdict {root} *"), root);
            a.Should().Contain(l => l.Contains($"expect-read quest-owner {root} *"), root);
            b.Should().Contain(l => l.Contains($"expect-read quest-owner {root} *"), root);
        }

        b.Should().NotContain(l => l.Contains("quest-generate"), "only A generates");
        b.Should().NotContain(l => l.Contains("quest-verdict"), "the verdict is read from A, the owner");
        var generate = a.FindIndex(l => l.Contains($"quest-generate {roots[0]} "));
        var verdict = a.FindIndex(l => l.Contains($"quest-verdict {roots[0]} "));
        generate.Should().BeLessThan(verdict);
    }

    [Test]
    public void SweepViolent_IsTheSweepWithViolentQuestsAllowedFirst()
    {
        var plain = Lines(Build(Sweep).PlanA);
        var a = Lines(Build(SweepViolent).PlanA);
        var b = Lines(Build(SweepViolent).PlanB);
        GameStateScenarios.SeedOf(SweepViolent).Should().Be("dlc-two-colony");
        PlanVerbs.ArgCounts["allow-violent-quests"].Should().Be((0, 0));
        plain.Should().NotContain(l => l.Contains("allow-violent-quests"), "the plain sweep keeps the seed's Peaceful");
        b.Should().NotContain(l => l.Contains("allow-violent-quests"), "the field is host only and A is the host");
        a.Should().ContainSingle(l => l.Contains("allow-violent-quests"));
        var allow = a.FindIndex(l => l.Contains("allow-violent-quests"));
        foreach (var root in GameStateScenarios.SweepRoots)
            allow.Should().BeLessThan(a.FindIndex(l => l.Contains($"quest-generate {root} ")), root);
        // Peaceful skips 14 roots; a sweep that allowed violent quests generates well over a handful.
        a.Should().Contain(l => l.EndsWith(" expect-generated " + GameStateScenarios.ViolentMinimumGenerated));
        GameStateScenarios.ViolentMinimumGenerated.Should().BeGreaterThan(8);
        GameStateScenarios.DefaultTicks(SweepViolent).Should().Be(GameStateScenarios.DefaultTicks(Sweep));
    }

    [Test]
    public void TheReads_TakeTheNewestOpenQuestOfTheRoot_NotTheFirstInManagerOrder()
    {
        // R-QH2 (run 20261130-030927): B already held a MechanoidSignal quest of its own, so "the first quest of the root"
        // was not the quest A had just generated.
        QuestGenerateArgs.NewestId([4, 17, 9]).Should().Be(17);
        QuestGenerateArgs.NewestId([]).Should().Be(-1);
        var mp = Source("HarnessDriver/QuestHandOffVerbs.cs");
        var i = mp.IndexOf("private static Quest FirstQuestOfRoot(", StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        mp.Substring(i, 600).Should().Contain("QuestGenerateArgs.NewestId");
    }

    [Test]
    public void TheAcceptVerb_ChoosesTheFirstRewardBeforeItAcceptsAnOwnQuest_AsTheQuestTabDoes()
    {
        // R-QH3 (run 20261130-031345): the real accept logged "QuestPart_Choice still has a choice unresolved" (vanilla's
        // PreQuestAccept). The quest tab's per-choice accept button runs Choose, then Accept; so does the verb.
        var mp = Source("HarnessDriver/QuestHandOffVerbs.cs");
        var i = mp.IndexOf("public static string ForgeAcceptQuest(", StringComparison.Ordinal);
        var body = mp.Substring(i, mp.IndexOf("throw new InvalidOperationException(\"no open quest of", i, StringComparison.Ordinal) - i);
        body.Should().Contain("PatchQuestChoices.Choose").And.Contain("QuestOwners.OwnerOf");
        body.IndexOf("PatchQuestChoices.Choose", StringComparison.Ordinal)
            .Should().BeLessThan(body.IndexOf("quest.Accept(", StringComparison.Ordinal));
    }

    [Test]
    public void JoinPoint_BChecksOnlyUnknownErrors_BecauseItsRestartRepeatsKnownStartupLines()
    {
        var p = Build(JoinPoint);
        var b = Lines(p.PlanB).Where(l => l.Contains("expect-no-error")).ToList();
        b.Should().ContainSingle().Which.Should().EndWith(" expect-no-error " + DlcChecks.UnknownOnly);
        Lines(p.PlanA).Where(l => l.Contains("expect-no-error")).Should().OnlyContain(l => l.EndsWith(" expect-no-error"));
    }

    [Test]
    public void EveryDebugActionTheDriverAdds_HasALabelDevactionAccepts()
    {
        // Run 20261130 quest-sweep-violent died at "devaction: the label must be lower case without spaces".
        var labels = new List<string>();
        foreach (var file in new[] { "HarnessDriver/QuestHandOffVerbs.cs", "HarnessDriver/DevActionVerbs.cs", "HarnessDriver/Mp.cs" })
            foreach (Match m in Regex.Matches(Source(file), @"DebugAction\(\s*""[^""]*""\s*,\s*""([^""]*)"""))
                labels.Add(m.Groups[1].Value);
        labels.Should().Contain("harnessallowviolentquests");
        foreach (var label in labels)
            DevActionArgs.Check([label]).Should().BeNull(label);
    }

    [Test]
    public void DebugModeOn_ReadsWhatTheServerAllowsThisPlayer_NotTheFlagTheWorldWasSavedWith()
    {
        // The server relays a debug command by its own settings (CommandHandler.CanUseDevMode) and tells each player the
        // answer in InitPlayerData (PlayerData.canUseDevMode); MultiplayerGameComp.debugMode is the value the world was
        // saved with, which a later change of settings.toml does not touch (rig run quest-sweep-violent: devaction worked
        // while allow-violent-quests and set-has-quest refused).
        var mp = Source("HarnessDriver/Mp.cs");
        var i = mp.IndexOf("public static bool DebugModeOn()", StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        var line = mp.Substring(i, mp.IndexOf(';', i) - i);
        line.Should().Contain("canUseDevMode").And.NotContain("GameComp.debugMode");
    }

    [Test]
    public void AllowViolentQuests_GoesThroughADebugActionTheServerRelaysToEveryone()
    {
        // The storyteller field is host only (HostOnlySyncCmds) and a standalone server has no host: no account is an
        // admin, so the server dropped the field command (rig run quest-sweep-violent, bb69738). A debug action is relayed
        // by the server's dev mode check, the way devaction is, and runs on every PC.
        Source("HarnessDriver/Verbs.cs").Should().Contain("[\"allow-violent-quests\"]");
        var verbs = Source("HarnessDriver/QuestHandOffVerbs.cs");
        verbs.Should().Contain("class AllowViolentQuestsVerb").And.Contain("allow-violent-quests needs a playing client")
            .And.Contain("DebugModeOn").And.Contain("DebugAction(")
            .And.Contain("\"harnessallowviolentquests\"").And.Contain("allowViolentQuests = true");
        verbs.Should().NotContain("SyncStorytellerDifficulty").And.NotContain("FieldWatchPrefix");
    }

    [Test]
    public void Sweep_EndsWithACheckThatAtLeastOneRootWasGenerated()
    {
        var a = Lines(Build(Sweep).PlanA);
        a.Should().Contain(l => l.EndsWith(" expect-generated 1"));
        Lines(Build(Sweep).PlanB).Should().NotContain(l => l.Contains("expect-generated"));
        PlanVerbs.ArgCounts["expect-generated"].Should().Be((1, 1));
        Source("HarnessDriver/Verbs.cs").Should().Contain("[\"expect-generated\"]");
    }

    [Test]
    public void QuestGenerate_SkipsARootWithNoShapeOrNotNow_AndFailsOnAnyOtherError()
    {
        var verbs = Source("HarnessDriver/QuestHandOffVerbs.cs");
        verbs.Should().Contain("quest-generate-skip").And.Contain("quest-generate needs a playing client");
        verbs.Should().NotContain("catch (ArgumentException");
        verbs.Should().NotContain("or whose points child is not there");
    }

    [Test]
    public void Sweep_FitsInItsTicks()
    {
        var last = GameStateScenarios.ActAt + GameStateScenarios.SweepRoots.Count * GameStateScenarios.SweepStep;
        GameStateScenarios.DefaultTicks(Sweep).Should().BeGreaterThan(last + 600);
    }

    [Test]
    public void QuestGenerate_IsAVerbOfTheRig()
    {
        PlanVerbs.ArgCounts["quest-generate"].Should().Be((2, 2));
        Source("HarnessDriver/Verbs.cs").Should().Contain("[\"quest-generate\"]");
        Source("HarnessDriver/QuestHandOffVerbs.cs").Should().Contain("class QuestGenerateVerb");
    }

    [Test]
    public void TheDocsNameTheSweepAndTheRootConstant()
    {
        var docs = Source("../docs/harness.md");
        docs.Should().Contain("quest-sweep").And.Contain("HandOffRoot` = `PollutionDump`");
        docs.Should().Contain("which only the issuer check refuses");
        docs.Should().Contain("at give, not at accept");
    }

    // ---- the tables of the rig agree ----

    [Test]
    public void EveryVerbOfTheRowsIsInThePlanTable()
    {
        foreach (var name in Rows)
        {
            var built = Build(name);
            foreach (var step in built.PlanA.Steps.Concat(built.PlanB.Steps))
            {
                PlanVerbs.ArgCounts.Should().ContainKey(step.Verb, name);
                step.Args.Count.Should().BeInRange(PlanVerbs.ArgCounts[step.Verb].Min,
                    PlanVerbs.ArgCounts[step.Verb].Max, $"{name}: {Line(step)}");
            }
        }
    }

    [Test]
    public void NoRowTextHasAnEmDash()
    {
        Regex.IsMatch(Source("Harness/GameStateScenarios.cs"), "—").Should().BeFalse();
    }
}
