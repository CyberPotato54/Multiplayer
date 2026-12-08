using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class PlanParserTest
{
    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    [Test]
    public void Parse_ReadsHeaderAndEveryCondition()
    {
        var text = "role = a\n" +
                   "events = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n" +
                   "# comment\n" +
                   "\n" +
                   "when menu do connect 127.0.0.1:30512\n" +
                   "when playing do speed 3\n" +
                   "when timer >= 3000 do fault-trace\n" +
                   "when timer += 600 do speed 2 0\n" +
                   "when tick == 6000 do mark six\n" +
                   "when event end do quit\n";

        var plan = PlanParser.Parse(text);

        plan.Role.Should().Be("a");
        plan.EventsPath.Should().Be("X:\\harness-root\\runs\\r\\a\\harness\\events.log");
        plan.Steps.Should().HaveCount(6);
        plan.Steps.Select(s => s.Condition.Kind).Should().Equal(ConditionKind.Menu, ConditionKind.Playing,
            ConditionKind.TimerAtLeast, ConditionKind.TimerAfter, ConditionKind.TickEquals, ConditionKind.Event);
        plan.Steps.Select(s => s.Condition.Number).Should().Equal(0, 0, 3000, 600, 6000, 0);
        plan.Steps[5].Condition.Name.Should().Be("end");
        plan.Steps.Select(s => s.Verb).Should().Equal("connect", "speed", "fault-trace", "speed", "mark", "quit");
        plan.Steps[0].Args.Should().Equal("127.0.0.1:30512");
        plan.Steps[3].Args.Should().Equal("2", "0");
        plan.Steps[5].Args.Should().BeEmpty();
        plan.Steps.Select(s => s.Line).Should().Equal(5, 6, 7, 8, 9, 10);
    }

    [TestCase("when playing do mark six", "mark", 1)]
    [TestCase("when playing do quit", "quit", 0)]
    [TestCase("when playing do speed 3", "speed", 1)]
    [TestCase("when playing do speed 3 0", "speed", 2)]
    [TestCase("when menu do connect 127.0.0.1:30512", "connect", 1)]
    [TestCase("when menu do seed harness 120 0.05 1 1 D:/out.zip", "seed", 6)]
    [TestCase("when menu do seed harness 120 0.05 1 1 D:/out.zip LowestWins", "seed", 7)]
    [TestCase("when playing do join-faction 11", "join-faction", 1)]
    [TestCase("when playing do rejoin", "rejoin", 0)]
    [TestCase("when playing do joinpoint", "joinpoint", 0)]
    [TestCase("when playing do quit-window", "quit-window", 0)]
    [TestCase("when playing do leavecheck", "leavecheck", 0)]
    [TestCase("when playing do split-open 21", "split-open", 1)]
    [TestCase("when playing do split-accept", "split-accept", 0)]
    [TestCase("when playing do form-open $aMap", "form-open", 1)]
    [TestCase("when playing do set-has-quest $trader 1", "set-has-quest", 2)]
    [TestCase("when playing do bind-trader trader $aMap", "bind-trader", 2)]
    [TestCase("when playing do trade-cancel", "trade-cancel", 0)]
    [TestCase("when playing do pawn-read $baby", "pawn-read", 1)]
    [TestCase("when playing do bind-newborn baby $aMap", "bind-newborn", 2)]
    [TestCase("when tick == 5000 do pawn-read $baby", "pawn-read", 1)]
    [TestCase("when playing do form-instant 0", "form-instant", 1)]
    [TestCase("when playing do caravan-enter $trip $aMap", "caravan-enter", 2)]
    [TestCase("when playing do transfer-count $mover 1", "transfer-count", 2)]
    [TestCase("when playing do bind-caravan-pawn mover $caravan last", "bind-caravan-pawn", 3)]
    [TestCase("when playing do fault-trace", "fault-trace", 0)]
    [TestCase("when playing do fault-count", "fault-count", 0)]
    [TestCase("when playing do stall 40", "stall", 1)]
    [TestCase("when playing do stock-read 11 1", "stock-read", 2)]
    [TestCase("when playing do stock-open 11", "stock-open", 1)]
    [TestCase("when tick == 3000 do fault-state", "fault-state", 0)]
    [TestCase("when tick == 3000 do fault-state 4242", "fault-state", 1)]
    [TestCase("when menu do replay D:/a.zip 18000 3", "replay", 3)]
    [TestCase("when menu do replay D:/a.zip 18000 3 D:/d.log", "replay", 4)]
    [TestCase("when menu do replay D:/a.zip 0 1", "replay", 3)]
    [TestCase("when menu do replay D:/a.zip 0 4", "replay", 3)]
    [TestCase("when playing do select-tile 6 12", "select-tile", 2)]
    [TestCase("when playing do select-tile 0 0", "select-tile", 2)]
    [TestCase("when playing do create-faction HarnessColonyB", "create-faction", 1)]
    [TestCase("when playing do create-faction HarnessColonyB MealSurvivalPack:40", "create-faction", 2)]
    [TestCase("when playing do unforbid 3 MealSurvivalPack", "unforbid", 2)]
    [TestCase("when playing do unforbid $bMap MealSurvivalPack,MedicineIndustrial", "unforbid", 2)]
    [TestCase("when playing do speed 3 colony", "speed", 2)]
    [TestCase("when menu do host D:/a.zip 30512 0", "host", 3)]
    [TestCase("when playing do save-replay D:/o.zip", "save-replay", 1)]
    [TestCase("when playing do devmode 1", "devmode", 1)]
    [TestCase("when menu do econ-seed-a harness 120 0.05 1 1 D:/out.zip Peaceful", "econ-seed-a", 7)]
    [TestCase("when playing do god-mode on", "god-mode", 1)]
    [TestCase("when playing do god-mode off", "god-mode", 1)]
    [TestCase("when playing do build 3 Wall WoodLog 10,12", "build", 4)]
    [TestCase("when playing do build $aMap OrbitalTradeBeacon - $aWall1", "build", 4)]
    [TestCase("when playing do yard-build 3 Wall BlocksGranite", "yard-build", 3)]
    [TestCase("when playing do bind-spectators", "bind-spectators", 0)]
    [TestCase("when playing do launch-pods 812 5120 4 30,40", "launch-pods", 4)]
    [TestCase("when playing do launch-pods $pod1 $bTile $bMap $yardX,$yardZ", "launch-pods", 4)]
    [TestCase("when playing do caravan-goto 812 5120", "caravan-goto", 2)]
    [TestCase("when playing do wait-caravan 812 5120 b-caravan", "wait-caravan", 3)]
    [TestCase("when playing do wait-thing 3 901 thing-a", "wait-thing", 3)]
    [TestCase("when playing do bind-colony b", "bind-colony", 1)]
    [TestCase("when playing do expect-allowed 3 11 yes 901,902", "expect-allowed", 4)]
    [TestCase("when playing do expect-allowed 3 11 no 901", "expect-allowed", 4)]
    [TestCase("when playing do stockpile 3 7002", "stockpile", 2)]
    [TestCase("when playing do stockpile $aMap $aBeacon", "stockpile", 2)]
    [TestCase("when playing do stockpile 3 goods:MealSurvivalPack", "stockpile", 2)]
    [TestCase("when playing do stockpile 3 40,50", "stockpile", 2)]
    [TestCase("when playing do stockpile $bMap 40,50,44,53", "stockpile", 2)]
    [TestCase("when playing do deconstruct 3 VanometricPowerCell", "deconstruct", 2)]
    [TestCase("when playing do deconstruct $aMap VanometricPowerCell", "deconstruct", 2)]
    [TestCase("when playing do wait-stock 16 1 0 9000", "wait-stock", 4)]
    [TestCase("when playing do fault-count-later 8000", "fault-count-later", 1)]
    [TestCase("when playing do expect-stock 16 1 0", "expect-stock", 3)]
    [TestCase("when playing do expect-stock $aFaction 1 1", "expect-stock", 3)]
    [TestCase("when playing do expect-stock $aFaction 1 1 1", "expect-stock", 4)]
    [TestCase("when playing do expect-archive 16 message caravan:13 1", "expect-archive", 4)]
    [TestCase("when playing do expect-archive $spectators message caravan:$caravan 0 0", "expect-archive", 5)]
    [TestCase("when playing do expect-archive 16 message caravan:13 1 since:218542", "expect-archive", 5)]
    [TestCase("when playing do expect-archive $spectators message caravan:$caravan 0 0 since:218542",
        "expect-archive", 6)]
    [TestCase("when playing do expect-news view message text:aurora 1", "expect-news", 4)]
    [TestCase("when playing do expect-news stack letter def:PositiveEvent 1 1", "expect-news", 5)]
    [TestCase("when playing do world-condition Aurora 2500", "world-condition", 2)]
    [TestCase("when playing do wait-condition Aurora ended", "wait-condition", 2)]
    [TestCase("when playing do devaction doincident RansomDemand", "devaction", 2)]
    [TestCase("when playing do devaction forcebirthday pawn $child map $aMap", "devaction", 5)]
    [TestCase("when playing do devaction spawnpawn... Gorilla at $aLandX,$aLandZ", "devaction", 4)]
    [TestCase("when playing do devaction generatequest... ThreatReward_Raid_Joiner 500points world", "devaction", 4)]
    [TestCase("when playing do expect-quest MechanoidSignal any 1", "expect-quest", 3)]
    [TestCase("when playing do expect-quest MechanoidSignal $otherColony 1 1", "expect-quest", 4)]
    [TestCase("when playing do expect-quest ThreatReward_Raid_Joiner any 1 1 map:$aMap", "expect-quest", 5)]
    [TestCase("when playing do quest-clock ThreatReward_Raid_Joiner $bMap done", "quest-clock", 3)]
    [TestCase("when playing do expect-no-error", "expect-no-error", 0)]
    [TestCase("when playing do expect-no-error unknown", "expect-no-error", 1)]
    [TestCase("when playing do expect-read forage $animal true", "expect-read", 3)]
    [TestCase("when playing do wait-read growth-session $child 1 s1", "wait-read", 4)]
    [TestCase("when playing do cancel-read leaked", "cancel-read", 1)]
    [TestCase("when playing do view-map $aMap", "view-map", 1)]
    [TestCase("when playing do view-map $aMap 52,64", "view-map", 2)]
    [TestCase("when playing do bind-thing child Human $aMap newest", "bind-thing", 4)]
    [TestCase("when playing do animal-column forage $animal off", "animal-column", 3)]
    [TestCase("when playing do fish-zone $aMap 12", "fish-zone", 2)]
    [TestCase("when playing do fish-tab $fishZone 120", "fish-tab", 2)]
    [TestCase("when playing do save-menu dlc-save2", "save-menu", 1)]
    [TestCase("when playing do order-job $colonist InvestigateMonolith $monolith", "order-job", 3)]
    [TestCase("when playing do gizmo-click $monolith Activate", "gizmo-click", 2)]
    [TestCase("when playing do dialog-option Dialog_MessageBox 0", "dialog-option", 2)]
    [TestCase("when playing do expect-gizmo $monolith Activate disabled", "expect-gizmo", 3)]
    [TestCase("when event flag-off do expect-gizmo $monolith @targeter guarded", "expect-gizmo", 3)]
    [TestCase("when playing do gizmo-click $monolith @targeter", "gizmo-click", 2)]
    [TestCase("when playing do expect-option $console $pawn Pilot dead", "expect-option", 4)]
    [TestCase("when playing do psychic-ritual $spot SummonAnimals", "psychic-ritual", 2)]
    [TestCase("when playing do pit-collapse $pitgate", "pit-collapse", 1)]
    [TestCase("when playing do view-map $aMap $corpseCell", "view-map", 2)]
    public void Parse_AcceptsEveryVerbAtItsArgumentCounts(string step, string verb, int args)
    {
        var plan = PlanParser.Parse(Header + step + "\n");
        plan.Steps.Should().ContainSingle();
        plan.Steps[0].Verb.Should().Be(verb);
        plan.Steps[0].Args.Should().HaveCount(args);
    }

    [TestCase("when playing do mark", "mark takes 1 arguments, got 0")]
    [TestCase("when menu do connect a b", "connect takes 1 arguments, got 2")]
    [TestCase("when menu do seed a b c d e", "seed takes 6 to 7 arguments, got 5")]
    [TestCase("when playing do join-faction", "join-faction takes 1 arguments, got 0")]
    [TestCase("when playing do rejoin x", "rejoin takes 0 arguments, got 1")]
    [TestCase("when playing do joinpoint x", "joinpoint takes 0 arguments, got 1")]
    [TestCase("when playing do fault-count x", "fault-count takes 0 arguments, got 1")]
    [TestCase("when playing do speed 1 2 3", "speed takes 1 to 2 arguments, got 3")]
    [TestCase("when playing do stall", "stall takes 1 arguments, got 0")]
    [TestCase("when playing do stall 4 5", "stall takes 1 arguments, got 2")]
    [TestCase("when playing do stock-read 11", "stock-read takes 2 arguments, got 1")]
    [TestCase("when playing do stock-open 11 1", "stock-open takes 1 arguments, got 2")]
    [TestCase("when tick == 3000 do fault-state 1 2", "fault-state takes 0 to 1 arguments, got 2")]
    [TestCase("when menu do replay a b", "replay takes 3 to 4 arguments, got 2")]
    [TestCase("when playing do select-tile 6", "select-tile takes 2 arguments, got 1")]
    [TestCase("when playing do create-faction", "create-faction takes 1 to 12 arguments, got 0")]
    [TestCase("when playing do create-faction A B C D E F G H I J K L M",
        "create-faction takes 1 to 12 arguments, got 13")]
    [TestCase("when playing do unforbid 3", "unforbid takes 2 arguments, got 1")]
    [TestCase("when playing do unforbid 3 A B", "unforbid takes 2 arguments, got 3")]
    [TestCase("when menu do econ-seed-a harness 120 0.05 1 1 D:/out.zip", "econ-seed-a takes 7 arguments, got 6")]
    [TestCase("when playing do god-mode", "god-mode takes 1 arguments, got 0")]
    [TestCase("when playing do build 3 Wall WoodLog", "build takes 4 arguments, got 3")]
    [TestCase("when playing do yard-build 3 Wall", "yard-build takes 3 to 5 arguments, got 2")]
    [TestCase("when playing do yard-build 3 Wall Steel nowait optional extra",
        "yard-build takes 3 to 5 arguments, got 6")]
    [TestCase("when playing do bind-spectators x", "bind-spectators takes 0 arguments, got 1")]
    [TestCase("when playing do launch-pods 812 5120 4", "launch-pods takes 4 to 5 arguments, got 3")]
    [TestCase("when playing do caravan-goto 812", "caravan-goto takes 2 arguments, got 1")]
    [TestCase("when playing do wait-caravan 812 5120", "wait-caravan takes 3 arguments, got 2")]
    [TestCase("when playing do wait-thing 3 901", "wait-thing takes 3 arguments, got 2")]
    [TestCase("when playing do bind-colony", "bind-colony takes 1 arguments, got 0")]
    [TestCase("when playing do expect-allowed 3 11 yes", "expect-allowed takes 4 arguments, got 3")]
    [TestCase("when playing do stockpile 3", "stockpile takes 2 arguments, got 1")]
    [TestCase("when playing do stockpile 3 7002 1", "stockpile takes 2 arguments, got 3")]
    [TestCase("when playing do deconstruct 3", "deconstruct takes 2 arguments, got 1")]
    [TestCase("when playing do wait-stock 16 1 0", "wait-stock takes 4 arguments, got 3")]
    [TestCase("when playing do expect-stock 16 1", "expect-stock takes 3 to 4 arguments, got 2")]
    [TestCase("when playing do expect-stock 16 1 0 1 1", "expect-stock takes 3 to 4 arguments, got 5")]
    [TestCase("when playing do expect-archive 16 message any", "expect-archive takes 4 to 8 arguments, got 3")]
    [TestCase("when playing do expect-archive 16 message any 0 0 a b since:1 2",
        "expect-archive takes 4 to 8 arguments, got 9")]
    [TestCase("when playing do expect-news view message any", "expect-news takes 4 to 5 arguments, got 3")]
    [TestCase("when playing do expect-news view any any 0 1 2", "expect-news takes 4 to 5 arguments, got 6")]
    [TestCase("when playing do world-condition Aurora", "world-condition takes 2 arguments, got 1")]
    [TestCase("when playing do world-incident Aurora", "unknown verb 'world-incident'")]
    [TestCase("when playing do wait-condition Aurora", "wait-condition takes 2 arguments, got 1")]
    [TestCase("when playing do devaction", "devaction takes 1 to 12 arguments, got 0")]
    [TestCase("when playing do devaction x at 1,2 pawn 5", "devaction: at and pawn exclude each other")]
    [TestCase("when playing do devaction x map 0 extra",
        "devaction: only at, pawn, map, world and ui may follow the children, got 'extra'")]
    [TestCase("when playing do expect-quest MechanoidSignal any", "expect-quest takes 3 to 5 arguments, got 2")]
    [TestCase("when playing do expect-quest MechanoidSignal x 1",
        "expect-quest: the faction must be a faction id, a $name or any, got 'x'")]
    [TestCase("when playing do quest-clock X 0", "quest-clock takes 3 arguments, got 2")]
    [TestCase("when playing do quest-clock X 0 Done", "quest-clock: the signal must be [a-z0-9-]+, got 'Done'")]
    [TestCase("when playing do expect-no-error x", "expect-no-error: the argument must be unknown, got 'x'")]
    [TestCase("when playing do expect-no-error unknown x", "expect-no-error takes 0 to 1 arguments, got 2")]
    [TestCase("when playing do expect-read forage x true", "expect-read: forage needs a thing id, got 'x'")]
    [TestCase("when playing do wait-read forage 5 true", "wait-read takes 4 arguments, got 3")]
    [TestCase("when playing do cancel-read", "cancel-read takes 1 arguments, got 0")]
    [TestCase("when playing do cancel-read a b", "cancel-read takes 1 arguments, got 2")]
    [TestCase("when playing do cancel-read Leaked", "cancel-read: the signal must be [a-z0-9-]+, got 'Leaked'")]
    [TestCase("when playing do view-map 0 52", "view-map: the cell must be x,z, got '52'")]
    [TestCase("when playing do bind-thing a Gorilla 0 middle",
        "bind-thing: the order must be newest or oldest, got 'middle'")]
    [TestCase("when playing do bind-caravan-pawn mover $caravan middle",
        "bind-caravan-pawn: the end must be first or last, got 'middle'")]
    [TestCase("when playing do transfer-count $mover many",
        "transfer-count: the count must be a whole number of 0 or more, got 'many'")]
    [TestCase("when playing do set-has-quest $trader 3", "set-has-quest: the value must be 0 or 1, got '3'")]
    [TestCase("when playing do pawn-read baby", "pawn-read: the pawn must be a thing id or a $name, got 'baby'")]
    [TestCase("when playing do pawn-read", "pawn-read takes 1 arguments, got 0")]
    [TestCase("when playing do trade-cancel now", "trade-cancel takes 0 arguments, got 1")]
    [TestCase("when playing do caravan-enter 5", "caravan-enter takes 2 arguments, got 1")]
    [TestCase("when playing do form-open map", "form-open: the map must be a map id or a $name, got 'map'")]
    [TestCase("when playing do split-accept now", "split-accept takes 0 arguments, got 1")]
    [TestCase("when playing do animal-column fly 5 on", "animal-column: the column must be forage or dig, got 'fly'")]
    [TestCase("when playing do expect-option 5 6 Pilot", "expect-option takes 4 arguments, got 3")]
    [TestCase("when playing do expect-gizmo 5 Activate maybe",
        "expect-gizmo: the state must be enabled, disabled, guarded or absent, got 'maybe'")]
    [TestCase("when playing do expect-gizmo 5 @activate disabled",
        "expect-gizmo: the gizmo must be a label word or @targeter, got '@activate'")]
    public void Parse_RefusesWrongArgumentCounts(string step, string reason)
    {
        var act = () => PlanParser.Parse(Header + step + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [TestCase("x")]
    [TestCase("-1")]
    public void Parse_RefusesABadThingId(string value)
    {
        var act = () => PlanParser.Parse(Header + "when tick == 3000 do fault-state " + value + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == $"fault-state: the thing id must be an integer >= 0, got '{value}'");
    }

    [TestCase("x", "3", "replay: ticks must be an integer >= 0, got 'x'")]
    [TestCase("-1", "3", "replay: ticks must be an integer >= 0, got '-1'")]
    [TestCase("100", "0", "replay: speed must be 1 to 4, got '0'")]
    [TestCase("100", "5", "replay: speed must be 1 to 4, got '5'")]
    [TestCase("100", "x", "replay: speed must be 1 to 4, got 'x'")]
    public void Parse_RefusesBadReplayNumbers(string ticks, string speed, string reason)
    {
        var act = () => PlanParser.Parse(Header + "when menu do replay D:/a.zip " + ticks + " " + speed + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [TestCase("D:/a.zip 70000 0", "host: the port must be 1 to 65535, got '70000'")]
    [TestCase("D:/a.zip 0 0", "host: the port must be 1 to 65535, got '0'")]
    [TestCase("D:/a.zip x 0", "host: the port must be 1 to 65535, got 'x'")]
    [TestCase("D:/a.zip 30512 2", "host: debug must be 0 or 1, got '2'")]
    public void Parse_RefusesBadHostArguments(string args, string reason)
    {
        var act = () => PlanParser.Parse(Header + "when menu do host " + args + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [TestCase("2")]
    [TestCase("x")]
    [TestCase("-1")]
    public void Parse_RefusesABadDevModeValue(string value)
    {
        var act = () => PlanParser.Parse(Header + "when playing do devmode " + value + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == $"devmode: the value must be 0 or 1, got '{value}'");
    }

    [TestCase("12", "6")]
    [TestCase("-1", "6")]
    [TestCase("x", "6")]
    [TestCase("0", "x")]
    public void Parse_RefusesABadTileBand(string min, string max)
    {
        var act = () => PlanParser.Parse(Header + "when playing do select-tile " + min + " " + max + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == $"select-tile: the band must be two integers with 0 <= min <= max, got '{min} {max}'");
    }

    [Test]
    public void YardBuild_NoWait()
    {
        var plan = PlanParser.Parse(Header + "when playing do yard-build 0 Wall Steel nowait\n" +
                                    "when playing do yard-build 1 Wall Steel\n");

        plan.Steps[0].Args.Should().Equal("0", "Wall", "Steel", "nowait");
        plan.Steps[1].Args.Should().Equal("1", "Wall", "Steel");

        var act = () => PlanParser.Parse(Header + "when playing do yard-build 0 Wall Steel later\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "yard-build: the fourth argument must be nowait, got 'later'");
    }

    // Night 1 row 17: a yard that finds no square must not end the plan on a 120 by 120 map, so the fifth argument
    // `optional` (after nowait) lets the verb record "no square" and finish.
    [Test]
    public void YardBuild_Optional()
    {
        var plan = PlanParser.Parse(Header + "when playing do yard-build 0 Wall Steel nowait optional\n");

        plan.Steps[0].Args.Should().Equal("0", "Wall", "Steel", "nowait", "optional");

        var act = () => PlanParser.Parse(Header + "when playing do yard-build 0 Wall Steel nowait later\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "yard-build: the fifth argument must be optional, got 'later'");
        act = () => PlanParser.Parse(Header + "when playing do yard-build 0 Wall Steel wait optional\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "yard-build: the fourth argument must be nowait, got 'wait'");
    }

    [Test]
    public void PlanVerbs_NamesEveryVerb()
    {
        PlanVerbs.ArgCounts.Keys.Should().BeEquivalentTo("mark", "quit", "speed", "connect", "seed", "join-faction",
            "rejoin", "joinpoint", "fault-trace", "fault-count", "stall", "fault-state", "replay", "select-tile",
            "create-faction", "savehash", "reload", "roundtrip", "host", "save-replay", "devmode", "chat", "quit-save",
            "world-view", "throttle",
            "stock-read", "stock-open", "econ-seed-a", "god-mode", "build", "yard-build", "bind-spectators",
            "launch-pods", "caravan-goto", "caravan-teleport", "wait-caravan", "wait-thing", "bind-colony", "bind-settle-tile", "expect-allowed",
            "resume-paused", "unforbid", "visit", "visit-leave", "link-read", "double", "vote", "end-link", "keep-link",
            "link-again", "force-normal", "hostile-clear", "set-relation", "remove-map", "found-home", "visit-limit",
            "visit-pods", "probe", "scenario-read", "ideo-read", "static-read", "cctor", "build-free", "quit-window",
            "stockpile", "deconstruct", "expect-stock", "leavecheck", "split-open", "expect-archive",
            "expect-news", "world-condition", "wait-condition", "devaction",
            "expect-quest", "quest-clock", "expect-no-error", "expect-read", "wait-read", "cancel-read", "view-map", "bind-thing",
            "animal-column", "fish-zone", "fish-tab", "save-menu", "order-job", "gizmo-click", "dialog-option",
            "expect-gizmo", "expect-option", "psychic-ritual", "forge-pilot", "forge-activate", "queue-incident", "pit-collapse",
            "harbinger-check", "bind-caravan-pawn", "transfer-count", "split-accept",
            "form-open", "form-instant", "caravan-enter", "set-has-quest", "bind-trader", "trade-cancel", "pawn-read", "bind-newborn",
            "quest-handoff", "forge-quest-handoff", "forge-quest-accept", "quest-generate", "expect-generated", "allow-violent-quests",
            "forge-launch-pods", "forge-launch-other", "claim", "release", "take-over", "forge-claim", "forge-order", "order-pawn",
            "presence-read", "view-recall", "wait-stock", "fault-count-later", "forge-set-faction", "precondition", "select-thing",
            "difficulty-set", "forge-difficulty-set", "storyteller-set", "forge-admin-apply", "forge-difficulty-mode",
            "difficulty-draft", "set-classic-mortars", "set-world-classic-mortars", "sitter-try", "ritual-read", "forge-quest-accept-soft", "forge-launch-orbit", "forge-create-faction", "gizmo-click-soft", "vat-enter", "quest-subquest", "set-map-ticks", "add-colonist", "signal-after");
    }

    [Test]
    public void PitCollapse_TakesOneThingId()
    {
        PlanParser.Parse(Header + "when playing do pit-collapse $pitgate\n").Steps[0].Args.Should().Equal("$pitgate");
        PlanParser.Parse(Header + "when playing do pit-collapse 4711\n").Steps[0].Args.Should().Equal("4711");

        var none = () => PlanParser.Parse(Header + "when playing do pit-collapse\n");
        none.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "pit-collapse takes 1 arguments, got 0");
        var two = () => PlanParser.Parse(Header + "when playing do pit-collapse a b\n");
        two.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "pit-collapse takes 1 arguments, got 2");
        var word = () => PlanParser.Parse(Header + "when playing do pit-collapse gate\n");
        word.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "pit-collapse: the gate must be a thing id or a $name, got 'gate'");
    }

    [Test]
    public void QuitSave_TakesNoArgument_OrAnyway()
    {
        PlanParser.Parse(Header + "when playing do quit-save anyway\n").Steps[0].Args.Should().Equal("anyway");
        var plan = PlanParser.Parse(Header + "when playing do quit-save\n");
        plan.Steps[0].Verb.Should().Be("quit-save");

        var act = () => PlanParser.Parse(Header + "when playing do quit-save now\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "quit-save: the argument must be anyway, got 'now'");
        var two = () => PlanParser.Parse(Header + "when playing do quit-save anyway now\n");
        two.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "quit-save takes 0 to 1 arguments, got 2");
    }

    [Test]
    public void WorldView_OnOffOrNoMap()
    {
        PlanParser.Parse(Header + "when playing do world-view on\n").Steps[0].Args.Should().Equal("on");
        PlanParser.Parse(Header + "when playing do world-view off\n").Steps[0].Args.Should().Equal("off");
        PlanParser.Parse(Header + "when playing do world-view nomap\n").Steps[0].Args.Should().Equal("nomap");

        var act = () => PlanParser.Parse(Header + "when playing do world-view up\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "world-view: the mode must be on, off or nomap, got 'up'");
    }

    // world-condition <condition def> <ticks> sends the debug tree's "Add Game Condition..." node with that duration,
    // whose children run from 2,500 to 60,000 ticks in steps of 2,500 (DebugActionsMapManagement.AddGameCondition).
    [TestCase("2500")]
    [TestCase("5000")]
    [TestCase("60000")]
    public void WorldCondition_TakesADurationOfTheDebugTree(string ticks)
    {
        PlanParser.Parse(Header + $"when playing do world-condition Aurora {ticks}\n").Steps[0].Args.Should()
            .Equal("Aurora", ticks);
    }

    [TestCase("0")]
    [TestCase("2499")]
    [TestCase("2501")]
    [TestCase("62500")]
    [TestCase("-2500")]
    [TestCase("x")]
    [TestCase("$ticks")]
    public void WorldCondition_RefusesADurationTheDebugTreeLacks(string ticks)
    {
        var act = () => PlanParser.Parse(Header + $"when playing do world-condition Aurora {ticks}\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == $"world-condition: the ticks must be a multiple of 2500 from 2500 to 60000, got '{ticks}'");
    }

    [TestCase(2500, true)]
    [TestCase(57500, true)]
    [TestCase(60000, true)]
    [TestCase(0, false)]
    [TestCase(1250, false)]
    [TestCase(62500, false)]
    public void IsConditionDuration_IsAChildOfTheDebugNode(int ticks, bool expected) =>
        DebugLabels.IsConditionDuration(ticks).Should().Be(expected);

    [Test]
    public void Throttle_Bounds()
    {
        PlanParser.Parse(Header + "when playing do throttle 40 120\n").Steps[0].Args.Should().Equal("40", "120");

        var ms = () => PlanParser.Parse(Header + "when playing do throttle 0 10\n");
        ms.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "throttle: ms must be 1 to 500, got '0'");

        var seconds = () => PlanParser.Parse(Header + "when playing do throttle 40 4000\n");
        seconds.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "throttle: seconds must be 1 to 3600, got '4000'");
    }

    [Test]
    public void Chat_KeepsItsArguments()
    {
        var plan = PlanParser.Parse(Header + "when playing do chat /offline claim 3\n");

        plan.Steps[0].Verb.Should().Be("chat");
        plan.Steps[0].Args.Should().Equal("/offline", "claim", "3");
        PlanText.Format(plan).Should().Contain("when playing do chat /offline claim 3");
    }

    [Test]
    public void Chat_NeedsText()
    {
        var act = () => PlanParser.Parse(Header + "when playing do chat\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "chat takes 1 to 32 arguments, got 0");
    }

    [TestCase("create-faction HarnessColonyB MealSurvivalPack", "create-faction: the starting item must be Def:count " +
        "with a count of 1 or more, got 'MealSurvivalPack'")]
    [TestCase("create-faction HarnessColonyB MealSurvivalPack:0",
        "create-faction: the starting item must be Def:count with a count of 1 or more, got 'MealSurvivalPack:0'")]
    [TestCase("unforbid x MealSurvivalPack", "unforbid: the map must be a map id or a $name, got 'x'")]
    [TestCase("unforbid -1 MealSurvivalPack", "unforbid: the map must be a map id or a $name, got '-1'")]
    [TestCase("unforbid 3 A:4", "unforbid: the defs must be a comma list of def names, got 'A:4'")]
    [TestCase("unforbid 3 A,,B", "unforbid: the defs must be a comma list of def names, got 'A,,B'")]
    public void Parse_RefusesBadFoodArguments(string step, string reason)
    {
        var act = () => PlanParser.Parse(Header + "when playing do " + step + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    private const string StockpileTargetReason =
        "stockpile: the target must be a beacon thing id or a $name, goods:<DefName>, x,z or x1,z1,x2,z2, got ";

    [TestCase("god-mode", "maybe", "god-mode: the value must be on or off, got 'maybe'")]
    [TestCase("expect-allowed 3 11", "perhaps 901", "expect-allowed: the answer must be yes or no, got 'perhaps'")]
    [TestCase("stockpile", "x 7002", "stockpile: the map must be a map id or a $name, got 'x'")]
    [TestCase("stockpile", "3 -1", StockpileTargetReason + "'-1'")]
    [TestCase("stockpile", "3 40,50,44", StockpileTargetReason + "'40,50,44'")]
    [TestCase("stockpile", "3 goods:", StockpileTargetReason + "'goods:'")]
    [TestCase("deconstruct", "-1 VanometricPowerCell", "deconstruct: the map must be a map id or a $name, got '-1'")]
    [TestCase("deconstruct", "3 Power,Cell", "deconstruct: the def must be one def name, got 'Power,Cell'")]
    [TestCase("expect-stock", "x 1 1", "expect-stock: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("expect-stock", "16 -1 1", "expect-stock: the least readout must be an integer of 0 or more, got '-1'")]
    [TestCase("expect-stock", "16 1 y", "expect-stock: the least groups must be an integer of 0 or more, got 'y'")]
    [TestCase("expect-stock", "16 1 1 z", "expect-stock: the least unpowered must be an integer of 0 or more, got 'z'")]
    [TestCase("wait-stock", "16 1 1 z", "wait-stock: the wait must be an integer of 0 or more, got 'z'")]
    public void Parse_RefusesABadValueOfAnEconVerb(string verbAndLead, string rest, string reason)
    {
        var act = () => PlanParser.Parse(Header + "when playing do " + verbAndLead + " " + rest + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [Test]
    public void PlanText_RoundTrips()
    {
        var text = Header +
                   "when menu do connect 127.0.0.1:30512\n" +
                   "when playing do speed 2 0\n" +
                   "when timer >= 3000 do fault-trace\n" +
                   "when timer += 600 do mark six\n" +
                   "when tick == 6000 do mark six\n" +
                   "when event end do quit\n";

        var plan = PlanParser.Parse(text);
        var again = PlanParser.Parse(PlanText.Format(plan));

        PlanText.Format(again).Should().Be(PlanText.Format(plan));
        again.Steps.Should().HaveCount(6);
        PlanText.Format(plan).Should().Contain("when timer += 600 do mark six");
    }

    [Test]
    public void Parse_ReadsDigestAndSample()
    {
        var plan = PlanParser.Parse("role = a\nevents = e.log\ndigest = d.log\nsample = 600\nwhen playing do quit\n");
        plan.DigestPath.Should().Be("d.log");
        plan.Sample.Should().Be(600);
    }

    [Test]
    public void Parse_WithoutDigest_HasNoDigest()
    {
        var plan = PlanParser.Parse(Header + "when playing do quit\n");
        plan.DigestPath.Should().BeNull();
        plan.Sample.Should().Be(0);
    }

    [Test]
    public void Parse_SampleWithoutDigest_IsRefused()
    {
        var act = () => PlanParser.Parse(Header + "sample = 600\nwhen playing do quit\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "sample needs digest");
    }

    [TestCase("savehash", "savehash")]
    [TestCase("savehash", "savehash xml")]
    [TestCase("roundtrip", "roundtrip")]
    public void Parse_SavehashRepeatedAtOneTick_IsRefused(string first, string second)
    {
        var act = () => PlanParser.Parse(
            Header + "when tick == 100 do " + first + "\nwhen tick == 100 do " + second + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 4 &&
            e.Reason == first + " at tick == 100 repeats the step of line 3");
    }

    [Test]
    public void Parse_SavehashAtOtherTicksOrWithOtherVerbs_IsAccepted()
    {
        var plan = PlanParser.Parse(Header + "when tick == 100 do savehash\nwhen tick == 100 do roundtrip\n" +
                                    "when tick == 100 do quit\nwhen tick == 101 do savehash\n");
        plan.Steps.Should().HaveCount(4);
    }

    [Test]
    public void Parse_DuplicateSample_IsRefusedAtTheSecondLine()
    {
        var act = () => PlanParser.Parse(Header + "digest = d.log\nsample = 600\nsample = 300\nwhen playing do quit\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 5 && e.Reason == "duplicate header key 'sample'");
    }

    [Test]
    public void Parse_SampleBeforeDigest_IsAccepted()
    {
        var plan = PlanParser.Parse(Header + "sample = 600\ndigest = d.log\nwhen playing do quit\n");
        plan.DigestPath.Should().Be("d.log");
        plan.Sample.Should().Be(600);
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("x")]
    public void Parse_SampleMustBePositive(string value)
    {
        var act = () => PlanParser.Parse(Header + "digest = d.log\nsample = " + value + "\nwhen playing do quit\n");
        act.Should().Throw<PlanException>()
            .Where(e => e.Line == 4 && e.Reason == "sample must be a positive integer");
    }

    [Test]
    public void Parse_RejectsADuplicateDigest()
    {
        var act = () => PlanParser.Parse(Header + "digest = d.log\ndigest = e.log\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 4 && e.Reason == "duplicate header key 'digest'");
    }

    [Test]
    public void Parse_TickStepWithANonTickVerb_IsRefused()
    {
        var act = () => PlanParser.Parse(Header + "when tick == 5 do speed 3\n");
        act.Should().Throw<PlanException>()
            .Where(e => e.Line == 3 && e.Reason == "speed cannot run at tick == N");
    }

    [Test]
    public void Parse_TickStepsMustNotGoBack()
    {
        var act = () => PlanParser.Parse(Header + "when tick == 600 do mark a\nwhen tick == 300 do mark b\n");
        act.Should().Throw<PlanException>()
            .Where(e => e.Line == 4 && e.Reason == "tick == 300 comes after tick == 600");
    }

    [Test]
    public void Parse_TickStepsOfOneTick_KeepFileOrder()
    {
        var plan = PlanParser.Parse(Header + "when tick == 600 do mark a\nwhen tick == 600 do mark b\n");
        plan.Steps.Select(s => s.Args[0]).Should().Equal("a", "b");
    }

    [Test]
    public void PlanVerbs_TickVerbs()
    {
        PlanVerbs.TickVerbs.Should().BeEquivalentTo("mark", "quit", "fault-trace", "fault-count", "fault-state",
            "savehash", "reload", "roundtrip", "link-read", "scenario-read", "ideo-read", "static-read", "pawn-read", "ritual-read");
        PlanVerbs.TickOnlyVerbs.Should().BeEquivalentTo("savehash", "reload", "roundtrip", "link-read");
    }

    [TestCase("when tick == 600 do savehash xml")]
    [TestCase("when tick == 600 do savehash")]
    [TestCase("when tick == 600 do reload")]
    [TestCase("when tick == 600 do roundtrip")]
    [TestCase("when tick == 600 do roundtrip xml")]
    public void Parse_AcceptsThePartBTickVerbs(string line)
    {
        var plan = PlanParser.Parse(Header + line + "\n");
        plan.Steps.Should().HaveCount(1);
        plan.Steps[0].Condition.Kind.Should().Be(ConditionKind.TickEquals);
    }

    [TestCase("savehash")]
    [TestCase("reload")]
    [TestCase("roundtrip")]
    public void Parse_RefusesAPartBTickVerbOutsideATickStep(string verb)
    {
        var act = () => PlanParser.Parse(Header + "when playing do " + verb + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == verb + " runs only at tick == N");
    }

    [TestCase("savehash")]
    [TestCase("roundtrip")]
    public void Parse_RefusesAnArgumentOtherThanXml(string verb)
    {
        var act = () => PlanParser.Parse(Header + "when tick == 600 do " + verb + " json\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == verb + ": the argument must be xml, got 'json'");
    }

    [Test]
    public void PlanText_RoundTripsDigestHeaders()
    {
        var plan = new Plan("a", "e.log", new List<PlanStep>(), "d.log", 600);
        var text = PlanText.Format(plan);
        text.Should().Contain("events = e.log\ndigest = d.log\nsample = 600\n");
        var again = PlanParser.Parse(text);
        again.DigestPath.Should().Be("d.log");
        again.Sample.Should().Be(600);
        again.Steps.Should().BeEmpty();
    }

    [TestCase("when playing do fly", 3, "unknown verb 'fly'")]
    [TestCase("when timer > 5 do quit", 3, "unknown condition 'timer > 5'")]
    [TestCase("when timer >= -1 do quit", 3, "unknown condition 'timer >= -1'")]
    [TestCase("when playing do speed", 3, "speed takes 1 to 2 arguments, got 0")]
    [TestCase("when playing do quit now", 3, "quit takes 0 arguments, got 1")]
    [TestCase("when playing quit", 3, "expected 'when <condition> do <verb> [args]'")]
    [TestCase("colour = red", 3, "unknown header key 'colour'")]
    public void Parse_RejectsBadLines(string line, int lineNo, string reason)
    {
        var act = () => PlanParser.Parse(Header + line + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == lineNo && e.Reason == reason);
    }

    [Test]
    public void Parse_RejectsADuplicateHeaderKey()
    {
        var act = () => PlanParser.Parse(Header + "role = b\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "duplicate header key 'role'");
    }

    [Test]
    public void Parse_RejectsAHeaderAfterAStep()
    {
        var act = () => PlanParser.Parse(Header + "when playing do quit\nevents = x\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 4 && e.Reason == "a header line after the first step");
    }

    [Test]
    public void Parse_RequiresRoleAndEvents()
    {
        var noRole = () => PlanParser.Parse("events = x\n");
        noRole.Should().Throw<PlanException>().Where(e => e.Line == 0 && e.Reason == "missing role");

        var noEvents = () => PlanParser.Parse("role = a\n");
        noEvents.Should().Throw<PlanException>().Where(e => e.Line == 0 && e.Reason == "missing events");
    }

    [TestCase("world 3")]
    [TestCase("0 1")]
    [TestCase("12 4")]
    [TestCase("$bMap 2")]
    [TestCase("all 3")]
    [TestCase("all 1")]
    public void Parse_AcceptsResumePaused(string args)
    {
        var plan = PlanParser.Parse(Header + "when playing do resume-paused " + args + "\n");

        plan.Steps.Should().ContainSingle().Which.Verb.Should().Be("resume-paused");
        plan.Steps[0].Args.Should().Equal(args.Split(' '));
    }

    [TestCase("all 0", "resume-paused: the speed must be 1 to 4, got '0'")]
    [TestCase("all 5", "resume-paused: the speed must be 1 to 4, got '5'")]
    [TestCase("world 0", "resume-paused: the speed must be 1 to 4, got '0'")]
    [TestCase("world 5", "resume-paused: the speed must be 1 to 4, got '5'")]
    [TestCase("world x", "resume-paused: the speed must be 1 to 4, got 'x'")]
    [TestCase("colony 3", "resume-paused: the target must be world, all, a map id or a $name, got 'colony'")]
    [TestCase("-1 3", "resume-paused: the target must be world, all, a map id or a $name, got '-1'")]
    public void Parse_RejectsBadResumePausedArguments(string args, string reason)
    {
        var act = () => PlanParser.Parse(Header + "when playing do resume-paused " + args + "\n");

        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [Test]
    public void Parse_ResumePausedTakesTwoArguments()
    {
        var act = () => PlanParser.Parse(Header + "when playing do resume-paused world\n");

        act.Should().Throw<PlanException>().Where(e => e.Reason == "resume-paused takes 2 arguments, got 1");
    }

    [Test]
    public void Parse_ResumePausedAll_TakesTwoArguments()
    {
        var act = () => PlanParser.Parse(Header + "when playing do resume-paused all\n");
        act.Should().Throw<PlanException>().Where(e => e.Reason == "resume-paused takes 2 arguments, got 1");

        PlanParser.Parse(Header + "when playing do resume-paused all 3\n").Steps.Should().ContainSingle();
    }

    [Test]
    public void Seed_TakesAnOptionalTimeControlOrScenario()
    {
        const string Head = "role = a\nevents = e.log\n";
        const string text = "when menu do seed harness 120 0.05 1 1 out.zip LowestWins";
        var plan = PlanParser.Parse(Head + text + "\n");
        plan.Steps[0].Args.Should().HaveCount(7);
        PlanText.Format(plan).Should().Contain(text);
        PlanParser.Parse(Head + "when menu do seed harness 120 0.05 1 1 out.zip\n").Steps[0].Args.Should()
            .HaveCount(6);
        PlanParser.Parse(Head + "when menu do seed harness 120 0.05 1 1 out.zip LostTribe\n").Steps[0].Args.Should()
            .HaveCount(7);
        var eight = () => PlanParser.Parse(Head + text + " x\n");
        eight.Should().Throw<PlanException>();
        var bogus = () => PlanParser.Parse(Head + "when menu do seed harness 120 0.05 1 1 out.zip Bo-gus\n");
        bogus.Should().Throw<PlanException>()
            .WithMessage("*must be a timeControl (EveryoneControls, LowestWins or HostOnly) or a ScenarioDef name*");
    }

    [TestCase("when playing do visit 16 1 2", "visit", 3)]
    [TestCase("when timer >= 4500 do visit 16 $bMap 2", "visit", 3)]
    [TestCase("when playing do visit-leave 16 1", "visit-leave", 2)]
    [TestCase("when tick == 840 do link-read pre", "link-read", 1)]
    [TestCase("when tick == 840 do link-read after-jp-2", "link-read", 1)]
    [TestCase("when playing do double speed 0 0 1 1", "double", 5)]
    [TestCase("when playing do double vote $aMap 2 $bMap 1", "double", 5)]
    public void Parse_AcceptsTheVisitVerbsAtTheirArgumentCounts(string step, string verb, int args)
    {
        var plan = PlanParser.Parse(Header + step + "\n");
        plan.Steps.Should().ContainSingle();
        plan.Steps[0].Verb.Should().Be(verb);
        plan.Steps[0].Args.Should().HaveCount(args);
    }

    [TestCase("when playing do visit 16 1", "visit takes 3 arguments, got 2")]
    [TestCase("when playing do visit 16 1 2 3", "visit takes 3 arguments, got 4")]
    [TestCase("when playing do visit-leave 16", "visit-leave takes 2 arguments, got 1")]
    [TestCase("when tick == 840 do link-read", "link-read takes 1 arguments, got 0")]
    [TestCase("when playing do double speed 0 0 1", "double takes 5 arguments, got 4")]
    [TestCase("when playing do double speed 0 0 1 1 1", "double takes 5 arguments, got 6")]
    [TestCase("when playing do double speed 0 0 1 x", "double: the speed must be 0 to 4, got 'x'")]
    [TestCase("when playing do double speed 0 5 1 1", "double: the speed must be 0 to 4, got '5'")]
    [TestCase("when playing do double bogus 0 0 1 1", "double: kind must be speed or vote, got 'bogus'")]
    [TestCase("when playing do visit x 1 2", "visit: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("when playing do visit 16 y 2", "visit: the map must be a map id or a $name, got 'y'")]
    [TestCase("when playing do visit 16 1 0", "visit: the count must be 1 or more, got '0'")]
    [TestCase("when playing do visit 16 1 q", "visit: the count must be 1 or more, got 'q'")]
    [TestCase("when tick == 840 do link-read pre_x", "link-read: the name must be letters, digits and hyphens, got 'pre_x'")]
    public void Parse_RefusesBadVisitVerbArguments(string step, string reason)
    {
        var act = () => PlanParser.Parse(Header + step + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [Test]
    public void LinkRead_IsATickOnlyVerb()
    {
        var plan = PlanParser.Parse(Header + "when tick == 840 do link-read pre\n");
        plan.Steps[0].Condition.Kind.Should().Be(ConditionKind.TickEquals);
        PlanVerbs.TickVerbs.Should().Contain("link-read");
        PlanVerbs.TickOnlyVerbs.Should().Contain("link-read");

        var act = () => PlanParser.Parse(Header + "when timer >= 840 do link-read pre\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == "link-read runs only at tick == N");
    }

    [Test]
    public void Mark_IsATickVerbAndRunsOnATimerToo()
    {
        PlanVerbs.TickVerbs.Should().Contain("mark");
        PlanVerbs.TickOnlyVerbs.Should().NotContain("mark");
        PlanParser.Parse(Header + "when timer >= 840 do mark x\n").Steps.Should().ContainSingle();
    }

    [TestCase("when playing do vote 4 16", "vote", 2)]
    [TestCase("when playing do vote 0 $bMap", "vote", 2)]
    [TestCase("when playing do end-link 16 2", "end-link", 2)]
    [TestCase("when timer >= 4500 do keep-link $bMap $aFaction", "keep-link", 2)]
    [TestCase("when playing do link-again 16 2", "link-again", 2)]
    [TestCase("when playing do force-normal 16", "force-normal", 1)]
    [TestCase("when playing do hostile-clear $aMap", "hostile-clear", 1)]
    [TestCase("when playing do set-relation 18 hostile", "set-relation", 2)]
    [TestCase("when playing do set-relation $bFaction neutral", "set-relation", 2)]
    [TestCase("when playing do remove-map 16", "remove-map", 1)]
    [TestCase("when playing do found-home 1234", "found-home", 1)]
    [TestCase("when playing do visit-limit 600", "visit-limit", 1)]
    [TestCase("when playing do visit-pods 1 16 2", "visit-pods", 3)]
    [TestCase("when playing do probe pre 16", "probe", 2)]
    public void Parse_AcceptsTheLinkActionVerbs(string step, string verb, int args)
    {
        var plan = PlanParser.Parse(Header + step + "\n");
        plan.Steps.Should().ContainSingle();
        plan.Steps[0].Verb.Should().Be(verb);
        plan.Steps[0].Args.Should().HaveCount(args);
    }

    [TestCase("when playing do set-relation 18 friendly", "set-relation: kind must be hostile or neutral, got 'friendly'")]
    [TestCase("when playing do vote 7 0", "vote: the vote is 0 to 4, got '7'")]
    [TestCase("when playing do vote x 0", "vote: the vote is 0 to 4, got 'x'")]
    [TestCase("when playing do vote 1 y", "vote: the map must be a map id or a $name, got 'y'")]
    [TestCase("when playing do end-link 16", "end-link takes 2 arguments, got 1")]
    [TestCase("when playing do force-normal", "force-normal takes 1 arguments, got 0")]
    [TestCase("when playing do visit-pods 1 16", "visit-pods takes 3 arguments, got 2")]
    [TestCase("when playing do visit-pods 1 16 0", "visit-pods: the count must be 1 or more, got '0'")]
    [TestCase("when playing do visit-limit x", "visit-limit: the ticks must be 1 or more, got 'x'")]
    [TestCase("when playing do found-home x", "found-home: the tile must be a tile id or a $name, got 'x'")]
    [TestCase("when playing do vote 5 0", "vote: the vote is 0 to 4, got '5'")]
    [TestCase("when playing do vote 1 2 3", "vote takes 2 arguments, got 3")]
    [TestCase("when playing do visit-limit 0", "visit-limit: the ticks must be 1 or more, got '0'")]
    [TestCase("when playing do end-link 16 x", "end-link: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("when playing do keep-link 16 x", "keep-link: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("when playing do link-again 16 x", "link-again: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("when playing do force-normal x", "force-normal: the map must be a map id or a $name, got 'x'")]
    [TestCase("when playing do hostile-clear x", "hostile-clear: the map must be a map id or a $name, got 'x'")]
    [TestCase("when playing do remove-map x", "remove-map: the map must be a map id or a $name, got 'x'")]
    [TestCase("when playing do set-relation 18", "set-relation takes 2 arguments, got 1")]
    [TestCase("when playing do set-relation 18 hostile x", "set-relation takes 2 arguments, got 3")]
    [TestCase("when playing do set-relation x hostile", "set-relation: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("when playing do probe pre_x 16", "probe: the name must be letters, digits and hyphens, got 'pre_x'")]
    public void Parse_RefusesBadLinkActionArguments(string step, string reason)
    {
        var act = () => PlanParser.Parse(Header + step + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [Test]
    public void VisitLimit_RunsOnAPlayingStep_NotATickStep()
    {
        var plan = PlanParser.Parse(Header + "when playing do visit-limit 600\n");
        plan.Steps[0].Condition.Kind.Should().Be(ConditionKind.Playing);
        PlanVerbs.TickVerbs.Should().NotContain("visit-limit");
        var act = () => PlanParser.Parse(Header + "when tick == 240 do visit-limit 600\n");
        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "visit-limit cannot run at tick == N");
    }
}
