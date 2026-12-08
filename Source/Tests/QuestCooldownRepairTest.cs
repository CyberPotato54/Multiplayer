using System.Text.RegularExpressions;
using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// Stage 3 T5 (v0.1.3 quests for a colony): step 4 of the old world repair gives every real colony the shared rare quest cooldown the
/// old gate still showed. The rule is the pure Inherit of T1; the step is compiled from the client file next to stand-ins and driven.
/// </summary>
[TestFixture]
public class QuestCooldownRepairTest
{
    private const string File = "Patches/QuestCooldownRepair.cs";
    private const int Now = 10_000_000;
    private const int Day = 60000;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        QuestCooldownStubs.All + "\n" + CommonText.Of("Multifaction/ClockRepairRule.cs"),
        ("Patches/ColonyClockRepair.cs", ["RepairContext"]), (File, ["QuestCooldownRepair"]));

    private static object Context(AnomalyStubCode code, int[] colonies) =>
        Activator.CreateInstance(code.Type("RepairContext"), Now, colonies.ToList(), code.Get<object>("ColonyStamps", "Table"))!;

    private static void Run(AnomalyStubCode code, params int[] colonies) =>
        code.Call("QuestCooldownRepair", "Run", Context(code, colonies));

    private static void AddQuest(AnomalyStubCode code, object root, int appearance, int id)
    {
        var quest = QuestCooldownStubs.Quest(code, root, 16, id);
        QuestCooldownStubs.SetField(quest, "appearanceTick", appearance);
        var manager = code.Get<object>("Find", "QuestManager");
        ((System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!).Add(quest);
    }

    private static void FiredWorld(AnomalyStubCode code, string defName, float days, int tick, string worker = "IncidentWorker_GiveQuest")
    {
        var def = QuestCooldownStubs.New(code, "IncidentDef");
        QuestCooldownStubs.SetField(def, "defName", defName);
        QuestCooldownStubs.SetField(def, "minRefireDays", days);
        QuestCooldownStubs.SetField(def, "Worker", QuestCooldownStubs.New(code, worker));
        ((System.Collections.IList)def.GetType().GetField("targetTags")!.GetValue(def)!).Add(code.Get<object>("IncidentTargetTagDefOf", "World"));
        code.Call("StubDefs", "Add", def);
        var story = code.Get<object>("Find", "World").GetType().GetField("story")!.GetValue(code.Get<object>("Find", "World"))!;
        ((System.Collections.IDictionary)story.GetType().GetField("lastFireTicks")!.GetValue(story)!)[def] = tick;
    }

    private static AnomalyStubCode TwoColonies()
    {
        var code = Code();
        QuestCooldownStubs.Faction(code, 16);
        QuestCooldownStubs.Faction(code, 18);
        return code;
    }

    [Test]
    public void AQuestStillInsideItsDays_GivesBothColoniesItsTick()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), 9_000_000, 1);

        Run(code, 16, 18);

        var table = QuestCooldownStubs.Table(code);
        table.Get(16, "quest:SanguophageShip").Should().Be(9_000_000);
        table.Get(18, "quest:SanguophageShip").Should().Be(9_000_000);
        table.Count.Should().Be(2);
    }

    [Test]
    public void AQuestOutsideItsDays_GivesNoRow()
    {
        var code = TwoColonies();
        // 30 days are 1,800,000 ticks; a quest at 1,000,000 is 9,000,000 ticks old.
        AddQuest(code, QuestCooldownStubs.Root(code, "OrbitalFugitive", 30f), 1_000_000, 1);

        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Count.Should().Be(0);
    }

    [Test]
    public void TwoQuestsOfARoot_TheLargerTickIsUsed()
    {
        var code = TwoColonies();
        var root = QuestCooldownStubs.Root(code, "SanguophageShip", 200f);
        AddQuest(code, root, 8_000_000, 1);
        AddQuest(code, root, 9_500_000, 2);
        AddQuest(code, root, 7_000_000, 3);

        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Get(16, "quest:SanguophageShip").Should().Be(9_500_000);
    }

    [Test]
    public void ATickAheadOfTheWorld_IsCappedAtTheWorldClock()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SurveySite", 30f), 10_500_000, 1);

        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Get(18, "quest:SurveySite").Should().Be(Now);
    }

    [Test]
    public void AnExistingRow_IsNotOverwritten_WhileTheOtherColonyGetsTheInheritedOne()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), 9_000_000, 1);
        QuestCooldownStubs.Table(code).Set(16, "quest:SanguophageShip", 9_900_000);

        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Get(16, "quest:SanguophageShip").Should().Be(9_900_000);
        QuestCooldownStubs.Table(code).Get(18, "quest:SanguophageShip").Should().Be(9_000_000);
    }

    [Test]
    public void TheDistressCallsLastFireTick_GivesBothColoniesTheIncidentRow()
    {
        var code = TwoColonies();
        FiredWorld(code, "GiveQuest_DistressCall", 45f, 9_900_000);

        Run(code, 16, 18);

        var table = QuestCooldownStubs.Table(code);
        table.Get(16, "incident:GiveQuest_DistressCall").Should().Be(9_900_000);
        table.Get(18, "incident:GiveQuest_DistressCall").Should().Be(9_900_000);
    }

    [Test]
    public void ARootWithoutACooldown_ANonRandomRoot_AndANonQuestIncident_GiveNothing()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "Plain", 0f), 9_900_000, 1);
        var dead = QuestCooldownStubs.Root(code, "MysteriousCargoCube", 240f);
        QuestCooldownStubs.SetField(dead, "rootSelectionWeight", 0f);
        AddQuest(code, dead, 9_900_000, 2);
        FiredWorld(code, "Eclipse", 15f, 9_900_000, worker: "IncidentWorker_MakeGameCondition");

        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Count.Should().Be(0);
    }

    [Test]
    public void AnIncidentThatThrows_IsSkippedWithOneError_AndTheOtherRowsAreStillWritten()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), 9_000_000, 1);
        for (var i = 0; i < 2; i++)
        {
            var def = QuestCooldownStubs.New(code, "IncidentDef");
            QuestCooldownStubs.SetField(def, "defName", "Modded" + i);
            QuestCooldownStubs.SetField(def, "minRefireDays", 10f);
            var tags = def.GetType().GetField("targetTags")!.GetValue(def)!;
            tags.GetType().GetField("throws")!.SetValue(tags, true);
            code.Call("StubDefs", "Add", def);
        }

        FiredWorld(code, "GiveQuest_DistressCall", 45f, 9_900_000);

        Run(code, 16, 18);

        var table = QuestCooldownStubs.Table(code);
        table.Get(16, "quest:SanguophageShip").Should().Be(9_000_000);
        table.Get(18, "incident:GiveQuest_DistressCall").Should().Be(9_900_000);
        table.Count.Should().Be(4);
        code.Get<List<string>>("Log", "errors").Should().HaveCount(1).And.OnlyContain(e => e.Contains("quest cooldown repair"));
    }

    [Test]
    public void RunningTheStepTwice_LeavesTheTableEqual()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), 9_000_000, 1);
        FiredWorld(code, "GiveQuest_DistressCall", 45f, 9_900_000);

        Run(code, 16, 18);
        var first = QuestCooldownStubs.Table(code).Count;
        Run(code, 16, 18);

        QuestCooldownStubs.Table(code).Count.Should().Be(first).And.Be(4);
        QuestCooldownStubs.Table(code).Get(16, "quest:SanguophageShip").Should().Be(9_000_000);
    }

    [Test]
    public void WithoutMultifaction_OrWithoutAClient_NothingIsWritten()
    {
        var code = TwoColonies();
        AddQuest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), 9_000_000, 1);

        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("multifaction")!.SetValue(comp, false);
        Run(code, 16, 18);
        QuestCooldownStubs.Table(code).Count.Should().Be(0);

        comp.GetType().GetField("multifaction")!.SetValue(comp, true);
        code.Set("Multiplayer", "Client", null);
        Run(code, 16, 18);
        QuestCooldownStubs.Table(code).Count.Should().Be(0);
    }

    [Test]
    public void TheStepReadsOnlyTheSavedRootTheTickAndTheLastFireTicks()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text = Regex.Replace(Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\r\n]*", "");
        foreach (var token in new[]
                 {
                     ".parts", "PartsListForReading", "MapParent", "TryGetCachedQuestMap", "QuestOwners", "Rand.", "TicksGame",
                     "Find.CurrentMap", "Faction.OfPlayer", "DateTime",
                 })
            text.Should().NotContain(token);
        text.Should().Contain(".root").And.Contain(".appearanceTick").And.Contain("lastFireTicks");
    }

    [Test]
    public void TheStepList_HoldsTheNewLineWithTheHighestVersion()
    {
        var source = Regex.Replace(System.IO.File.ReadAllText(ClientSource.File("Patches/ColonyClockRepair.cs")), @"//[^\r\n]*", "");
        var text = Regex.Replace(source, @"\s+", "");
        var versions = Regex.Matches(text, @"\((\d+),(\w+)\.Run\)").Select(m => (Since: int.Parse(m.Groups[1].Value), Name: m.Groups[2].Value)).ToList();

        versions.Last().Name.Should().Be("QuestCooldownRepair");
        versions.Last().Since.Should().BeGreaterThan(versions.SkipLast(1).Max(v => v.Since));
        versions.Select(v => v.Since).Should().OnlyHaveUniqueItems();
    }
}
