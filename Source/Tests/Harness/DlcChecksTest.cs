using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The pure halves of the DLC rows' check verbs (A234 L7, plan Tasks 4 to 6).</summary>
[TestFixture]
public class DlcChecksTest
{
    private static string[] A(string args) => args.Split(' ');

    // ---- Task 4: expect-quest, quest-clock, expect-no-error ----

    [Test]
    public void QuestCheck_ParsesAnyAndAFaction()
    {
        var any = DlcChecks.ParseQuest(A("MechanoidSignal any 1"));
        any.Root.Should().Be("MechanoidSignal");
        any.AnyFaction.Should().BeTrue();
        any.FactionId.Should().BeNull();
        any.Min.Should().Be(1);
        any.Max.Should().BeNull();
        any.MapId.Should().BeNull();

        var one = DlcChecks.ParseQuest(A("MechanoidSignal 18 1 1"));
        one.AnyFaction.Should().BeFalse();
        one.FactionId.Should().Be(18);
        one.Min.Should().Be(1);
        one.Max.Should().Be(1);
    }

    [Test]
    public void QuestCheck_TakesAMapFilterLast()
    {
        var both = DlcChecks.ParseQuest(A("ThreatReward_Raid_Joiner any 1 1 map:0"));
        both.MapId.Should().Be(0);
        both.Max.Should().Be(1);

        var noMax = DlcChecks.ParseQuest(A("ThreatReward_Raid_Joiner any 1 map:3"));
        noMax.MapId.Should().Be(3);
        noMax.Max.Should().BeNull();
    }

    [Test]
    public void QuestCheck_TakesNamesInThePlanOnly()
    {
        DlcChecks.CheckQuest(A("MechanoidSignal $otherColony 1")).Should().BeNull();
        DlcChecks.CheckQuest(A("ThreatReward_Raid_Joiner any 1 1 map:$aMap")).Should().BeNull();

        var act = () => DlcChecks.ParseQuest(A("MechanoidSignal $otherColony 1"));
        act.Should().Throw<ArgumentException>()
            .WithMessage("expect-quest: the faction must be a faction id, a $name or any, got '$otherColony'");
    }

    [TestCase("MechanoidSignal x 1", "expect-quest: the faction must be a faction id, a $name or any, got 'x'")]
    [TestCase("MechanoidSignal any 2 1", "expect-quest: min 2 is above max 1")]
    [TestCase("MechanoidSignal any 1 map:x", "expect-quest: map: needs a map id, got 'map:x'")]
    [TestCase("MechanoidSignal any x", "expect-quest: min must be an integer of 0 or more, got 'x'")]
    [TestCase("MechanoidSignal any 1 x", "expect-quest: max must be an integer of 0 or more, got 'x'")]
    [TestCase("Mechanoid-Signal any 1", "expect-quest: the root must be one def name, got 'Mechanoid-Signal'")]
    public void QuestCheck_Refusals(string args, string reason)
    {
        DlcChecks.CheckQuest(A(args)).Should().Be(reason);
        var act = () => DlcChecks.ParseQuest(A(args));
        act.Should().Throw<ArgumentException>().WithMessage(reason);
    }

    [Test]
    public void QuestText_NamesTheFilterAndTheCount()
    {
        DlcChecks.QuestText(DlcChecks.ParseQuest(A("MechanoidSignal 18 1 1 map:1")), 0).Should()
            .Be("quests of MechanoidSignal owned by faction 18 on map 1: expected 1 to 1, found 0");
        DlcChecks.QuestText(DlcChecks.ParseQuest(A("MechanoidSignal any 1")), 2).Should()
            .Be("quests of MechanoidSignal owned by any faction: expected 1 or more, found 2");
    }

    // expire, the last sample with the offer open, the sample that saw it ended, whether the bracket holds
    [TestCase(466_815, 466_809, 466_821, true)]    // A502's candidate try: a 12-tick step around the expiry
    [TestCase(1000, 988, 1000, true)]               // the sample lands exactly on the expiry tick
    [TestCase(1000, 999, 1000, true)]
    [TestCase(1000, 990, 1011, true)]
    [TestCase(1000, 1000, 1012, false)]             // already expired at the previous sample: seen late
    [TestCase(1000, 628, 640, false)]               // ended before its tick: the early expiry of a reader clock
    [TestCase(1000, 1001, 1001, false)]
    public void QuestClock_HoldsWhenTheExpiryFallsInsideOneSamplingStep(int expire, int lastOpen, int end,
        bool holds) =>
        DlcChecks.ClockHolds(expire, lastOpen, end).Should().Be(holds);

    [Test]
    public void QuestClock_TextNamesTheQuestAndTheThreeTicks() =>
        DlcChecks.ClockText("ThreatReward_Raid_Joiner", 77, 1000, 628, 640).Should().Be(
            "quest 77 of ThreatReward_Raid_Joiner: offer expires at map tick 1000, still open at map tick 628, " +
            "expired at map tick 640");

    [TestCase(10_000, 6_400, 1)]   // 3,600 ahead: still stage 1
    [TestCase(10_000, 6_401, 2)]   // 3,599 ahead: stage 2
    [TestCase(10_000, 9_999, 2)]
    [TestCase(10_000, 10_000, 2)]
    [TestCase(10_000, 0, 1)]
    public void PitStage_IsVanillasRuleOnTheGivenClock(int collapseTick, int ticks, int stage) =>
        DlcChecks.PitStage(collapseTick, ticks).Should().Be(stage);

    // A502: the collapse began on map 0's clock at 495,677 and ends 25,000 ticks later, while the world read 453,840.
    [Test]
    public void PitStage_TheMapClockReadsStage2WhereTheWorldClockStillReadsStage1()
    {
        const int collapseTick = 495_677 + 25_000;
        DlcChecks.PitStage(collapseTick, 453_840).Should().Be(1, "the world clock, the old read");
        DlcChecks.PitStage(collapseTick, 518_000).Should().Be(2, "the map clock, inside the last 3,600 ticks");
    }

    [TestCase("ThreatReward_Raid_Joiner 1 done", null)]
    [TestCase("ThreatReward_Raid_Joiner $bMap done", null)]
    [TestCase("ThreatReward_Raid_Joiner x done", "quest-clock: the map must be a map id or a $name, got 'x'")]
    [TestCase("ThreatReward_Raid_Joiner 1 Done", "quest-clock: the signal must be [a-z0-9-]+, got 'Done'")]
    [TestCase("a.b 1 done", "quest-clock: the root must be one def name, got 'a.b'")]
    public void QuestClock_Arguments(string args, string? reason) =>
        DlcChecks.CheckQuestClock(A(args)).Should().Be(reason);

    [Test]
    public void NoErrorCheck_CountsFromTheMark()
    {
        DlcChecks.NoErrorHolds(3, 3).Should().BeTrue();
        DlcChecks.NoErrorHolds(3, 4).Should().BeFalse();
        DlcChecks.NoErrorText(3, 3).Should().Be("0 errors since the mark: 3 at the mark, 3 now");
        DlcChecks.NoErrorText(3, 4).Should().Be("1 errors since the mark: 3 at the mark, 4 now");
    }

    // ---- Task 5: expect-read, wait-read, view-map, bind-thing ----

