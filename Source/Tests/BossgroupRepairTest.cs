using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// BIO-1, B3 (v0.1.3 DLC clocks): step 3 of the old world repair gives every real colony the game's old shared summon stamp (clamped to now)
/// and wave tiers, and resets the game's fields. The rule is pure; the step is compiled from the client file next to stand-ins.
/// </summary>
[TestFixture]
public class BossgroupRepairTest
{
    private const string File = "Patches/BossgroupRepair.cs";
    private const int Year = 3_600_000;

    [TestCase(BossgroupRule.Unset, 100000, null)]
    [TestCase(0, 100000, null)]
    [TestCase(90000, 100000, 90000)]
    [TestCase(100000 + Year, 100000, 100000)]
    [TestCase(1, 100000, 1)]
    public void InheritStamp_IsTheStampClampedToNow_AndNothingWhenNeverCalled(int last, int now, int? expected) =>
        BossgroupRule.InheritStamp(last, now).Should().Be(expected);

    private const string Stubs = """
        public class BossgroupDef { public string defName; }
        public class GameComponent_Bossgroup
        {
            public int lastBossgroupCalled = -9999999;
            public Dictionary<BossgroupDef, int> timesCalledBossgroups = new Dictionary<BossgroupDef, int>();
        }
        public static class Find { public static GameComponent_Bossgroup BossgroupManager = new GameComponent_Bossgroup(); }
        public static class BossgroupColony { public static bool PatchesApplied = true; }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/ClockRepairRule.cs", "Multifaction/BossgroupRule.cs"),
        ("Patches/ColonyClockRepair.cs", ["RepairContext"]), (File, ["BossgroupRepair"]));

    private static object NewTable(AnomalyStubCode code) => Activator.CreateInstance(code.Type("ColonyStampTable"))!;

    private static object Manager(AnomalyStubCode code) => code.Get<object>("Find", "BossgroupManager");

    private static void Times(AnomalyStubCode code, string name, int count)
    {
        var def = Activator.CreateInstance(code.Type("BossgroupDef"))!;
        code.Type("BossgroupDef").GetField("defName")!.SetValue(def, name);
        ((System.Collections.IDictionary)Manager(code).GetType().GetField("timesCalledBossgroups")!.GetValue(Manager(code))!)[def] = count;
    }

    private static void Stamp(AnomalyStubCode code, int value) => Manager(code).GetType().GetField("lastBossgroupCalled")!.SetValue(Manager(code), value);

    private static int Stamp(AnomalyStubCode code) => (int)Manager(code).GetType().GetField("lastBossgroupCalled")!.GetValue(Manager(code))!;

    private static int Entries(AnomalyStubCode code) =>
        ((System.Collections.IDictionary)Manager(code).GetType().GetField("timesCalledBossgroups")!.GetValue(Manager(code))!).Count;

    private static void Run(AnomalyStubCode code, int now, int[] colonies, object table) =>
        code.Call("BossgroupRepair", "Run", Activator.CreateInstance(code.Type("RepairContext"), now, colonies.ToList(), table));

    [Test]
    public void TwoColonies_EachGetTheOldCount_AndAClampedStamp_AndTheGamesFieldsAreReset()
    {
        var code = Code();
        var table = NewTable(code);
        Stamp(code, 100000 + Year);
        Times(code, "Diabolus", 2);
        Times(code, "Warqueen", 1);

        Run(code, 100000, [3, 5], table);

        var view = new StubTable(table);
        foreach (var colony in new[] { 3, 5 })
        {
            view.Get(colony, "boss:called").Should().Be(100000, "clamped to now, so the wait left is at most two days");
            view.Get(colony, "boss:times:Diabolus").Should().Be(2);
            view.Get(colony, "boss:times:Warqueen").Should().Be(1);
        }

        view.Count.Should().Be(6);
        Stamp(code).Should().Be(BossgroupRule.Unset);
        Entries(code).Should().Be(0);
    }

    [Test]
    public void WhileTheRuleIsOff_TheRowsAreFilled_ButTheGamesFieldsKeepTheirValues()
    {
        // A game update broke one reader, so the readers that applied read the game's own stamp and count: they must still find 0.1.2's values.
        var code = Code();
        code.Set("BossgroupColony", "PatchesApplied", false);
        var table = NewTable(code);
        Stamp(code, 60000);
        Times(code, "Diabolus", 2);

        Run(code, 100000, [3], table);

        var view = new StubTable(table);
        view.Get(3, "boss:called").Should().Be(60000);
        view.Get(3, "boss:times:Diabolus").Should().Be(2);
        Stamp(code).Should().Be(60000);
        Entries(code).Should().Be(1);
    }

    [Test]
    public void AStampThatIsStillRunning_KeepsItsValue()
    {
        var code = Code();
        var table = NewTable(code);
        Stamp(code, 60000);

        Run(code, 100000, [3], table);

        new StubTable(table).Get(3, "boss:called").Should().Be(60000);
    }

    [Test]
    public void AnUnsetStamp_AndAZeroCount_CopyNothing()
    {
        var code = Code();
        var table = NewTable(code);
        Times(code, "Diabolus", 0);

        Run(code, 100000, [3, 5], table);

        new StubTable(table).Count.Should().Be(0);
        Stamp(code).Should().Be(BossgroupRule.Unset);
        Entries(code).Should().Be(0, "the zero entry the game's getter added is dropped");
    }

    [Test]
    public void ABrandNewWorld_CopiesNothing()
    {
        var code = Code();
        var table = NewTable(code);

        Run(code, 1000, [3], table);

        new StubTable(table).Count.Should().Be(0);
    }

    [Test]
    public void ARunTwice_GivesTheResultOfOne()
    {
        var code = Code();
        var table = NewTable(code);
        Stamp(code, 60000);
        Times(code, "Diabolus", 1);

        Run(code, 100000, [3], table);
        Run(code, 100000, [3], table);

        new StubTable(table).Count.Should().Be(2);
    }

    [Test]
    public void TheStep_IsInTheStepListAtVersionThree_AndResetsTheFieldsDirectly()
    {
        var steps = string.Concat(System.IO.File.ReadAllText(ClientSource.File("Patches/ColonyClockRepair.cs")).Where(c => !char.IsWhiteSpace(c)));
        steps.Should().Contain("(2,PsychicCooldownRepair.Run),(3,BossgroupRepair.Run)");

        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));
        text.Should().Contain("manager.timesCalledBossgroups.Clear()");
        text.Should().NotContain("ResetProgress(").And.NotContain("Faction.OfPlayer").And.NotContain("TicksGame");
    }
}
