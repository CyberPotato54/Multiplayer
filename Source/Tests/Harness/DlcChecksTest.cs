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

    [TestCase(1000, 1000, true)]
    [TestCase(1000, 1002, true)]
    [TestCase(1000, 998, true)]
    [TestCase(1000, 1003, false)]
    [TestCase(1000, 640, false)]
    public void QuestClock_HoldsWithinTwoTicks(int expire, int end, bool holds) =>
        DlcChecks.ClockHolds(expire, end).Should().Be(holds);

    [Test]
    public void QuestClock_TextNamesTheQuestAndBothTicks() =>
        DlcChecks.ClockText("ThreatReward_Raid_Joiner", 77, 1000, 640).Should()
            .Be("quest 77 of ThreatReward_Raid_Joiner: offer expires at map tick 1000, expired at map tick 640");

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
                              "quests, unsafe-actions, cancels, job-count, queue, map-ticks, history-letters, pit-stage, route-cursor, " +
                              "thing-count, archive-letters, growth-option, got 'colour'")]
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
        DlcChecks.CheckRead("wait-read", A("thing-cell 5 !70,64 fired"))
            .Should().Be("wait-read: ! is for expect-read, got '!70,64'");
    }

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
    public void DriveVerbArgs(string verb, string args, string? reason) =>
        DlcChecks.CheckDrive(verb, A(args)).Should().Be(reason);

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
}