    [TestCase("anomaly-level - Stirring", null)]
    [TestCase("anomaly-level 5 Stirring", "expect-read: anomaly-level takes - as its subject, got '5'")]
    [TestCase("forage $animal true", null)]
    [TestCase("forage 4242 false", null)]
    [TestCase("forage x true", "expect-read: forage needs a thing id, got 'x'")]
    [TestCase("dig x true", "expect-read: dig needs a thing id, got 'x'")]
    [TestCase("thing-cell $corpse 52,64", null)]
    [TestCase("map-held $child none", null)]
    [TestCase("window GrowthMomentWindow 1", null)]
    [TestCase("window Growth.Window 1", "expect-read: window needs a window type name, got 'Growth.Window'")]
    [TestCase("ransom-letters $pawn 1", null)]
    [TestCase("goodwill 16:18 0", null)]
    [TestCase("goodwill $aFaction:$other 0", null)]
    [TestCase("goodwill 16 0", "expect-read: goodwill needs <factionId>:<otherFactionId>, got '16'")]
    [TestCase("world-ticks - 1/1", null)]
    [TestCase("growth-session $child 1", null)]
    [TestCase("growth-option $child 0", null)]
    [TestCase("growth-option child 0", "expect-read: growth-option needs a thing id, got 'child'")]
    [TestCase("fish-pause $fishZone false/0", null)]
    [TestCase("fish-pause zone false/0", "expect-read: fish-pause needs a zone id, got 'zone'")]
    [TestCase("ransom-target 1 4242", null)]
    [TestCase("ransom-target 0 4242", "expect-read: ransom-target needs a letter number of 1 or more, got '0'")]
    [TestCase("unsafe-actions - off", null)]
    [TestCase("unsafe-actions 5 off", "expect-read: unsafe-actions takes - as its subject, got '5'")]
    [TestCase("cancels MONO-AWAKEN 1", null)]
    [TestCase("cancels GRAV-PILOT 0", null)]
    [TestCase("cancels mono-awaken 1", "expect-read: cancels needs an unsafe action id, got 'mono-awaken'")]
    [TestCase("cancels MONO_AWAKEN 1", "expect-read: cancels needs an unsafe action id, got 'MONO_AWAKEN'")]
    [TestCase("job-count ActivateMonolith 0", null)]
    [TestCase("job-count Activate.Monolith 0", "expect-read: job-count needs a job def name, got 'Activate.Monolith'")]
    [TestCase("history-letters ThreatBig 1", null)]
    [TestCase("history-letters - 1", "expect-read: history-letters needs a letter def name, got '-'")]
    [TestCase("colour - red", "expect-read: the key must be one of anomaly-level, forage, dig, thing-cell, map-held, " +
                              "window, ransom-letters, goodwill, world-ticks, growth-session, fish-pause, ransom-target, " +
                              "quests, unsafe-actions, cancels, job-count, pawn-job, queue, queue-fire, map-ticks, history-letters, pit-stage, route-cursor, " +
                              "thing-count, archive-letters, growth-option, caravans, caravan-of, transfer-count, has-quest, trade-sessions, traders, map-condition, name-state, newborns, naming-near, once-fired, home-age, free-colonists, home-extreme, empire-hostile, empire-favor, title-holders, quest-owner, quest-handed, quest-offer-left, quest-state, quest-verdict, claims, claim-reason, letter-text, letter-note, letter-from, viewers, own-faction, held-active, held-objects, held-maps, caravan-pos, caravan-food, caravan-health, caravan-rot, pods-progress, caravan-path, caravan-rest, caravan-rotting, colonists, storyteller-def, difficulty-def, dial, dial-line, dial-hash, comps, cooldown-left, last-change, difficulty-mode, same-difficulty, difficulty-aliases, colonies, threat-ratio, dont-sync, refusals, threat-points, threat-probe, sitters, sitting, pawn-alive, sitter-guards, sitter-refusals, sitter-messages, chat-lines, patch, ritual-gaps, ritual-gap-count, colony-ticks, repair-phase, ritual-age, ritual-corpse-age, clock-gap, ritual-corpse-skew, scanner-signal, orbit-launch, orbit-possible, launch-state, colony-pawns, creation-refused, pocket-speed, pocket-clock, pocket-count, next-map-id, vat-state, vat-occupied, current-map, pods-state, quest-gen-faction, quest-gen-mode, quest-gen-spectator, quest-gen-story, quest-gen-story-spectator, quest-cooldown, quest-weight, epic-open, epic-gate-last, colony-stamp, log-warnings, map-size, portal-gap, portal-move, portal-raw, got 'colour'")]
    public void ReadKeys_ValidateTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [TestCase("history-letters ThreatBig 1 revealed", null)]
    [TestCase("anomaly-level - Stirring s1", null)]
    [TestCase("anomaly-level - Stirring S1", "wait-read: the signal must be [a-z0-9-]+, got 'S1'")]
    [TestCase("forage x true s1", "wait-read: forage needs a thing id, got 'x'")]
    public void WaitRead_AddsASignal(string args, string? reason) =>
        DlcChecks.CheckRead("wait-read", A(args)).Should().Be(reason);

    // Task 7: the seed dlc-day6 waits for a quest of a root, and a row writes a reading it cannot know in advance with
    // the expected text * (the value goes into the check text for the comparison of the two roles).
    [TestCase("quests MechanoidSignal 1", null)]
    [TestCase("quests Mechanoid.Signal 1", "expect-read: quests needs a quest root def name, got 'Mechanoid.Signal'")]
    public void Quests_TakesARootDef(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    // R-INCIDENT-ROUTE reads the spectator's queue on both roles without a bind step: `spectator` stands for the
    // spectator faction's id on the reading PC.
    [TestCase("queue spectator *", null)]
    [TestCase("queue spectator:HarbingerTreeSpawn 0", null)]
    [TestCase("queue spectators *", "expect-read: queue needs <factionId> or spectator, alone or with :<IncidentDef>, got 'spectators'")]
    [TestCase("queue spectator:Harbinger.Tree 0", "expect-read: queue needs <factionId> or spectator, alone or with :<IncidentDef>, got 'spectator:Harbinger.Tree'")]
    public void Queue_TakesSpectator(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void Queue_SpectatorParsesAsNoFactionId()
    {
        DlcChecks.ParseQueueSubject("spectator", out var faction, out var def);
        faction.Should().BeNull();
        def.Should().BeNull();
        DlcChecks.ParseQueueSubject("spectator:HarbingerTreeSpawn", out faction, out def);
        faction.Should().BeNull();
        def.Should().Be("HarbingerTreeSpawn");
    }

    [Test]
    public void HistoryLetters_IsAReadKey_WithALetterDefSubject()
    {
        DlcChecks.CheckRead("expect-read", A("history-letters ThreatBig 1")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("history-letters - 1")).Should().Contain("needs a letter def name");
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "history-letters", DlcChecks.ReadSubject.LetterDef));
    }

    [Test]
    public void Read_StarRecordsAnyValue()
    {
        DlcChecks.ReadHolds("*", "52,64").Should().BeTrue();
        DlcChecks.ReadHolds("*", "gone").Should().BeTrue();
        DlcChecks.ReadText("thing-cell", "903", "*", "52,64").Should().Be("thing-cell 903: expected *, read 52,64");
    }

    // A reading kept under a name (`*>name`) holds like `*` and binds the text; a later expect-read takes `$name` as its
    // expected text, so the plan compares two readings of one role at different timers.
    [TestCase("*>waiting", "waiting")]
    [TestCase("*>q-1", "q-1")]
    [TestCase("*", null)]
    [TestCase("1", null)]
    [TestCase("$waiting", null)]
    public void Read_BindName_IsTheNameAfterStarArrow(string expected, string? name) =>
        DlcChecks.ReadBindName(expected).Should().Be(name);

    // `~N/W` (or `~$name/W`): the read is a whole number from N - W up to N. A role keeps a reading, acts, and reads again.
    [TestCase("~1000/600", "1000", true)]
    [TestCase("~1000/600", "400", true)]
    [TestCase("~1000/600", "399", false)]
    [TestCase("~1000/600", "1001", false)]
    [TestCase("~1000/600", "gone", false)]
    public void Read_Within_HoldsFromTheLimitMinusTheWidthUpToTheLimit(string expected, string read, bool holds) =>
        DlcChecks.ReadHolds(expected, read).Should().Be(holds);

