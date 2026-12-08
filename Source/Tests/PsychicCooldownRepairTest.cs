using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-10, P2 (v0.1.3 DLC clocks): step 2 of the old world repair copies the shared psychic ritual cooldowns of a world saved by 0.1.2 to
/// every real colony, clamped to each ritual's length, and empties the game's dictionary. The rule is pure; the step is compiled from the
/// client file next to stand-ins.
/// </summary>
[TestFixture]
public class PsychicCooldownRepairTest
{
    private const string File = "Patches/PsychicCooldownRepair.cs";
    private const int Year = 3_600_000;

    [TestCase(70000 + 1000, 70000, 240, 71000)]
    [TestCase(70000 + Year, 70000, 240, 70000 + 600000)]
    [TestCase(70000, 70000, 240, null)]
    [TestCase(500, 70000, 240, null)]
    [TestCase(70000 + 600000, 70000, 240, 70000 + 600000)]
    public void Inherit_ClampsToTheRitualsLength_AndSkipsAnEntryThatWasDue(int value, int now, int hours, int? expected) =>
        PsychicCooldownRule.Inherit(value, now, hours).Should().Be(expected);

    private const string Stubs = """
        public class PsychicRitualDef { public string defName; public int cooldownHours; }
        public class GameComponent_PsychicRitualManager { public Dictionary<PsychicRitualDef, int> ritualCooldowns = new Dictionary<PsychicRitualDef, int>(); }
        public static class Find { public static GameComponent_PsychicRitualManager PsychicRitualManager = new GameComponent_PsychicRitualManager(); }
        public static class PsychicCooldownColony { public static bool TargetsPresent = true; }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/ClockRepairRule.cs", "Multifaction/PsychicCooldownRule.cs"),
        ("Patches/ColonyClockRepair.cs", ["RepairContext"]), (File, ["PsychicCooldownRepair"]));

    private static object NewTable(AnomalyStubCode code) => Activator.CreateInstance(code.Type("ColonyStampTable"))!;

    private static void Cooldown(AnomalyStubCode code, string name, int hours, int value)
    {
        var def = Activator.CreateInstance(code.Type("PsychicRitualDef"))!;
        code.Type("PsychicRitualDef").GetField("defName")!.SetValue(def, name);
        code.Type("PsychicRitualDef").GetField("cooldownHours")!.SetValue(def, hours);
        var manager = code.Get<object>("Find", "PsychicRitualManager");
        ((System.Collections.IDictionary)manager.GetType().GetField("ritualCooldowns")!.GetValue(manager)!)[def] = value;
    }

    private static int Remaining(AnomalyStubCode code)
    {
        var manager = code.Get<object>("Find", "PsychicRitualManager");
        return ((System.Collections.IDictionary)manager.GetType().GetField("ritualCooldowns")!.GetValue(manager)!).Count;
    }

    private static void Run(AnomalyStubCode code, int now, int[] colonies, object table) =>
        code.Call("PsychicCooldownRepair", "Run", Activator.CreateInstance(code.Type("RepairContext"), now, colonies.ToList(), table));

    [Test]
    public void EachEntryIsCopiedToTwoColonies_ClampedToTheDefsLength_AndTheDictionaryIsEmpty()
    {
        var code = Code();
        var table = NewTable(code);
        Cooldown(code, "SummonAnimals", 240, 100000 + Year);
        Cooldown(code, "Chronophagy", 120, 100000 + 1000);

        Run(code, 100000, [3, 5], table);

        var view = new StubTable(table);
        foreach (var colony in new[] { 3, 5 })
        {
            view.Get(colony, "psychic:SummonAnimals").Should().Be(100000 + 240 * 2500, "clamped to the ritual's own length");
            view.Get(colony, "psychic:Chronophagy").Should().Be(101000, "still running, kept as it was");
        }

        view.Count.Should().Be(4);
        Remaining(code).Should().Be(0, "the game's dictionary is emptied");
    }

    [Test]
    public void WhileThePatchesAreOff_TheRowsAreFilled_ButTheGamesDictionaryKeepsItsEntries()
    {
        var code = Code();
        code.Set("PsychicCooldownColony", "TargetsPresent", false);
        var table = NewTable(code);
        Cooldown(code, "SummonAnimals", 240, 100000 + 5000);

        Run(code, 100000, [3], table);

        new StubTable(table).Get(3, "psychic:SummonAnimals").Should().Be(105000);
        Remaining(code).Should().Be(1, "the game's own readers still see the cooldown");
    }

    [Test]
    public void AnEntryThatWasDueAtTheLoad_IsNotCopied()
    {
        var code = Code();
        var table = NewTable(code);
        Cooldown(code, "SummonAnimals", 240, 99999);

        Run(code, 100000, [3], table);

        new StubTable(table).Count.Should().Be(0);
        Remaining(code).Should().Be(0);
    }

    [Test]
    public void ABrandNewWorld_CopiesNothing()
    {
        var code = Code();
        var table = NewTable(code);

        Run(code, 100000, [3], table);

        new StubTable(table).Count.Should().Be(0);
    }

    [Test]
    public void ARunTwice_GivesTheResultOfOne()
    {
        var code = Code();
        var table = NewTable(code);
        Cooldown(code, "SummonAnimals", 240, 100000 + 5000);

        Run(code, 100000, [3], table);
        Run(code, 100000, [3], table);

        new StubTable(table).Count.Should().Be(1);
    }

    [Test]
    public void TheStep_IsInTheStepListAtVersionTwo_AfterTheAnomalyStep_AndWritesNoVanillaClearThroughTheSyncedMethod()
    {
        var steps = string.Concat(System.IO.File.ReadAllText(ClientSource.File("Patches/ColonyClockRepair.cs")).Where(c => !char.IsWhiteSpace(c)));
        steps.Should().Contain("(1,AnomalyClockRepair.Run),(2,PsychicCooldownRepair.Run)");

        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));
        text.Should().Contain("manager.ritualCooldowns.Clear()");
        text.Should().NotContain("ClearAllCooldowns(").And.NotContain("Faction.OfPlayer").And.NotContain("TicksGame");
    }
}
