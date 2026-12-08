using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Stage 3 T3 (v0.1.3 quests for a colony): the two readers of a colony's rare quest cooldowns. The transpiler of the weight
/// function and the prefix of the incident gate are compiled from the client files next to stand-ins with the shape of the game's
/// methods (checked against the decompile of game 1.6.4871) and applied by Harmony as the mod does.
/// </summary>
[TestFixture]
public class QuestCooldownReadersTest
{
    private const string File = "Factions/QuestCooldownStamps.cs";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const int Day = 60000;

    // The vanilla bodies, reduced to the lines the patch is about (the list read, the loop, the fire tick read).
    private const string Game = """
        public static class NaturalRandomQuestChooser
        {
            public static float GetNaturalRandomSelectionWeight(QuestScriptDef quest, float points, StoryState storyState)
            {
                if (quest.rootSelectionWeight <= 0f) { return 0f; }
                if (quest.minRefireDays > 0f)
                {
                    List<Quest> list = Find.QuestManager.QuestsListForReading;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i].root == quest && (float)(Find.TickManager.TicksGame - list[i].appearanceTick) < 60000f * quest.minRefireDays) { return 0f; }
                    }
                }
                float num = quest.rootSelectionWeight;
                return num;
            }
            public static float TwoReads(QuestScriptDef quest)
            {
                int a = Find.QuestManager.QuestsListForReading.Count;
                int b = Find.QuestManager.QuestsListForReading.Count;
                return quest.minRefireDays + a + b;
            }
            public static float NoRead(QuestScriptDef quest) { return quest.minRefireDays; }
        }
        """;

    private const string Worker = """
        public class IncidentWorkerVanilla : IncidentWorker
        {
            public bool FiredTooRecently(IIncidentTarget target)
            {
                Dictionary<IncidentDef, int> lastFireTicks = target.StoryState.lastFireTicks;
                int ticksGame = Find.TickManager.TicksGame;
                int value;
                if (lastFireTicks.TryGetValue(def, out value) && (float)(ticksGame - value) / 60000f < def.minRefireDays) { return true; }
                return false;
            }
        }
        """;