    [TestCase("quest-offer-left X ~$left/600", null)]
    [TestCase("quest-offer-left X ~1000/600", null)]
    [TestCase("quest-offer-left X ~$left", "expect-read: the text after ~ must be <whole number or $name>/<width>, got '~$left'")]
    [TestCase("quest-offer-left X ~1000/-5", "expect-read: the text after ~ must be <whole number or $name>/<width>, got '~1000/-5'")]
    public void Read_Within_IsChecked(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void Read_Within_IsNotForWaitRead() =>
        DlcChecks.CheckRead("wait-read", A("quest-offer-left X ~1000/600 sig"))
            .Should().Be("wait-read: ~ is for expect-read, got '~1000/600'");

    [Test]
    public void Read_StarArrowHoldsForAnyValue_AndNamesItsBind()
    {
        DlcChecks.ReadHolds("*>waiting", "ResourcePodCrash@1@204600").Should().BeTrue();
        DlcChecks.ReadText("queue", "18", "*>waiting", "empty").Should().Be("queue 18: expected *>waiting, read empty");
        DlcChecks.CheckRead("expect-read", A("queue 18 *>waiting")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("queue 18 *>Bad"))
            .Should().Be("expect-read: the name after *> must be a bind name, got '*>Bad'");
        DlcChecks.CheckRead("expect-read", A("queue 18 *>"))
            .Should().Be("expect-read: the name after *> must be a bind name, got '*>'");
        DlcChecks.CheckRead("wait-read", A("queue 18 *>waiting fired"))
            .Should().Be("wait-read: *> is for expect-read, got '*>waiting'");
    }

    [Test]
    public void Read_ASecondReading_HoldsOnlyWhenItEqualsTheKeptText()
    {
        const string kept = "ResourcePodCrash@1@204600";
        DlcChecks.ReadHolds(kept, "ResourcePodCrash@1@204600").Should().BeTrue();
        DlcChecks.ReadHolds(kept, "empty").Should().BeFalse();
        DlcChecks.ReadText("queue", "18", kept, "empty")
            .Should().Be("queue 18: expected ResourcePodCrash@1@204600, read empty");
    }

    // R6: `>N`, `>=N`, `<N` and `<=N` compare a read that is a whole number with N.
    [TestCase(">5", "6", true)]
    [TestCase(">5", "5", false)]
    [TestCase(">=5", "5", true)]
    [TestCase("<5", "4", true)]
    [TestCase("<5", "5", false)]
    [TestCase("<=5", "5", true)]
    [TestCase(">5", "x", false)]
    [TestCase(">x", "6", false)]
    [TestCase("<5", "gone", false)]
    public void ReadHolds_TheComparePrefixes(string expected, string read, bool holds) =>
        DlcChecks.ReadHolds(expected, read).Should().Be(holds);

    [TestCase("expect-read map-ticks 1 >$fireAt", null)]
    [TestCase("expect-read map-ticks 1 >=12", null)]
    [TestCase("expect-read map-ticks 1 <-3", null)]
    [TestCase("expect-read map-ticks 1 >", "expect-read: the text after > must be a whole number or a $name, got '>'")]
    [TestCase("expect-read map-ticks 1 >$", "expect-read: the text after > must be a whole number or a $name, got '>$'")]
    [TestCase("expect-read map-ticks 1 >1.5", "expect-read: the text after > must be a whole number or a $name, got '>1.5'")]
    [TestCase("expect-read map-ticks 1 >\u0661\u0662", "expect-read: the text after > must be a whole number or a $name, got '>\u0661\u0662'")]
    [TestCase("expect-read map-ticks 1 >1234567890123456789", "expect-read: the text after > must be a whole number or a $name, got '>1234567890123456789'")]
    [TestCase("expect-read map-ticks 1 >-1234567890123456789", "expect-read: the text after > must be a whole number or a $name, got '>-1234567890123456789'")]
    [TestCase("expect-read map-ticks 1 >123456789012345678", null)]
    [TestCase("expect-read map-ticks 1 <=-123456789012345678", null)]
    [TestCase("wait-read map-ticks 1 >5 sig", null)]
    [TestCase("wait-read map-ticks 1 >$ sig", "wait-read: the text after > must be a whole number or a $name, got '>$'")]
    public void CheckRead_ComparePrefix_Validation(string line, string? reason)
    {
        var parts = line.Split(' ');
        DlcChecks.CheckRead(parts[0], parts.Skip(1).ToArray()).Should().Be(reason);
    }

    [Test]
    public void QueueFireText_ReturnsTheFirstEntryOfTheDef()
    {
        var entries = new List<QueueEntry>
        {
            new("ThreatBig", "1", 500, false), new("ResourcePodCrash", "1", 700, false),
            new("ResourcePodCrash", "1", 900, true),
        };
        DlcChecks.QueueFireText(entries, "ResourcePodCrash").Should().Be("700");
        DlcChecks.QueueFireText(entries, "Eclipse").Should().Be("none");
        DlcChecks.QueueFireText([], "Eclipse").Should().Be("none");
    }

    [Test]
    public void QueueFire_SubjectNeedsAnIdAndADef()
    {
        DlcChecks.CheckRead("expect-read", A("queue-fire 3 *")).Should().Be("expect-read: queue-fire needs <factionId>:<IncidentDef>, got '3'");
        DlcChecks.CheckRead("expect-read", A("queue-fire 3:ResourcePodCrash *>fireAt")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("queue-fire $bFaction:ResourcePodCrash *")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("queue-fire spectator:X *")).Should().Contain("needs <factionId>:<IncidentDef>");
    }

    // `!text` holds when the read differs from text; the plan names a kept reading (`!$corpseCell`), which the runner
    // substitutes before the check. It is for expect-read only.
    [Test]
    public void Read_BangHoldsOnlyWhenTheReadDiffers()
    {
        DlcChecks.ReadHolds("!70,64", "71,60").Should().BeTrue();
        DlcChecks.ReadHolds("!70,64", "70,64").Should().BeFalse();
        DlcChecks.ReadHolds("!70,64", "gone").Should().BeTrue();
        DlcChecks.ReadHolds("!", "x").Should().BeFalse();
        DlcChecks.ReadText("thing-cell", "5", "!70,64", "70,64").Should().Be("thing-cell 5: expected !70,64, read 70,64");
        DlcChecks.CheckRead("expect-read", A("thing-cell 5 !$corpseCell")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("thing-cell 5 !"))
            .Should().Be("expect-read: the text after ! must not be empty, got '!'");
        DlcChecks.CheckRead("wait-read", A("thing-cell 5 !70,64 fired")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("thing-cell 5 ! fired"))
            .Should().Be("wait-read: the text after ! must not be empty, got '!'");
    }

    // A watcher takes the comparisons and !text too (ReadWatcher.Update goes through ReadHolds); it still refuses a keep
    // and a within-range, which only make sense for a check.
    [TestCase("job-count Goto >1 sig")]
    [TestCase("job-count Goto >=2 sig")]
    [TestCase("job-count Goto <=0 sig")]
    [TestCase("job-count Goto >$base sig")]
    [TestCase("job-count Goto !none sig")]
    public void WaitRead_TakesComparisonsAndBang(string args) =>
        DlcChecks.CheckRead("wait-read", A(args)).Should().BeNull();

    [Test]
    public void WaitRead_StillRefusesAKeepAndAWithin()
    {
        DlcChecks.CheckRead("wait-read", A("job-count Goto *>keep sig")).Should().Be("wait-read: *> is for expect-read, got '*>keep'");
        DlcChecks.CheckRead("wait-read", A("job-count Goto ~5/2 sig")).Should().Be("wait-read: ~ is for expect-read, got '~5/2'");
    }

    [TestCase("leaked", null)]
    [TestCase("slipped", null)]
    [TestCase("a1-b2", null)]
    [TestCase("", "cancel-read: the signal must be [a-z0-9-]+, got ''")]
    [TestCase("Leaked", "cancel-read: the signal must be [a-z0-9-]+, got 'Leaked'")]
    [TestCase("a_b", "cancel-read: the signal must be [a-z0-9-]+, got 'a_b'")]
    public void CancelRead_TakesOneSignal(string signal, string? reason) =>
        DlcChecks.CheckCancelRead([signal]).Should().Be(reason);

    [Test]
    public void CancelRead_TakesExactlyOneArgument()
    {
        DlcChecks.CheckCancelRead([]).Should().Be("cancel-read takes 1 arguments, got 0");
        DlcChecks.CheckCancelRead(["a", "b"]).Should().Be("cancel-read takes 1 arguments, got 2");
    }

    // Pins the comparison and `!text` forms a wait-read takes (it calls ReadHolds, as expect-read does): both sides of every
    // boundary, a read that is no number, and a differs form that holds for any other text. It is not a test of new code.
    [TestCase(">1", "2", true)]
    [TestCase(">1", "1", false)]
    [TestCase(">=1", "1", true)]
    [TestCase(">=1", "0", false)]
    [TestCase("<2", "1", true)]
    [TestCase("<2", "2", false)]
    [TestCase("<=2", "2", true)]
    [TestCase("<=2", "3", false)]
    [TestCase(">0", "-1", false)]
    [TestCase(">0", "abc", false)]
    [TestCase("<=0", "none", false)]
    [TestCase("!none", "none", false)]
    [TestCase("!none", "2", true)]
    [TestCase("!0", "0", false)]
    [TestCase("!5300", "0", true)]
    public void ReadHolds_PinsTheWaitForms(string expected, string read, bool holds) =>
        DlcChecks.ReadHolds(expected, read).Should().Be(holds);

    [TestCase("pawn-job $pawn:Goto >$base", null)]
    [TestCase("pawn-job 7:Goto 0", null)]
    [TestCase("pawn-job pawn:Goto 0", "expect-read: pawn-job needs <pawnId>:<JobDef>, got 'pawn:Goto'")]
    [TestCase("pawn-job 7 0", "expect-read: pawn-job needs <pawnId>:<JobDef>, got '7'")]
    public void PawnJob_TakesAPawnIdAndAJobDef(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void Read_PitStage_TakesAThingId()
    {
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "pit-stage", DlcChecks.ReadSubject.Thing));
        DlcChecks.CheckRead("wait-read", A("pit-stage $pitgate 2 stage2")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("pit-stage x 2")).Should().Be("expect-read: pit-stage needs a thing id, got 'x'");
    }

