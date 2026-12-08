using System.Reflection;
using FluentAssertions;
using HarmonyLib;

namespace Tests;

/// <summary>
/// Stage 3 T4 (v0.1.3 quests for a colony): the epic quest gate of a colony. The transpiler on the iterator of
/// StorytellerComp_RandomEpicQuest.MakeIntervalIncidents and the helper it calls are compiled from the client file next to
/// stand-ins with the shape of the game's iterator (the one list read before the loop, checked against the decompile of game
/// 1.6.4871) and applied to its MoveNext by Harmony.
/// </summary>
[TestFixture]
public class EpicQuestGateTest
{
    private const string File = "Factions/EpicQuestGate.cs";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // The vanilla iterator, with the same shape: one list read, the loop's own state test, the base comp's incidents at the end.
    private const string Game = """
        public class StorytellerComp_RandomEpicQuest
        {
            public IEnumerable<string> MakeIntervalIncidents(object target)
            {
                List<Quest> questsListForReading = Find.QuestManager.QuestsListForReading;
                int num = 0;
                while (true)
                {
                    if (num < questsListForReading.Count)
                    {
                        if (!questsListForReading[num].root.IsEpic || (questsListForReading[num].State != QuestState.NotYetAccepted && questsListForReading[num].State != QuestState.Ongoing))
                        {
                            num++;
                            continue;
                        }
                        break;
                    }
                    yield return "fire";
                    break;
                }
            }
        }
        public class TwoReadsComp
        {
            public IEnumerable<string> MakeIntervalIncidents(object target)
            {
                int a = Find.QuestManager.QuestsListForReading.Count;
                int b = Find.QuestManager.QuestsListForReading.Count;
                yield return "x" + a + b;
            }
        }
        public class NoReadComp { public IEnumerable<string> MakeIntervalIncidents(object target) { yield return "x"; } }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(QuestCooldownStubs.All + "\n" + Game,
        ("Patches/ColonyQuestView.cs", ["ColonyQuestView"]), (File, ["EpicQuestGate", "EpicQuestGateScope"]));

    private static void Patch(AnomalyStubCode code, string comp = "StorytellerComp_RandomEpicQuest")
    {
        var harmony = new Harmony("tests.epic-gate." + Guid.NewGuid().ToString("N"));
        var iterator = code.Type(comp).GetMethod("MakeIntervalIncidents")!;
        harmony.Patch(AccessTools.EnumeratorMoveNext(iterator),
            transpiler: new HarmonyMethod(code.Type("EpicQuestGateScope").GetMethod("Transpiler", Any)!));
    }

    private static object Epic(AnomalyStubCode code, int owner, int id, string state = "Ongoing", bool epic = true)
    {
        var root = QuestCooldownStubs.New(code, "QuestScriptDef");
        QuestCooldownStubs.SetField(root, "defName", epic ? "RelicHunt" : "Other");
        QuestCooldownStubs.SetField(root, "epic", epic);
        var quest = QuestCooldownStubs.Quest(code, root, owner, id);
        QuestCooldownStubs.SetField(quest, "State", Enum.Parse(code.Type("QuestState"), state));
        return quest;
    }

    private static void Manager(AnomalyStubCode code, params object[] quests)
    {
        var manager = code.Get<object>("Find", "QuestManager");
        var items = (System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!;
        foreach (var quest in quests) items.Add(quest);
    }

    private static object Scene(AnomalyStubCode code, out object a, out object b)
    {
        a = QuestCooldownStubs.Faction(code, 16);
        b = QuestCooldownStubs.Faction(code, 18);
        Manager(code,
            Epic(code, 16, 1), Epic(code, 18, 2), Epic(code, 16, 3, epic: false), Epic(code, -1, 4));
        return code.Get<object>("Find", "QuestManager");
    }

    private static List<object> Open(AnomalyStubCode code, object manager) =>
        ((System.Collections.IEnumerable)code.Call("EpicQuestGate", "OpenEpicQuests", manager)!).Cast<object>().ToList();

    private static int Id(object quest) => (int)quest.GetType().GetField("id")!.GetValue(quest)!;

    [Test]
    public void ForEachColony_OnlyItsOwnEpicQuestsAreReturned()
    {
        var code = Code();
        var manager = Scene(code, out var a, out var b);

        QuestCooldownStubs.InForce(code, a);
        Open(code, manager).Select(Id).Should().Equal(1);
        QuestCooldownStubs.InForce(code, b);
        Open(code, manager).Select(Id).Should().Equal(2);
    }

    [Test]
    public void WithoutMultifaction_OrWithTheSpectatorInForce_TheManagersOwnListComesBack()
    {
        var code = Code();
        var manager = Scene(code, out var a, out _);
        var own = (System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!;

        QuestCooldownStubs.InForce(code, QuestCooldownStubs.Faction(code, 99, real: false));
        ReferenceEquals(code.Call("EpicQuestGate", "OpenEpicQuests", manager), own).Should().BeTrue("the spectator is no colony");

        QuestCooldownStubs.InForce(code, a);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("multifaction")!.SetValue(comp, false);
        ReferenceEquals(code.Call("EpicQuestGate", "OpenEpicQuests", manager), own).Should().BeTrue();

        comp.GetType().GetField("multifaction")!.SetValue(comp, true);
        code.Set("Multiplayer", "Client", null);
        ReferenceEquals(code.Call("EpicQuestGate", "OpenEpicQuests", manager), own).Should().BeTrue("no client");
    }

    [Test]
    public void AnEndedEpicQuestOfTheColony_IsReturned_TheCompKeepsItsOwnStateTest()
    {
        var code = Code();
        var a = QuestCooldownStubs.Faction(code, 16);
        Manager(code, Epic(code, 16, 7, state: "EndedSuccess"));
        QuestCooldownStubs.InForce(code, a);

        Open(code, code.Get<object>("Find", "QuestManager")).Select(Id).Should().Equal(7);
    }

    [Test]
    public void ColonyOf_IsReadOnlyForEpicQuests_AndTheTelemetryCountsWhatTheColonyWasShown()
    {
        var code = Code();
        var manager = Scene(code, out var a, out _);
        code.Set("QuestOwners", "colonyCalls", 0);
        QuestCooldownStubs.InForce(code, a);

        Open(code, manager);

        code.Get<int>("QuestOwners", "colonyCalls").Should().Be(3, "three quests have an epic root, the fourth quest is not looked up");
        code.Get<Dictionary<int, int>>("EpicQuestGate", "Shown")[16].Should().Be(1);
    }

    // ---- the transpiler ----

    private static List<string> Scan(AnomalyStubCode code, object colony)
    {
        QuestCooldownStubs.InForce(code, colony);
        var comp = QuestCooldownStubs.New(code, "StorytellerComp_RandomEpicQuest");
        return ((IEnumerable<string>)comp.GetType().GetMethod("MakeIntervalIncidents")!.Invoke(comp, [null])!).ToList();
    }

    [Test]
    public void OneColonysOpenEpicQuest_NoLongerStopsTheOthersComp()
    {
        var code = Code();
        Scene(code, out var a, out var b);
        Patch(code);

        // colony 16 owns an open relic hunt: its own comp stops; colony 18 owns one too, so it also stops; a third colony does not
        Scan(code, a).Should().BeEmpty();
        Scan(code, b).Should().BeEmpty();
        var c = QuestCooldownStubs.Faction(code, 20);
        Scan(code, c).Should().Equal("fire");
    }

    [Test]
    public void AnEndedEpicQuest_AndAQuestOwnedByNobody_BlockNobody()
    {
        var code = Code();
        var a = QuestCooldownStubs.Faction(code, 16);
        var b = QuestCooldownStubs.Faction(code, 18);
        Manager(code, Epic(code, 16, 1, state: "EndedSuccess"), Epic(code, -1, 2));
        Patch(code);

        Scan(code, a).Should().Equal("fire");
        Scan(code, b).Should().Equal("fire");
    }

    [TestCase("TwoReadsComp", 2)]
    [TestCase("NoReadComp", 0)]
    public void ZeroOrTwoReads_ChangeNothing_AndLogOneErrorWithTheNumbers(string comp, int found)
    {
        var code = Code();
        Patch(code, comp);

        var errors = code.Get<List<string>>("Log", "errors");
        errors.Should().HaveCount(1);
        errors[0].Should().Contain("EpicQuestGate").And.Contain($"found {found}").And.Contain("expected 1");
    }

    [Test]
    public void TheHelperIsTheOnlyThingTheTranspilerCalls_AndReadsNoViewerStateOrRandom()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(text, @"/\*.*?\*/", "",
            System.Text.RegularExpressions.RegexOptions.Singleline), @"//[^\n]*", "");
        foreach (var token in new[] { "Rand.", "TicksGame", "Find.CurrentMap", "Multiplayer.MapContext", "Multiplayer.RealPlayerFaction", "DateTime" })
            text.Should().NotContain(token);
        System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "")
            .Should().Contain("ColonyQuestView.ReplaceQuestsList(insts,Name,1,AccessTools.Method(typeof(EpicQuestGate),nameof(EpicQuestGate.OpenEpicQuests)))");
    }
}
