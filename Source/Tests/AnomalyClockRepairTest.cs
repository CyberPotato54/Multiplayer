using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-9, A5 (v0.1.3 DLC clocks): step 1 of the old world repair brings the monolith's stamps of a world saved by 0.1.2 onto the world
/// clock. The rule is pure; the step is compiled from the client file next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class AnomalyClockRepairTest
{
    private const string File = "Patches/AnomalyClockRepair.cs";
    private const int Year = 3_600_000;

    // ---- the rule ----

    [TestCase(-99999, 70000, -99999)]
    [TestCase(70000 + 90000, 70000, 70000 + 90000)]
    [TestCase(70000 + 90001, 70000, 70000 + 90000)]
    [TestCase(70000 + Year, 70000, 70000 + 90000)]
    [TestCase(50, 70000, 50)]
    public void TheLevelIncident_ComesAtMost36HoursFromNow(int stamp, int now, int expected) =>
        MonolithRepairRule.LevelIncident(stamp, now).Should().Be(expected);

    [TestCase(-99999, 70000, -99999)]
    [TestCase(70300, 70000, 70300)]
    [TestCase(70000 + Year, 70000, 70300)]
    public void TheGrayPall_ComesAtMost300TicksFromNow(int stamp, int now, int expected) =>
        MonolithRepairRule.GrayPall(stamp, now).Should().Be(expected);

    [TestCase(70000 + 525000, 70000, 70000 + 525000)]
    [TestCase(70000 + Year, 70000, 70000 + 525000)]
    [TestCase(0, 70000, 0)]
    public void TheHarbingerCheck_IsAtMost525000TicksFromNow(int stamp, int now, int expected) =>
        MonolithRepairRule.HarbingerCheck(stamp, now).Should().Be(expected);

    [TestCase(69999, 70000, 69999)]
    [TestCase(70000, 70000, 70000)]
    [TestCase(70000 + Year, 70000, 70000)]
    [TestCase(-99999, 70000, -99999)]
    public void TheLastLevelChange_IsNeverInTheFuture(int stamp, int now, int expected) =>
        MonolithRepairRule.LastLevelChange(stamp, now).Should().Be(expected);

    [TestCase(-1800000, 100, null)]
    [TestCase(0, 100, null)]
    [TestCase(5000, 100000, 5000)]
    [TestCase(5000 + Year, 100000, 100000)]
    [TestCase(5000, 5000 + 1800000, null)]
    [TestCase(5000, 5000 + 1799999, 5000)]
    public void TheBiosignature_IsClampedToNow_AndNothingIsInheritedWhenUnsetOrOver(int stamp, int now, int? expected) =>
        MonolithRepairRule.Biosignature(stamp, now).Should().Be(expected);

    // ---- the step, driven on stand-ins ----

    private const string Stubs = """
        public class GameComponent_Anomaly
        {
            public int fireLevelIncidentTick = -99999;
            public int fireGrayPallTick = -99999;
            public int nextHarbingerTreeCheckTick = 0;
            public int lastLevelChangeTick = -99999;
            public int newestMetalhorrorBiosignatureTick = -1800000;
        }
        public static class Find { public static GameComponent_Anomaly Anomaly = new GameComponent_Anomaly(); }
        public static class MetalhorrorCooldownColony { public static bool TargetsPresent = true; }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/ClockRepairRule.cs",
            "Multifaction/MetalhorrorCooldown.cs", "Multifaction/MonolithRepairRule.cs"),
        ("Patches/ColonyClockRepair.cs", ["RepairContext"]), (File, ["AnomalyClockRepair"]));

    private static object Table(AnomalyStubCode code) => Activator.CreateInstance(code.Type("ColonyStampTable"))!;

    private static object Context(AnomalyStubCode code, int now, int[] colonies, object table) =>
        Activator.CreateInstance(code.Type("RepairContext"), now, colonies.ToList(), table)!;

    private static void SetField(AnomalyStubCode code, string field, int value)
    {
        var anomaly = code.Get<object>("Find", "Anomaly");
        anomaly.GetType().GetField(field)!.SetValue(anomaly, value);
    }

    private static int GetField(AnomalyStubCode code, string field)
    {
        var anomaly = code.Get<object>("Find", "Anomaly");
        return (int)anomaly.GetType().GetField(field)!.GetValue(anomaly)!;
    }

    private static void Run(AnomalyStubCode code, object context) => code.Call("AnomalyClockRepair", "Run", context);

    [Test]
    public void AStampAheadOfTheWorldByAYear_IsClampedToTheLongestItsRuleAllows()
    {
        var code = Code();
        var now = 70000;
        SetField(code, "fireLevelIncidentTick", now + Year);
        SetField(code, "fireGrayPallTick", now + Year);
        SetField(code, "nextHarbingerTreeCheckTick", now + Year);
        SetField(code, "lastLevelChangeTick", now + Year);

        Run(code, Context(code, now, [3], Table(code)));

        GetField(code, "fireLevelIncidentTick").Should().Be(now + 90000);
        GetField(code, "fireGrayPallTick").Should().Be(now + 300);
        GetField(code, "nextHarbingerTreeCheckTick").Should().Be(now + 525000);
        GetField(code, "lastLevelChangeTick").Should().Be(now);
    }

    [Test]
    public void AStampWithinItsLimit_AndAnUnsetOne_Stay()
    {
        var code = Code();
        var now = 70000;
        SetField(code, "fireLevelIncidentTick", now + 30000);
        SetField(code, "fireGrayPallTick", -99999);
        SetField(code, "nextHarbingerTreeCheckTick", now - 1000);
        SetField(code, "lastLevelChangeTick", now - 5000);

        Run(code, Context(code, now, [3], Table(code)));

        GetField(code, "fireLevelIncidentTick").Should().Be(now + 30000);
        GetField(code, "fireGrayPallTick").Should().Be(-99999);
        GetField(code, "nextHarbingerTreeCheckTick").Should().Be(now - 1000);
        GetField(code, "lastLevelChangeTick").Should().Be(now - 5000);
    }

    [Test]
    public void TheBiosignatureStamp_GoesToEveryRealColony_ClampedToNow_AndTheGamesFieldIsReset()
    {
        var code = Code();
        var table = Table(code);
        SetField(code, "newestMetalhorrorBiosignatureTick", 100000 + Year);

        Run(code, Context(code, 100000, [3, 5, 9], table));

        var view = new StubTable(table);
        foreach (var colony in new[] { 3, 5, 9 })
            view.Get(colony, ColonyStampKeys.AnomalyBiosignature).Should().Be(100000);
        view.Get(4, ColonyStampKeys.AnomalyBiosignature).Should().BeNull();
        view.Count.Should().Be(3);
        GetField(code, "newestMetalhorrorBiosignatureTick").Should().Be(MetalhorrorCooldown.Unset);
    }

    [Test]
    public void WhileTheBiosignaturePatchesAreOff_TheRowsAreFilled_ButTheGamesFieldKeepsItsValue()
    {
        var code = Code();
        code.Set("MetalhorrorCooldownColony", "TargetsPresent", false);
        var table = Table(code);
        SetField(code, "newestMetalhorrorBiosignatureTick", 60000);

        Run(code, Context(code, 100000, [3, 5], table));

        new StubTable(table).Get(5, ColonyStampKeys.AnomalyBiosignature).Should().Be(60000);
        GetField(code, "newestMetalhorrorBiosignatureTick").Should().Be(60000, "the game's own readers still need it");
    }

    [Test]
    public void ABiosignatureStampStillInItsWait_KeepsItsValue_ForEveryColony()
    {
        var code = Code();
        var table = Table(code);
        SetField(code, "newestMetalhorrorBiosignatureTick", 60000);

        Run(code, Context(code, 100000, [3, 5], table));

        new StubTable(table).Get(5, ColonyStampKeys.AnomalyBiosignature).Should().Be(60000);
    }

    [Test]
    public void ABrandNewWorld_ChangesNothing_AndFillsNoRow()
    {
        var code = Code();
        var table = Table(code);
        // the stamps a new world holds: the level timers unset, the harbinger check a few hours ahead, the implant stamp unset
        SetField(code, "nextHarbingerTreeCheckTick", 1000 + 30000);
        SetField(code, "lastLevelChangeTick", 1000);

        Run(code, Context(code, 1000, [3], table));

        GetField(code, "fireLevelIncidentTick").Should().Be(-99999);
        GetField(code, "fireGrayPallTick").Should().Be(-99999);
        GetField(code, "nextHarbingerTreeCheckTick").Should().Be(31000);
        GetField(code, "lastLevelChangeTick").Should().Be(1000);
        GetField(code, "newestMetalhorrorBiosignatureTick").Should().Be(MetalhorrorCooldown.Unset);
        new StubTable(table).Count.Should().Be(0);
    }

    [Test]
    public void ARunTwice_GivesTheResultOfOne()
    {
        var code = Code();
        var table = Table(code);
        SetField(code, "fireLevelIncidentTick", 70000 + Year);
        SetField(code, "newestMetalhorrorBiosignatureTick", 60000);
        var context = Context(code, 70000, [3], table);

        Run(code, context);
        var once = (GetField(code, "fireLevelIncidentTick"), new StubTable(table).Count);
        Run(code, context);

        ((GetField(code, "fireLevelIncidentTick"), new StubTable(table).Count)).Should().Be(once);
    }

    // ---- wiring ----

    [Test]
    public void TheStep_IsInTheStepList_AtVersionOne_AndAMarkerAtOneRunsNothing()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File("Patches/ColonyClockRepair.cs")).Where(c => !char.IsWhiteSpace(c)));
        text.Should().Contain("(1,AnomalyClockRepair.Run)");

        var ran = 0;
        ClockRepairRule.Run(1, [1], _ => { }, _ => ran++).Should().Be(0);
        ran.Should().Be(0);
    }

    [Test]
    public void TheStep_ReadsOnlyTheComponentAndTheContext()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));
        text.Should().NotContain("Faction.OfPlayer").And.NotContain("RealPlayerFaction").And.NotContain("Rand.")
            .And.NotContain("TicksGame").And.NotContain("Find.CurrentMap");
        text.Should().Contain("context.WorldNow");
    }
}