    private static string Stubs => QuestCooldownStubs.All + "\n" + Game + "\n" + Worker;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs,
        ("Patches/ColonyQuestView.cs", ["ColonyQuestView"]),
        (File, ["QuestCooldownStamps", "QuestRefireWeightPerColony", "QuestIncidentRefirePerColony"]));

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    // ---- the transpiler: exactly one list read becomes RefireView ----

    private static Harmony PatchWeight(AnomalyStubCode code, string target = "GetNaturalRandomSelectionWeight")
    {
        var harmony = new Harmony("tests.qcd-weight." + Guid.NewGuid().ToString("N"));
        var patch = code.Type("QuestRefireWeightPerColony");
        harmony.Patch(code.Type("NaturalRandomQuestChooser").GetMethod(target)!,
            prefix: target == "GetNaturalRandomSelectionWeight" ? new HarmonyMethod(patch.GetMethod("Prefix", Any)!) : null,
            transpiler: new HarmonyMethod(patch.GetMethod("Transpiler", Any)!));
        return harmony;
    }

    private static void Scene(AnomalyStubCode code, int world = 10_000_000)
    {
        code.Set("ClockStamps", "world", world);
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, world);
    }

    private static float Weight(AnomalyStubCode code, object root) =>
        (float)code.Call("NaturalRandomQuestChooser", "GetNaturalRandomSelectionWeight", root, 600f, QuestCooldownStubs.New(code, "StoryState"))!;

    private static void ManagerHolds(AnomalyStubCode code, params object[] quests)
    {
        var manager = code.Get<object>("Find", "QuestManager");
        var items = (System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!;
        foreach (var quest in quests) items.Add(quest);
    }

    [Test]
    public void ExactlyOneListRead_BecomesTheStaticCall_AndTheFlagIsSet()
    {
        var code = Code();
        code.Get<bool>("QuestCooldownStamps", "RefireTranspiled").Should().BeFalse();
        PatchWeight(code);

        code.Get<bool>("QuestCooldownStamps", "RefireTranspiled").Should().BeTrue();
        code.Get<List<string>>("Log", "errors").Should().BeEmpty();
    }

    [TestCase("TwoReads", 2)]
    [TestCase("NoRead", 0)]
    public void ZeroOrTwoReads_LeaveTheMethodAlone_LogOneErrorWithTheNumbers_AndKeepTheFlagOff(string method, int found)
    {
        var code = Code();
        PatchWeight(code, method);

        code.Get<bool>("QuestCooldownStamps", "RefireTranspiled").Should().BeFalse();
        var errors = code.Get<List<string>>("Log", "errors");
        errors.Should().HaveCount(1);
        errors[0].Should().Contain("QuestRefireWeightPerColony").And.Contain($"found {found}").And.Contain("expected 1");
    }

    // ---- the prefix and the view, on a patched stand-in ----

    private static (AnomalyStubCode code, object root, object a, object b) Patched(float days = 200f)
    {
        var code = Code();
        var a = QuestCooldownStubs.Faction(code, 16);
        var b = QuestCooldownStubs.Faction(code, 18);
        var root = QuestCooldownStubs.Root(code, "SanguophageShip", days);
        Scene(code);
        PatchWeight(code);
        return (code, root, a, b);
    }

    [Test]
    public void AColonyWithAStampInsideTheWindow_ReadsZero_AndAnotherColonyReadsThePlainWeight()
    {
        var (code, root, a, b) = Patched();
        QuestCooldownStubs.Table(code).Set(16, "quest:SanguophageShip", 10_000_000 - 100 * Day);
        // The manager still holds the quest of colony 16, which is what the shared vanilla gate would count for everyone.
        var recent = QuestCooldownStubs.Quest(code, root, 16);
        QuestCooldownStubs.SetField(recent, "appearanceTick", 10_000_000 - 100 * Day);
        ManagerHolds(code, recent);

        QuestCooldownStubs.InForce(code, a);
        Weight(code, root).Should().Be(0f);
        QuestCooldownStubs.InForce(code, b);
        Weight(code, root).Should().BeGreaterThan(0f, "the other colony's own gate is open");
    }

    [Test]
    public void AStampOutsideTheWindow_DoesNotBlock()
    {
        var (code, root, a, _) = Patched();
        QuestCooldownStubs.Table(code).Set(16, "quest:SanguophageShip", 10_000_000 - 200 * Day);
        QuestCooldownStubs.InForce(code, a);

        Weight(code, root).Should().BeGreaterThan(0f);
    }

    [Test]
    public void ARootWithNoCooldown_AndNoRealColony_RunTheVanillaBody()
    {
        var (code, _, a, _) = Patched();
        var plain = QuestCooldownStubs.Root(code, "Plain", 0f);
        QuestCooldownStubs.InForce(code, a);
        Weight(code, plain).Should().BeGreaterThan(0f);

        // No real colony in force (the spectator): vanilla, so the manager's quest of the root blocks, as in 0.1.2.
        var root = QuestCooldownStubs.Root(code, "SurveySite", 30f);
        var recent = QuestCooldownStubs.Quest(code, root, 16);
        QuestCooldownStubs.SetField(recent, "appearanceTick", 9_900_000);
        ManagerHolds(code, recent);
        QuestCooldownStubs.InForce(code, QuestCooldownStubs.Faction(code, 99, real: false));
        Weight(code, root).Should().Be(0f);
    }

    [Test]
    public void WhenTheTranspilerFailed_ThePrefixLeavesTheVanillaPathAlone()
    {
        var code = Code();
        var a = QuestCooldownStubs.Faction(code, 16);
        var root = QuestCooldownStubs.Root(code, "SanguophageShip", 200f);
        Scene(code);
        PatchWeight(code, "TwoReads"); // the flag stays off
        // the prefix is not patched in either; call it by hand as Harmony would
        QuestCooldownStubs.Table(code).Set(16, "quest:SanguophageShip", 10_000_000);
        QuestCooldownStubs.InForce(code, a);

        var args = new object?[] { root, 0f };
        code.Type("QuestRefireWeightPerColony").GetMethod("Prefix", Any)!.Invoke(null, args).Should().Be(true);
        args[1].Should().Be(0f);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(false);
    }

    [Test]
    public void RefireView_IsTheManagersOwnList_WhenThePathIsOff_AndAnEmptyListWhenItIsOn()
    {
        var (code, root, a, _) = Patched();
        ManagerHolds(code, QuestCooldownStubs.Quest(code, root, 16));
        var manager = code.Get<object>("Find", "QuestManager");

        QuestCooldownStubs.InForce(code, null);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(false);
        ((System.Collections.IList)code.Call("QuestCooldownStamps", "RefireView", manager)!).Count.Should().Be(1);

        QuestCooldownStubs.InForce(code, a);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(true);
        ((System.Collections.IList)code.Call("QuestCooldownStamps", "RefireView", manager)!).Count.Should().Be(0);
    }

    [Test]
    public void ThePathNeedsAClient_Multifaction_AndATable()
    {
        var (code, _, a, _) = Patched();
        QuestCooldownStubs.InForce(code, a);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(true);

        code.Set("Multiplayer", "Client", null);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(false);
        code.Set("Multiplayer", "Client", new object());

        code.Set("ColonyStamps", "Table", null);
        code.Call("QuestCooldownStamps", "PathActive").Should().Be(false);
    }

    [Test]
    public void BothPartsAskTheSameFunction()
    {
        var weight = Squash(ClientSource.Method(File, "QuestCooldownStamps", "WeightPrefix").ToString());
        var view = Squash(ClientSource.Method(File, "QuestCooldownStamps", "RefireView").ToString());
        weight.Should().Contain("!PathActive()");
        view.Should().Contain("PathActive()");
        Squash(ClientSource.Method(File, "QuestCooldownStamps", "PathActive").ToString())
            .Should().Contain("RefireTranspiled&&");
    }

    [Test]
    public void TheWeightPrefix_BeginsWithTheTwoCheapComparisons()
    {
        var statements = ClientSource.Method(File, "QuestCooldownStamps", "WeightPrefix").Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        statements[0].Should().Be("if(Multiplayer.Client==null)returntrue;");
        statements[1].Should().Be("if(quest.minRefireDays<=0f)returntrue;");
    }

    // ---- the incident gate ----

    private static (AnomalyStubCode code, object worker, object world) Incident(string workerType = "IncidentWorker_GiveQuest", float days = 45f)
    {
        var code = Code();
        var a = QuestCooldownStubs.Faction(code, 16);
        QuestCooldownStubs.Faction(code, 18);
        QuestCooldownStubs.InForce(code, a);
        Scene(code);
        var def = QuestCooldownStubs.New(code, "IncidentDef");
        QuestCooldownStubs.SetField(def, "defName", "GiveQuest_DistressCall");
        QuestCooldownStubs.SetField(def, "minRefireDays", days);
        var worker = QuestCooldownStubs.New(code, workerType);
        QuestCooldownStubs.SetField(worker, "def", def);
        return (code, worker, QuestCooldownStubs.New(code, "World"));
    }

    private static (bool vanilla, bool result) FiredTooRecently(AnomalyStubCode code, object worker, object target)
    {
        var args = new object?[] { worker, target, false };
        var runVanilla = (bool)code.Type("QuestIncidentRefirePerColony").GetMethod("Prefix", Any)!.Invoke(null, args)!;
        return (runVanilla, (bool)args[2]!);
    }

    [Test]
    public void AGiveQuestOnTheWorld_IsBlockedForTheColonyStampedInsideItsDays_AndNotForAnother()
    {
        var (code, worker, world) = Incident();
        QuestCooldownStubs.Table(code).Set(16, "incident:GiveQuest_DistressCall", 10_000_000 - 10 * Day);

        FiredTooRecently(code, worker, world).Should().Be((false, true));
        QuestCooldownStubs.InForce(code, code.Get<object>("Find", "FactionManager").GetType().GetMethod("GetById")!
            .Invoke(code.Get<object>("Find", "FactionManager"), [18]));
        FiredTooRecently(code, worker, world).Should().Be((false, false));
    }

    [Test]
    public void AMapTarget_ANonQuestWorker_NoCooldown_AndNoMultifaction_RunTheVanillaCode()
    {
        var (code, worker, world) = Incident();
        QuestCooldownStubs.Table(code).Set(16, "incident:GiveQuest_DistressCall", 10_000_000);

        FiredTooRecently(code, worker, QuestCooldownStubs.New(code, "MapStub")).vanilla.Should().BeTrue("a map's own state");

        var (code2, worker2, world2) = Incident(workerType: "IncidentWorker_MakeGameCondition");
        QuestCooldownStubs.Table(code2).Set(16, "incident:GiveQuest_DistressCall", 10_000_000);
        FiredTooRecently(code2, worker2, world2).vanilla.Should().BeTrue();

        var (code3, worker3, world3) = Incident(days: 0f);
        QuestCooldownStubs.Table(code3).Set(16, "incident:GiveQuest_DistressCall", 10_000_000);
        FiredTooRecently(code3, worker3, world3).vanilla.Should().BeTrue();

        var (code4, worker4, world4) = Incident();
        var game = code4.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("multifaction")!.SetValue(comp, false);
        QuestCooldownStubs.Table(code4).Set(16, "incident:GiveQuest_DistressCall", 10_000_000);
        FiredTooRecently(code4, worker4, world4).vanilla.Should().BeTrue();
    }

    [Test]
    public void AnExpiredStamp_DoesNotBlock()
    {
        var (code, worker, world) = Incident();
        QuestCooldownStubs.Table(code).Set(16, "incident:GiveQuest_DistressCall", 10_000_000 - 45 * Day);

        FiredTooRecently(code, worker, world).Should().Be((false, false));
    }

    [Test]
    public void ThePrefixesCallNoRandomAndReadNoViewerState()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text = Regex.Replace(Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");
        foreach (var token in new[]
                 {
                     "Rand.", "TicksGame", "Find.CurrentMap", "Multiplayer.MapContext", "Multiplayer.RealPlayerFaction",
                     "DateTime", "Find.Selector", "Find.AnyPlayerHomeMap",
                 })
            text.Should().NotContain(token);
    }

    [Test]
    public void ThePatchesAreOnTheGameMethods_AndTheIncidentOneIsKeptOutOfInlining()
    {
        var root = ClientSource.Root(File);
        string[] Attrs(string type) => root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == type)
            .AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToArray();

        Attrs("QuestIncidentRefirePerColony").Should().Equal("HarmonyPatch(typeof(IncidentWorker),nameof(IncidentWorker.FiredTooRecently))");
        Attrs("QuestRefireWeightPerColony").Should().Equal("HarmonyPatch");
        Squash(ClientSource.Method(File, "QuestRefireWeightPerColony", "TargetMethod").ToString())
            .Should().Contain("typeof(NaturalRandomQuestChooser),nameof(NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight)");

        var code = Code();
        var target = code.Type("IncidentWorkerVanilla").GetMethod("FiredTooRecently")!;
        code.Type("QuestIncidentRefirePerColony").GetMethod("Prepare", Any)!.Invoke(null, [target]).Should().Be(true);
        code.Get<List<string>>("MpUtil", "kept").Should().Contain("FiredTooRecently");
    }
}