    // R-MONO3 waits for the pit gate to emerge: thing-count counts the spawned things of a def on a map.
    [TestCase("thing-count $aMap:PitGate 1", null)]
    [TestCase("thing-count 0:PitGate 0", null)]
    [TestCase("thing-count PitGate 1", "expect-read: thing-count needs <mapId>:<ThingDef>, got 'PitGate'")]
    [TestCase("thing-count x:PitGate 1", "expect-read: thing-count needs <mapId>:<ThingDef>, got 'x:PitGate'")]
    [TestCase("thing-count 0:Pit.Gate 1", "expect-read: thing-count needs <mapId>:<ThingDef>, got '0:Pit.Gate'")]
    [TestCase("thing-count :PitGate 1", "expect-read: thing-count needs <mapId>:<ThingDef>, got ':PitGate'")]
    public void Read_ThingCount_TakesAMapAndAThingDef(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    // R-MONO2's B reads A's reveal letter in A's archive: archive-letters counts a letter def in a faction's archive.
    [TestCase("archive-letters $aFaction:ThreatBig 1", null)]
    [TestCase("archive-letters 16:ThreatBig *", null)]
    [TestCase("archive-letters ThreatBig 1", "expect-read: archive-letters needs <factionId>:<LetterDef>, got 'ThreatBig'")]
    [TestCase("archive-letters 16:Threat.Big 1", "expect-read: archive-letters needs <factionId>:<LetterDef>, got '16:Threat.Big'")]
    public void Read_ArchiveLetters_TakesAFactionAndALetterDef(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void Read_IdDefSubject_ParsesOnceTheNameIsFilled()
    {
        DlcChecks.ParseIdDef("thing-count", "0:PitGate").Should().Be((0, "PitGate"));
        var act = () => DlcChecks.ParseIdDef("thing-count", "$aMap:PitGate");
        act.Should().Throw<ArgumentException>()
            .WithMessage("thing-count: the subject must be <id>:<DefName>, got '$aMap:PitGate'");
        DlcChecks.CheckRead("wait-read", A("thing-count $aMap:PitGate 1 emerged")).Should().BeNull();
    }

    [Test]
    public void Read_ComparesText()
    {
        DlcChecks.ReadHolds("true", "true").Should().BeTrue();
        DlcChecks.ReadHolds("True", "true").Should().BeFalse();
        DlcChecks.ReadHolds("52,64", "52,65").Should().BeFalse();
        DlcChecks.ReadText("forage", "4242", "false", "true").Should().Be("forage 4242: expected false, read true");
    }

    [TestCase("0", null)]
    [TestCase("$aMap 52,64", null)]
    [TestCase("$aMap $cx,$cz", null)]
    [TestCase("x", "view-map: the map must be a map id or a $name, got 'x'")]
    [TestCase("0 52", "view-map: the cell must be x,z, got '52'")]
    public void ViewMap_TakesAnOptionalCell(string args, string? reason) =>
        DlcChecks.CheckViewMap(A(args)).Should().Be(reason);

    [TestCase("child Human $aMap newest", null)]
    [TestCase("monolith VoidMonolith 0 oldest", null)]
    [TestCase("animal Gorilla 0", null)]
    [TestCase("animal Gorilla 0 middle", "bind-thing: the order must be newest or oldest, got 'middle'")]
    [TestCase("Animal Gorilla 0", "bind-thing: the name must be a bind name, got 'Animal'")]
    [TestCase("animal Gor.illa 0", "bind-thing: the def must be one def name, got 'Gor.illa'")]
    [TestCase("animal Gorilla here", "bind-thing: the map must be a map id or a $name, got 'here'")]
    public void BindThing_Order(string args, string? reason) =>
        DlcChecks.CheckBindThing(A(args)).Should().Be(reason);

    [TestCase("pitgate PitGate 0 oldest soft", null)]
    [TestCase("pitgate PitGate $aMap newest soft", null)]
    [TestCase("pitgate PitGate 0 soft", "bind-thing: the order must be newest or oldest, got 'soft'")]
    [TestCase("pitgate PitGate 0 oldest hard", "bind-thing: the last argument is soft or absent, got 'hard'")]
    [TestCase("pitgate PitGate 0 oldest soft x", "bind-thing takes 3 to 5 arguments, got 6")]
    public void BindThing_Soft(string args, string? reason) =>
        DlcChecks.CheckBindThing(A(args)).Should().Be(reason);

    // The id a soft miss binds goes through the verbs' own checks as the substituted $name (rig round 9b review: -1 was refused).
    [Test]
    public void TheSoftMissId_IsAcceptedByTheReadAndPreconditionChecks_AndNoThingHasIt()
    {
        DlcChecks.MissId.Should().Be(int.MaxValue.ToString());
        DlcChecks.CheckRead("wait-read", A("pit-stage " + DlcChecks.MissId + " 2 stage2")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("pit-stage " + DlcChecks.MissId + " gone stage2")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("pit-stage " + DlcChecks.MissId + " 2")).Should().BeNull();
        DlcChecks.CheckPrecondition(A("pit-stage " + DlcChecks.MissId + " 2 stage2-reached")).Should().BeNull();
        DlcChecks.CheckPrecondition(A("pit-stage -1 2 stage2-reached")).Should().NotBeNull("a negative id is no thing id to the checks");
    }

    [TestCase("25000 emerged", null)]
    [TestCase("1 stage2", null)]
    [TestCase("0 stage2", "signal-after: the timers must be a whole number from 1 to 1000000, got '0'")]
    [TestCase("many stage2", "signal-after: the timers must be a whole number from 1 to 1000000, got 'many'")]
    [TestCase("100 Stage_2", "signal-after: the signal must be [a-z0-9-]+, got 'Stage_2'")]
    [TestCase("100", "signal-after takes 2 arguments, got 1")]
    public void SignalAfter_Arguments(string args, string? reason) =>
        DlcChecks.CheckSignalAfter(A(args)).Should().Be(reason);

    // ---- the caravan verbs and read keys (split-owner) ----

    [TestCase("mover $caravan last", null)]
    [TestCase("stayer 21 first", null)]
    [TestCase("Mover 21 last", "bind-caravan-pawn: the name must be a bind name, got 'Mover'")]
    [TestCase("mover caravan last", "bind-caravan-pawn: the caravan must be a caravan id or a $name, got 'caravan'")]
    [TestCase("mover 21 middle", "bind-caravan-pawn: the end must be first or last, got 'middle'")]
    [TestCase("mover 21", "bind-caravan-pawn takes 3 arguments, got 2")]
    public void CheckBindCaravanPawn_RefusesABadName_ABadCaravanAndAThirdWord(string args, string? reason)
    {
        DlcChecks.CheckBindCaravanPawn(A(args)).Should().Be(reason);
        DlcChecks.CheckDrive("bind-caravan-pawn", A(args)).Should().Be(reason);
    }

    [TestCase("$mover 1", null)]
    [TestCase("901 0", null)]
    [TestCase("mover 1", "transfer-count: the thing must be a thing id or a $name, got 'mover'")]
    [TestCase("$mover -1", "transfer-count: the count must be a whole number of 0 or more, got '-1'")]
    [TestCase("$mover one", "transfer-count: the count must be a whole number of 0 or more, got 'one'")]
    [TestCase("$mover", "transfer-count takes 2 arguments, got 1")]
    public void CheckDrive_TransferCount_TakesAThingAndACount(string args, string? reason) =>
        DlcChecks.CheckDrive("transfer-count", A(args)).Should().Be(reason);

    // ---- the name reads (dlc-baby) ----

    [Test]
    public void NameState_NoName_IsNone() =>
        DlcChecks.NameState(hasName: false, isTriple: false, first: "", placeholderFirst: "Baby").Should().Be("none");

    [Test]
    public void NameState_ATripleWithTheBabyWord_IsPlaceholder() =>
        DlcChecks.NameState(true, true, "Baby", "Baby").Should().Be("placeholder");

    [TestCase("Anna", "Baby")]
    [TestCase("baby", "Baby")]
    [TestCase("", "Baby")]
    public void NameState_AnyOtherName_IsNamed(string first, string placeholder) =>
        DlcChecks.NameState(true, true, first, placeholder).Should().Be("named");

    [Test]
    public void NameState_ASingleName_IsNamed()
    {
        // A NameSingle is never the placeholder, even when its text is the placeholder word.
        DlcChecks.NameState(true, false, "", "Baby").Should().Be("named");
        DlcChecks.NameState(true, false, "Baby", "Baby").Should().Be("named");
    }

    // A dead baby that still has the placeholder reads dead, so a run whose baby died before the deadline does not read as
    // a product that kept the placeholder. A dead baby that has a real name reads named: the name was set while it lived
    // (rig round 1, A15: the baby was named and died before the final read, and both builds ended "read dead"). A pawn
    // without a name stays none.
    [TestCase(true, true, "Baby", "dead")]
    [TestCase(true, true, "Anna", "named")]
    [TestCase(true, false, "", "named")]
    public void NameState_ADeadPawn_IsDead(bool hasName, bool isTriple, string first, string expected) =>
        DlcChecks.NameState(hasName, isTriple, first, "Baby", dead: true).Should().Be(expected);

    [Test]
    public void NameState_ADeadPawnWithoutAName_IsNone() =>
        DlcChecks.NameState(false, false, "", "Baby", dead: true).Should().Be("none");

    [TestCase(0, 0, "near")]
    [TestCase(60000, 0, "far")]
    [TestCase(60000, 59399, "far")]
    [TestCase(60000, 59400, "near")]
    [TestCase(60000, 60000, "near")]
    [TestCase(60000, 60001, "due")]
    [TestCase(-1, 70000, "cleared")]
    [TestCase(60000, -1, "none")]
    public void NamingNear_ReadsFarNearDueClearedOrNone(int deadline, int mapTicks, string expected) =>
        DlcChecks.NamingNear(deadline, mapTicks).Should().Be(expected);

    [Test]
    public void NamingNear_ANamedBabyIsClearedWhateverTheClock_AndAMissingMapIsNone()
    {
        DlcChecks.NamingNear(-1, 0).Should().Be("cleared");
        DlcChecks.NamingNear(-1, 59999).Should().Be("cleared");
        DlcChecks.NamingNear(100, -1).Should().Be("none");
        DlcChecks.NamingNearTicks.Should().Be(600);
    }

    [Test]
    public void NewbornReadKeys_TakeAMapAndAThing()
    {
        DlcChecks.CheckRead("wait-read", A("newborns $aMap 1 born")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("newborns x 1 born")).Should().Be("wait-read: newborns needs a map id, got 'x'");
        DlcChecks.CheckRead("wait-read", A("naming-near $baby near near")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("naming-near baby far"))
            .Should().Be("expect-read: naming-near needs a thing id, got 'baby'");
    }

    [Test]
    public void NameState_FollowsTheTranslatedWord_ThePlaceholderIsAParameter() =>
        DlcChecks.NameState(true, true, "Bebe", "Bebe").Should().Be("placeholder");

    [Test]
    public void BabyNameKey_IsTheGamesTranslationKey() => DlcChecks.BabyNameKey.Should().Be("Baby");

    [TestCase(false, null, false, "none")]
    [TestCase(true, null, false, "id=901 unnamed (alive)")]
    [TestCase(true, "", false, "id=901 unnamed (alive)")]
    [TestCase(true, "Anna Smith", false, "id=901 Anna Smith (alive)")]
    [TestCase(true, "Baby Smith", true, "id=901 Baby Smith (dead)")]
    public void PawnReadText_NamesThePawnItsIdAndWhetherItLives(bool found, string? name, bool dead, string expected) =>
        DlcChecks.PawnReadText(found, 901, name, dead).Should().Be(expected);

    // The two roles' texts differ when they bound different pawns, which the verdict reports as a read difference.
    [Test]
    public void PawnReadText_DiffersForTwoPawnsWithTheSameName() =>
        DlcChecks.PawnReadText(true, 901, "Baby Smith", false).Should()
            .NotBe(DlcChecks.PawnReadText(true, 902, "Baby Smith", false));

    // set-has-quest is a test-only write: the server's debug mode first, then Odyssey (without it the quest hand-over
    // returns at once and the flag never clears, which would read as a product failure), then a trader.
    [TestCase(true, true, true, null)]
    [TestCase(false, true, true, "set-has-quest is test-only and needs the server's debug mode")]
    [TestCase(false, false, false, "set-has-quest is test-only and needs the server's debug mode")]
    [TestCase(true, false, true, "set-has-quest needs the Odyssey DLC: without it the trade gives no quest and hasQuest never clears")]
    [TestCase(true, true, false, "set-has-quest: thing 4711 is no trader")]
    public void SetHasQuestRefusal_NamesTheFirstMissingCondition(bool debug, bool odyssey, bool trader, string? expected) =>
        DlcChecks.SetHasQuestRefusal(debug, odyssey, trader, "4711").Should().Be(expected);

    [Test]
    public void NameState_IsAReadKeyOnAThing()
    {
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "name-state", DlcChecks.ReadSubject.Thing));
        DlcChecks.CheckRead("expect-read", A("name-state $baby placeholder")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("name-state baby named"))
            .Should().Be("expect-read: name-state needs a thing id, got 'baby'");
    }

