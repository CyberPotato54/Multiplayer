using System.Reflection;
using FluentAssertions;
using HarmonyLib;

namespace Tests;

/// <summary>
/// BIO-1, B2 (v0.1.3 DLC clocks): the scan for a boss on its way reads the colony's own quests. The patch is compiled from the client files next
/// to stand-ins with the shape of the game's method (one read of the quest list, checked against game 1.6.4871) and applied by Harmony.
/// </summary>
[TestFixture]
public class BossgroupPendingTest
{
    private const string File = "Patches/BossgroupPending.cs";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private const string Stubs = """
        public class Quest { public string pendingKind; public int colony; }
        public class QuestManager { public List<Quest> items = new List<Quest>(); public List<Quest> QuestsListForReading { get { return items; } } }
        public static class Find { public static QuestManager QuestManager = new QuestManager(); }
        public static class ColonyContext
        {
            public static int current;
            public static List<Quest> QuestsOfColony(QuestManager manager) { return manager.items.Where(q => q.colony == current).ToList(); }
        }
        public static class CallBossgroupUtility
        {
            public static string GetPendingBossgroup()
            {
                List<Quest> list = Find.QuestManager.QuestsListForReading;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].pendingKind != null) { return list[i].pendingKind; }
                }
                return null;
            }
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public static class CallReplacement
        {
            public static List<T> Replace<T>(IEnumerable<T> source, Func<T, bool> isTarget, Func<T, T> replacement, int expected, out int found)
            {
                var original = new List<T>(source); found = 0;
                foreach (var item in original) if (isTarget(item)) found++;
                if (found != expected) return original;
                var result = new List<T>();
                foreach (var item in original) result.Add(isTarget(item) ? replacement(item) : item);
                return result;
            }
        }
        """;

    private static AnomalyStubCode Code(string stubs = Stubs) => AnomalyStubCode.ClassesOf(stubs,
        ("Patches/ColonyQuestView.cs", ["ColonyQuestView"]), (File, ["BossgroupPending"]));

    private static Harmony Patch(AnomalyStubCode code)
    {
        var harmony = new Harmony("tests.bossgroup-pending." + Guid.NewGuid().ToString("N"));
        harmony.Patch(code.Type("CallBossgroupUtility").GetMethod("GetPendingBossgroup")!,
            transpiler: new HarmonyMethod(code.Type("BossgroupPending").GetMethod("Transpiler", Any)!));
        return harmony;
    }

    private static object NewQuest(AnomalyStubCode code, int colony, string? pending)
    {
        var quest = Activator.CreateInstance(code.Type("Quest"))!;
        code.Type("Quest").GetField("colony")!.SetValue(quest, colony);
        code.Type("Quest").GetField("pendingKind")!.SetValue(quest, pending);
        return quest;
    }

    private static void Add(AnomalyStubCode code, object quest)
    {
        var manager = code.Get<object>("Find", "QuestManager");
        ((System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!).Add(quest);
    }

    private static string? Pending(AnomalyStubCode code, int colony)
    {
        code.Set("ColonyContext", "current", colony);
        return (string?)code.Call("CallBossgroupUtility", "GetPendingBossgroup");
    }

    [Test]
    public void ABossOnItsWay_BlocksOnlyTheColonyThatCalledIt()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            Add(code, NewQuest(code, 7, "Diabolus"));
            Add(code, NewQuest(code, 8, null));

            Pending(code, 7).Should().Be("Diabolus");
            Pending(code, 8).Should().BeNull();
            code.Get<List<string>>("Log", "errors").Should().BeEmpty();
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheView_KeepsTheManagersOrder_SoTheFirstPendingBossOfTheColonyIsTheOneAnswered()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            Add(code, NewQuest(code, 8, "Warqueen"));
            Add(code, NewQuest(code, 7, "Diabolus"));
            Add(code, NewQuest(code, 7, "Apocriton"));

            Pending(code, 7).Should().Be("Diabolus");
            Pending(code, 8).Should().Be("Warqueen");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void ABodyWithTwoReads_LogsOneErrorNamingThePatch_AndKeepsTheSharedScan()
    {
        var code = Code(Stubs.Replace("for (int i = 0; i < list.Count; i++)",
            "for (int i = 0; i < Find.QuestManager.QuestsListForReading.Count; i++)"));
        var harmony = Patch(code);
        try
        {
            code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should()
                .Contain("BossgroupPending (CallBossgroupUtility.GetPendingBossgroup)").And.Contain("expected 1 QuestsListForReading reads, found 2");

            Add(code, NewQuest(code, 7, "Diabolus"));
            Pending(code, 8).Should().Be("Diabolus", "the game's own scan, as in 0.1.2");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AMissingTarget_LogsOneError_AndIsNotApplied()
    {
        var code = Code(Stubs.Replace("public static string GetPendingBossgroup()", "public static string GetPendingRenamed()"));

        code.Call("BossgroupPending", "Prepare").Should().Be(false);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("the game method was not found");
    }

    [Test]
    public void ThePatch_TargetsGetPendingBossgroup_AndUsesTheSharedQuestView()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));

        text.Should().Contain("typeof(CallBossgroupUtility),\"GetPendingBossgroup\"");
        text.Should().Contain("ColonyQuestView.ReplaceQuestsList(insts,Name,1)");
    }
}