    [Test]
    public void ReadKeys_HoldTheTradeKeys()
    {
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "has-quest", DlcChecks.ReadSubject.Thing));
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "trade-sessions", DlcChecks.ReadSubject.None));
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "traders", DlcChecks.ReadSubject.Map));
        DlcChecks.CheckRead("expect-read", A("has-quest $trader 0")).Should().BeNull();
        DlcChecks.CheckRead("expect-read", A("has-quest trader 0")).Should().Be("expect-read: has-quest needs a thing id, got 'trader'");
        DlcChecks.CheckRead("wait-read", A("trade-sessions - 1 trading")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("traders $aMap 1 arrived")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("traders x 1 arrived")).Should().Be("wait-read: traders needs a map id, got 'x'");
    }

    [Test]
    public void ReadKeys_HoldTheCaravanKeys()
    {
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "caravans", DlcChecks.ReadSubject.None));
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "caravan-of", DlcChecks.ReadSubject.Thing));
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "transfer-count", DlcChecks.ReadSubject.Thing));
    }

    [TestCase("caravans - 2", null)]
    [TestCase("caravans 3 2", "expect-read: caravans takes - as its subject, got '3'")]
    [TestCase("caravan-of $mover !$origin", null)]
    [TestCase("caravan-of mover 1", "expect-read: caravan-of needs a thing id, got 'mover'")]
    [TestCase("transfer-count $mover 1", null)]
    [TestCase("transfer-count - 1", "expect-read: transfer-count needs a thing id, got '-'")]
    public void CheckRead_CaravansTakesTheDashSubject(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void BindThing_NewestIsTheHighestId() =>
        DlcChecks.PickThing(new[] { 7, 31, 12 }, newest: true).Should().Be(31);

    // ---- Task 6: the drive verbs ----

    [TestCase("animal-column", "forage $animal off", null)]
    [TestCase("animal-column", "fly 5 on", "animal-column: the column must be forage or dig, got 'fly'")]
    [TestCase("animal-column", "dig 5 maybe", "animal-column: the value must be on or off, got 'maybe'")]
    [TestCase("animal-column", "dig x on", "animal-column: the pawn must be a thing id or a $name, got 'x'")]
    [TestCase("fish-zone", "$aMap 12", null)]
    [TestCase("fish-zone", "0 0", "fish-zone: the cells must be 1 to 400, got '0'")]
    [TestCase("fish-tab", "$fishZone 120", null)]
    [TestCase("fish-tab", "3 0", "fish-tab: the seconds must be 1 to 3600, got '0'")]
    [TestCase("save-menu", "dlc-save2", null)]
    [TestCase("save-menu", "a/b", "save-menu: the name must be letters, digits, hyphens and underscores, got 'a/b'")]
    [TestCase("order-job", "$colonist InvestigateMonolith $monolith", null)]
    [TestCase("order-job", "x Goto 5", "order-job: the pawn must be a thing id or a $name, got 'x'")]
    [TestCase("order-job", "5 Go.to 5", "order-job: the job must be one def name, got 'Go.to'")]
    [TestCase("gizmo-click", "$monolith Activate", null)]
    [TestCase("gizmo-click", "x Activate", "gizmo-click: the thing must be a thing id or a $name, got 'x'")]
    [TestCase("gizmo-click", "$monolith @targeter", null)]
    [TestCase("gizmo-click", "$monolith @icon", "gizmo-click: the gizmo must be a label word or @targeter, got '@icon'")]
    [TestCase("dialog-option", "Dialog_NodeTree 0", null)]
    [TestCase("dialog-option", "Dialog_NodeTree x", "dialog-option: the option must be an index of 0 or more, got 'x'")]
    [TestCase("expect-gizmo", "$monolith Activate disabled", null)]
    [TestCase("expect-gizmo", "$monolith @targeter guarded", null)]
    [TestCase("expect-gizmo", "$monolith @targeter absent", null)]
    [TestCase("expect-gizmo", "5 @Targeter enabled",
        "expect-gizmo: the gizmo must be a label word or @targeter, got '@Targeter'")]
    [TestCase("expect-gizmo", "5 Activate maybe",
        "expect-gizmo: the state must be enabled, disabled, guarded or absent, got 'maybe'")]
    [TestCase("expect-option", "$console $pawn Pilot dead", null)]
    [TestCase("expect-option", "5 6 Pilot alive", "expect-option: the state must be live, dead or absent, got 'alive'")]
    [TestCase("expect-option", "5 x Pilot live", "expect-option: the pawn must be a thing id or a $name, got 'x'")]
    [TestCase("psychic-ritual", "$spot SummonAnimals", null)]
    [TestCase("psychic-ritual", "$spot Summon-Animals",
        "psychic-ritual: the ritual must be one def name, got 'Summon-Animals'")]
    [TestCase("forge-pilot", "$colonist $pilotConsole", null)]
    [TestCase("forge-pilot", "x 5", "forge-pilot: the pawn must be a thing id or a $name, got 'x'")]
    [TestCase("forge-pilot", "5 x", "forge-pilot: the console must be a thing id or a $name, got 'x'")]
    [TestCase("forge-activate", "$colonist $monolith", null)]
    [TestCase("forge-activate", "5 x", "forge-activate: the monolith must be a thing id or a $name, got 'x'")]
    [TestCase("forge-activate", "5", "forge-activate takes 2 arguments, got 1")]
    [TestCase("set-has-quest", "$trader 1", null)]
    [TestCase("set-has-quest", "4711 0", null)]
    [TestCase("set-has-quest", "trader 1", "set-has-quest: the pawn must be a thing id or a $name, got 'trader'")]
    [TestCase("set-has-quest", "$trader 2", "set-has-quest: the value must be 0 or 1, got '2'")]
    [TestCase("set-has-quest", "$trader true", "set-has-quest: the value must be 0 or 1, got 'true'")]
    [TestCase("set-has-quest", "$trader", "set-has-quest takes 2 arguments, got 1")]
    [TestCase("bind-trader", "trader $aMap", null)]
    [TestCase("bind-trader", "trader 0", null)]
    [TestCase("bind-trader", "Trader 0", "bind-trader: the name must be a bind name, got 'Trader'")]
    [TestCase("bind-trader", "trader map", "bind-trader: the map must be a map id or a $name, got 'map'")]
    [TestCase("bind-trader", "trader", "bind-trader takes 2 arguments, got 1")]
    [TestCase("bind-newborn", "baby $aMap", null)]
    [TestCase("bind-newborn", "Baby 0", "bind-newborn: the name must be a bind name, got 'Baby'")]
    [TestCase("bind-newborn", "baby map", "bind-newborn: the map must be a map id or a $name, got 'map'")]
    [TestCase("bind-newborn", "baby", "bind-newborn takes 2 arguments, got 1")]
    [TestCase("form-open", "$aMap", null)]
    [TestCase("form-open", "x", "form-open: the map must be a map id or a $name, got 'x'")]
    [TestCase("form-open", "0 1", "form-open takes 1 arguments, got 2")]
    [TestCase("form-instant", "0", null)]
    [TestCase("form-instant", "map", "form-instant: the map must be a map id or a $name, got 'map'")]
    [TestCase("caravan-enter", "$trip $aMap", null)]
    [TestCase("caravan-enter", "21 0", null)]
    [TestCase("caravan-enter", "trip 0", "caravan-enter: the caravan must be a caravan id or a $name, got 'trip'")]
    [TestCase("caravan-enter", "21 map", "caravan-enter: the map must be a map id or a $name, got 'map'")]
    [TestCase("caravan-enter", "21", "caravan-enter takes 2 arguments, got 1")]
    public void DriveVerbArgs(string verb, string args, string? reason) =>
        DlcChecks.CheckDrive(verb, A(args)).Should().Be(reason);

    // caravan-enter takes the one option that starts with the Enter word. In dev mode the game adds "<label> (Dev:
    // instantly)" for every caravan option, which is not the player's plain click.
    [Test]
    public void EnterOptionIndex_TakesThePlainEnterOption_AndLeavesTheDevOptionOut()
    {
        var labels = new[] { "Visit the camp", "Enter Colony A", "Enter Colony A (Dev: instantly)" };

        DlcChecks.EnterOptionIndex(labels, out var refusal).Should().Be(1);
        refusal.Should().BeNull();
        DlcChecks.EnterOptionIndex(new[] { "enter colony a" }, out _).Should().Be(0);
    }

    [Test]
    public void EnterOptionIndex_RefusesNoOption_AndTwo_WithTheLabels()
    {
        DlcChecks.EnterOptionIndex(new[] { "Visit Colony A", "Attack" }, out var none).Should().Be(-1);
        none.Should().Be("no option starts with 'Enter'; labels: Visit Colony A, Attack");
        DlcChecks.EnterOptionIndex(new[] { "Enter A", "Enter B" }, out var two).Should().Be(-1);
        two.Should().Be("2 options start with 'Enter'; labels: Enter A, Enter B");
        DlcChecks.EnterOptionIndex(new string[0], out var empty).Should().Be(-1);
        empty.Should().Contain("no option starts with 'Enter'");
    }

    [TestCase(false, false, "absent")]
    [TestCase(true, true, "disabled")]
    [TestCase(true, false, "enabled")]
    public void GizmoState_ReadsWhatThePlayerSees(bool found, bool disabled, string state) =>
        DlcChecks.GizmoState(found, disabled).Should().Be(state);

    // guarded: disabled with an unsafe action tooltip. A guard tooltip on a gizmo that is not disabled, or on none,
    // changes nothing.
    [TestCase(false, false, false, "absent")]
    [TestCase(false, true, true, "absent")]
    [TestCase(true, false, false, "enabled")]
    [TestCase(true, false, true, "enabled")]
    [TestCase(true, true, false, "disabled")]
    [TestCase(true, true, true, "guarded")]
    public void GizmoState_TellsTheGuardFromOtherReasons(bool found, bool disabled, bool guarded, string state) =>
        DlcChecks.GizmoState(found, disabled, guarded).Should().Be(state);

    // `disabled` accepts any greyed out gizmo, `guarded` only one the guard greyed out.
    [TestCase("disabled", "disabled", true)]
    [TestCase("disabled", "guarded", true)]
    [TestCase("guarded", "guarded", true)]
    [TestCase("guarded", "disabled", false)]
    [TestCase("guarded", "enabled", false)]
    [TestCase("guarded", "absent", false)]
    [TestCase("enabled", "guarded", false)]
    [TestCase("absent", "absent", true)]
    [TestCase("enabled", "enabled", true)]
    public void GizmoMeets_LetsDisabledAcceptGuarded(string expected, string found, bool meets) =>
        DlcChecks.GizmoMeets(expected, found).Should().Be(meets);

    // The targeter word takes the command flagged as carrying the thing's targeting icon, whatever its label: the
    // monolith's Activate command is labelled by the level (activateGizmoText + "..."), so the label word found none.
    [Test]
    public void TargeterWord_FindsTheOneCommandWithTheThingsIcon_WhateverItsLabel()
    {
        string[] labels = ["Study", "Entity codex...", "Begin something...", "DEV: Activate"];
        DlcChecks.FindGizmo(labels, [false, false, true, false], DlcChecks.TargeterWord, out var refusal)
            .Should().Be(2);
        refusal.Should().BeNull();

        DlcChecks.FindGizmo(labels, [false, false, false, false], DlcChecks.TargeterWord, out refusal).Should().Be(-1);
        refusal.Should().Be("no command carries the thing's targeting icon; labels: Study, Entity codex..., " +
                            "Begin something..., DEV: Activate");

        DlcChecks.FindGizmo(labels, [true, false, true, false], DlcChecks.TargeterWord, out refusal).Should().Be(-1);
        refusal.Should().Be("two commands carry the thing's targeting icon: Study, Begin something...");

        // A label word ignores the flags and matches as MatchOne.
        DlcChecks.FindGizmo(labels, [], "codex", out refusal).Should().Be(1);
        DlcChecks.FindGizmo(labels, [], "Activate", out refusal).Should().Be(3);
    }

    // The driver's icon test (Drive.FindCommand): a candidate is the command's icon when it is a Command_Action, else
    // null. Only the same icon object marks a command; a thing whose targeting icon did not load fails the step, so
    // `@targeter absent` cannot pass in a batch instance whose texture is missing while the command is there.
    [Test]
    public void TargeterFlags_MarkOnlyTheSameIcon_AndAMissingIconFails()
    {
        var icon = new object();
        var other = new object();
        DlcChecks.TargeterFlags(icon, [other, null, icon], ReferenceEquals).Should().Equal(false, false, true);

        var none = () => DlcChecks.TargeterFlags<object>(null, [other, icon], ReferenceEquals);
        none.Should().Throw<InvalidOperationException>()
            .WithMessage("@targeter: the thing has no targeting icon to find its command by");
    }

    // `guarded` needs the thing's own guard's tooltip: the monolith's is MONO-AWAKEN's. The gravship entries' tooltip,
    // a vanilla reason (the monolith's own discovery text is shaped like this one) and no reason read disabled.
    [Test]
    public void GuardReason_IsTheThingsOwnGuardTooltipOnly()
    {
        DlcChecks.GuardIdFor("Building_VoidMonolith").Should().Be("MONO-AWAKEN");
        DlcChecks.GuardIdFor("Building_GravEngine").Should().BeNull();

        var mono = UnsafeActionTable.TooltipOf(DlcChecks.GuardIdFor("Building_VoidMonolith")!);
        mono.Should().Be("Not safe in multiplayer yet (void awakening). The server owner can allow it for testing.");
        DlcChecks.IsGuardReason(mono, mono).Should().BeTrue();
        DlcChecks.IsGuardReason(UnsafeActionTable.TooltipOf("GRAV-PILOT"), mono).Should().BeFalse();
        DlcChecks.IsGuardReason(UnsafeActionTable.TooltipOf("GRAV-RITUAL"), mono).Should().BeFalse();
        DlcChecks.IsGuardReason("Requires the discovery of:\n  - 3 more advanced entities", mono).Should().BeFalse();
        DlcChecks.IsGuardReason(null, mono).Should().BeFalse();
        DlcChecks.IsGuardReason(mono, null).Should().BeFalse();

        DlcChecks.GizmoState(true, true, DlcChecks.IsGuardReason(UnsafeActionTable.TooltipOf("GRAV-PILOT"), mono))
            .Should().Be("disabled");
    }

    [TestCase(false, true, false, "absent")]
    [TestCase(true, true, false, "live")]
    [TestCase(true, false, false, "dead")]
    [TestCase(true, true, true, "dead")]
    public void OptionState_IsLiveOnlyWithAnActionAndNotDisabled(bool found, bool hasAction, bool disabled,
        string state) =>
        DlcChecks.OptionState(found, hasAction, disabled).Should().Be(state);

    [Test]
    public void LabelWord_MatchesOneLabelInAnyCase()
    {
        DlcChecks.MatchOne(["Activate", "Study"], "activate", out var refusal).Should().Be(0);
        refusal.Should().BeNull();
        DlcChecks.MatchOne(["Launch gravship", "Pilot gravship"], "pilot", out _).Should().Be(1);
        DlcChecks.MatchOne(["Study"], "Activate", out refusal).Should().Be(-1);
        refusal.Should().Be("no label holds 'Activate'; labels: Study");
        DlcChecks.MatchOne(["Launch gravship", "Pilot gravship"], "gravship", out refusal).Should().Be(-1);
        refusal.Should().Be("two labels hold 'gravship': Launch gravship, Pilot gravship");
    }

    [Test]
    public void BindThing_OldestIsTheLowestId_AndNoneIsNull()
    {
        DlcChecks.PickThing(new[] { 7, 31, 12 }, newest: false).Should().Be(7);
        DlcChecks.PickThing(Array.Empty<int>(), newest: true).Should().BeNull();
    }

    // ---- letter-note (rig round 2: the read kept a leading quote and dropped the closing one) ----

    private const string NoteFormat = "Their note: \"{0}\"";

    [Test]
    public void LetterNote_IsTheTextBetweenTheQuotes()
    {
        DlcChecks.LetterNote("A gift.\n\nContents.\n\nTheir note: \"thanks\"", NoteFormat).Should().Be("thanks");
        DlcChecks.LetterNote("Their note: \"" + new string('x', 120) + "\"", NoteFormat).Should().Be(new string('x', 120));
    }

    [Test]
    public void LetterNote_KeepsAQuoteTheNoteItselfHolds()
    {
        DlcChecks.LetterNote("x\n\nTheir note: \"say \"hi\" now\"", NoteFormat).Should().Be("say \"hi\" now");
        DlcChecks.LetterNote("Their note: \"\"quoted\"\"", NoteFormat).Should().Be("\"quoted\"");
    }

    [Test]
    public void LetterNote_IsNoneWithoutANote()
    {
        DlcChecks.LetterNote("A gift.\n\nContents.", NoteFormat).Should().Be("none");
        DlcChecks.LetterNote("Their note: \"", NoteFormat).Should().Be("none");
    }

    // ---- quest-verdict names the quest's part types (G5) ----

    [Test]
    public void QuestPartNames_AreShortSortedAndDistinct()
    {
        DlcChecks.QuestPartNames(["RimWorld.QuestPart_SpawnWorldObject", "RimWorld.QuestPart_Delay",
            "RimWorld.QuestPart_SpawnWorldObject", "Verse.QuestPart_Alpha"]).Should()
            .Be("QuestPart_Alpha,QuestPart_Delay,QuestPart_SpawnWorldObject");
        DlcChecks.QuestPartNames(["QuestPart_Delay"]).Should().Be("QuestPart_Delay");
        DlcChecks.QuestPartNames([]).Should().Be("none");
    }

    private static HarnessEvent PartsEvent(string root, params string[] names) =>
        HarnessEvent.Create(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), "quest-parts",
            DlcChecks.QuestPartsEvent(root, names));

    [Test]
    public void QuestPartsEvent_ForANormalList_HoldsTheRootAndTheSortedParts()
    {
        var fields = DlcChecks.QuestPartsEvent("ThreatReward_Raid_Joiner", ["QuestPart_Delay", "QuestPart_Alpha", "QuestPart_Delay"]);
        fields.Should().Equal(("root", "ThreatReward_Raid_Joiner"), ("parts", "QuestPart_Alpha,QuestPart_Delay"));
    }

    [Test]
    public void QuestPartsEvent_NestedAndGenericNames_FormatAndParseBack()
    {
        var e = PartsEvent("Root", "Outer+Inner", "QuestPart_Foo`1");
        var line = EventLine.Format(e);
        EventLine.TryParse(line, out var back).Should().BeTrue();
        back.Get("root").Should().Be("Root");
        back.Get("parts").Should().Be("Outer+Inner,QuestPart_Foo`1");
    }

    [Test]
    public void QuestPartsEvent_ANameWithASpace_BecomesAnUnderscoreAndStillFormats()
    {
        var e = PartsEvent("Root", "Quest Part", "Tab\tName");
        e.Get("parts").Should().Be("Quest_Part,Tab_Name");
        var format = () => EventLine.Format(e);
        format.Should().NotThrow();
    }

    [Test]
    public void QuestPartsEvent_ForNoPartsOrAnEmptyName_IsNone()
    {
        PartsEvent("Root").Get("parts").Should().Be("none");
        PartsEvent("Root", "").Get("parts").Should().Be("none");
        var format = () => EventLine.Format(PartsEvent("Root"));
        format.Should().NotThrow();
    }

    // The driver is not built in the test project, so its call site is a wiring check: the event line is built by the
    // tested function from the raw type names.
    [Test]
    public void TheQuestVerdictRead_WritesTheQuestPartsEventFromTheTestedFunction()
    {
        var verbs = File.ReadAllText(Path.Combine(SourceRoot(), "Source/HarnessDriver/DevActionVerbs.cs"));
        System.Text.RegularExpressions.Regex.IsMatch(verbs,
            @"^\s*runner\.Events\.Write\(""quest-parts"", DlcChecks\.QuestPartsEvent\(args\[1\], Mp\.QuestPartTypeNames\(args\[1\]\)\)\);",
            System.Text.RegularExpressions.RegexOptions.Multiline).Should().BeTrue("a live call, not a comment");
        File.ReadAllText(Path.Combine(SourceRoot(), "Source/HarnessDriver/QuestHandOffVerbs.cs")).Should()
            .Contain("QuestPartTypeNames").And.NotContain("QuestPartsText");
        File.ReadAllText(Path.Combine(SourceRoot(), "docs/harness.md")).Should().Contain("`quest-parts`");
    }

    // The read key viewers is the per-map count of players the PC holds as looking at a map (the PlayerCount command moves it).
    [TestCase("viewers 1 1", null)]
    [TestCase("viewers $bMap 1", null)]
    [TestCase("viewers x 1", "expect-read: viewers needs a map id, got 'x'")]
    public void Viewers_TakesAMapId(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void Viewers_CanBeWaitedFor()
    {
        DlcChecks.CheckRead("wait-read", A("viewers $bMap 1 seen")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("viewers $bMap >0 seen")).Should().BeNull();
    }

    // The driver is not built in the test project: the case exists, reads through Mp, and the mod type that holds the count
    // (AsyncTime(), CurrentPlayerCount) appears only inside Mp.
    [Test]
    public void TheViewersRead_GoesThroughMp_AndOnlyReads()
    {
        var driver = Path.Combine(SourceRoot(), "Source/HarnessDriver");
        var verbs = File.ReadAllText(Path.Combine(driver, "DevActionVerbs.cs")).Replace("\r\n", "\n");
        var start = verbs.IndexOf("case \"viewers\":", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var end = verbs.IndexOf("                default:", start + 1, StringComparison.Ordinal);
        verbs.Substring(start, end - start).Should().Contain("Mp.ViewerCount(Int(subject))")
            .And.NotContain("AsyncTime()").And.NotContain("CurrentPlayerCount");
        verbs.Should().NotContain("CurrentPlayerCount");
        var mp = File.ReadAllText(Path.Combine(driver, "Mp.cs"));
        var at = mp.IndexOf("public static string ViewerCount(int mapId)", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        mp.Substring(at, 600).Should().Contain("AsyncTime()?.CurrentPlayerCount").And.NotContain("Send");
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return dir!.FullName;
    }
}
