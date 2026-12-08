using System.Reflection;
using FluentAssertions;
using HarmonyLib;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// BIO-2, S1 (v0.1.3 DLC clocks): the mechanitor complex quest gate reads the colony's own quests and the clock the quest ended on. The patch
/// is compiled from the client files next to stand-ins with the shape of the game's iterator (one list read and two cleanupTick reads, checked
/// against game 1.6.4871) and applied to its MoveNext by Harmony.
/// </summary>
[TestFixture]
public class MechanitorQuestScopeTest
{
    private const string File = "Patches/MechanitorQuestScope.cs";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const int Year = 3_600_000;

    private const string Stubs = """
        public class Quest
        {
            public string root; public bool open; public int cleanupTick = -1; public int colony; public AsyncTimeComp map; public bool ended; public bool cleanedUp;
            public void CleanupQuestParts() { if (cleanedUp) return; cleanupTick = Find.TickManager.TicksGame; cleanedUp = true; }
        }
        public class AsyncTimeComp { public int mapTicks; }
        public class QuestManager { public List<Quest> items = new List<Quest>(); public List<Quest> QuestsListForReading { get { return items; } } }
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public static class Find { public static QuestManager QuestManager = new QuestManager(); public static TickManager TickManager = new TickManager(); }
        public class Faction { public int loadID; }
        public static class ColonyContext
        {
            public static Faction current;
            public static Faction Current() { return current; }
            public static List<Quest> QuestsOfColony(QuestManager manager) { return manager.items.Where(q => q.colony == current.loadID).ToList(); }
        }
        public static class MultiplayerAsyncQuest { public static AsyncTimeComp TryGetCachedQuestMap(Quest quest) { return quest.map; } }
        public static class ClockStamps { public static int world; public static int WorldClock() { return world; } }
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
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
        public class StorytellerComp_MechanitorComplexQuest
        {
            public IEnumerable<string> MakeIntervalIncidents(object target)
            {
                List<Quest> quests = Find.QuestManager.QuestsListForReading;
                for (int i = 0; i < quests.Count; i++)
                {
                    if (quests[i].root == "Complex" && quests[i].open) { yield break; }
                }
                int num = -1;
                for (int j = 0; j < quests.Count; j++)
                {
                    if (quests[j].root == "Complex" && quests[j].cleanupTick > num) { num = quests[j].cleanupTick; }
                }
                if (num > 0 && (Find.TickManager.TicksGame - num) < 3600000) { yield break; }
                yield return "fire";
            }
        }
        """;

    private static AnomalyStubCode Code(string stubs = Stubs) => AnomalyStubCode.ClassesOf(
        stubs + "\n" + CommonText.Of("Multifaction/ClockStamp.cs"),
        ("Patches/ColonyQuestView.cs", ["ColonyQuestView"]), (File, ["MechanitorQuestScope", "MechanitorComplexGateScope", "MechanitorQuestCleanupStamp"]));

    private static Harmony Patch(AnomalyStubCode code)
    {
        var harmony = new Harmony("tests.mechanitor-scope." + Guid.NewGuid().ToString("N"));
        var iterator = code.Type("StorytellerComp_MechanitorComplexQuest").GetMethod("MakeIntervalIncidents")!;
        harmony.Patch(AccessTools.EnumeratorMoveNext(iterator),
            transpiler: new HarmonyMethod(code.Type("MechanitorComplexGateScope").GetMethod("Transpiler", Any)!));
        code.Call("MechanitorQuestCleanupStamp", "Prepare"); // Harmony calls it first and patches only when it answers true
        var cleanup = code.Type("Quest").GetMethod("CleanupQuestParts")!;
        var stamp = code.Type("MechanitorQuestCleanupStamp");
        harmony.Patch(cleanup, prefix: new HarmonyMethod(stamp.GetMethod("Prefix", Any)!), postfix: new HarmonyMethod(stamp.GetMethod("Postfix", Any)!));
        return harmony;
    }

    private static void End(object quest, bool ended = true)
    {
        var type = quest.GetType();
        type.GetField("ended")!.SetValue(quest, ended);
        type.GetMethod("CleanupQuestParts")!.Invoke(quest, null);
    }

    private static object NewQuest(AnomalyStubCode code, int colony, string root, bool open, int cleanup = -1, int? mapClock = null)
    {
        var type = code.Type("Quest");
        var quest = Activator.CreateInstance(type)!;
        type.GetField("colony")!.SetValue(quest, colony);
        type.GetField("root")!.SetValue(quest, root);
        type.GetField("open")!.SetValue(quest, open);
        type.GetField("cleanupTick")!.SetValue(quest, cleanup);
        if (mapClock != null)
        {
            var map = Activator.CreateInstance(code.Type("AsyncTimeComp"))!;
            map.GetType().GetField("mapTicks")!.SetValue(map, mapClock.Value);
            type.GetField("map")!.SetValue(quest, map);
        }

        return quest;
    }

    private static void Add(AnomalyStubCode code, object quest)
    {
        var manager = code.Get<object>("Find", "QuestManager");
        ((System.Collections.IList)manager.GetType().GetField("items")!.GetValue(manager)!).Add(quest);
    }

    private static void Clocks(AnomalyStubCode code, int inForce, int world)
    {
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, inForce);
        code.Set("ClockStamps", "world", world);
    }

    private static void Asking(AnomalyStubCode code, int colony)
    {
        var faction = Activator.CreateInstance(code.Type("Faction"))!;
        code.Type("Faction").GetField("loadID")!.SetValue(faction, colony);
        code.Set("ColonyContext", "current", faction);
    }

    private static List<string> Scan(AnomalyStubCode code, int colony)
    {
        Asking(code, colony);
        var comp = Activator.CreateInstance(code.Type("StorytellerComp_MechanitorComplexQuest"))!;
        return ((IEnumerable<string>)comp.GetType().GetMethod("MakeIntervalIncidents")!.Invoke(comp, [null])!).ToList();
    }

    private static int Cleanup(AnomalyStubCode code, object quest) => (int)code.Call("MechanitorQuestScope", "CleanupOnThisClock", quest)!;

    // ---- the stamp on the clock in force ----

    [Test]
    public void TheStamp_MovesFromTheQuestsMapClockToTheClockInForce()
    {
        var code = Code();
        Clocks(code, inForce: 70000, world: 5);

        Cleanup(code, NewQuest(code, 7, "Complex", false, cleanup: 800, mapClock: 900)).Should().Be(69900);
    }

    [Test]
    public void AnUnsetStamp_StaysUnset_OnAnyClock()
    {
        var code = Code();
        Clocks(code, 70000, 5);

        Cleanup(code, NewQuest(code, 7, "Complex", false, cleanup: -1, mapClock: 900)).Should().Be(-1);
    }

    [Test]
    public void AQuestWithNoCachedMap_UsesTheWorldClock()
    {
        var code = Code();
        Clocks(code, inForce: 800, world: 5000);

        Cleanup(code, NewQuest(code, 7, "Complex", false, cleanup: 4900)).Should().Be(700);
    }

    [Test]
    public void WithoutAClient_TheStampIsTheGames()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        Clocks(code, 70000, 5);

        Cleanup(code, NewQuest(code, 7, "Complex", false, cleanup: 800, mapClock: 900)).Should().Be(800);
    }

    // ---- the gate, on the patched iterator ----

    [Test]
    public void AnOfferOfColonyA_DoesNotStopColonyBsComp_ButStopsColonyAsOwn()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            Clocks(code, 1000, 1000);
            Add(code, NewQuest(code, 7, "Complex", open: true));

            Scan(code, 7).Should().BeEmpty("colony 7 has an open offer");
            Scan(code, 8).Should().Equal("fire");
            code.Get<List<string>>("Log", "errors").Should().BeEmpty();
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AnExpiredOfferStillCached_IsJudgedOnItsMapsClock_NotMixedWithTheAskingMapsClock()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            // an offer that expired and was cleaned up at its map's clock 70,000 stays in the cache (it is not ended); the asking map runs
            // a year ahead: the 60 days are rebased, so the gate is judged by how long ago the cleanup was on its own clock (it just
            // happened, so it blocks), not by the raw difference.
            Clocks(code, inForce: Year + 70000, world: 70000);
            Add(code, NewQuest(code, 7, "Complex", open: false, cleanup: 70000, mapClock: 70000));

            Scan(code, 7).Should().BeEmpty();
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AQuestThatEndsOnAMapClockFarBehindTheWorld_BlocksTheGateForItsSixtyDays_ByTheWorldClock()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            // the quest ends in its map's tick at the map's clock 900, the world at 3,700,000. Ending takes it out of the cache (no map for
            // the reader), so the stamp must be the world's: read as one the gate sees 100 ticks since the end, not 3.6 million.
            var quest = NewQuest(code, 7, "Complex", open: false);
            Clocks(code, inForce: 900, world: 3_700_000);
            End(quest);
            Add(code, quest);

            Clocks(code, inForce: 3_700_100, world: 3_700_100);
            Scan(code, 7).Should().BeEmpty("it ended 100 ticks ago on the world clock");
            Clocks(code, inForce: 3_700_000 + Year + 1, world: 3_700_000 + Year + 1);
            Scan(code, 7).Should().Equal("fire");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheStampOfAnEndingQuest_IsTheWorldClock_ButAnExpiredOffersAndACleanedUpQuestsAreNot()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            Clocks(code, inForce: 900, world: 5000);
            var ending = NewQuest(code, 7, "Complex", open: false);
            End(ending);
            ending.GetType().GetField("cleanupTick")!.GetValue(ending).Should().Be(5000);

            var expiring = NewQuest(code, 7, "Complex", open: false);
            End(expiring, ended: false);
            expiring.GetType().GetField("cleanupTick")!.GetValue(expiring).Should().Be(900, "an expired offer stays cached and is read on its map's clock");

            Clocks(code, inForce: 1200, world: 6000);
            End(ending);
            ending.GetType().GetField("cleanupTick")!.GetValue(ending).Should().Be(5000, "a quest already cleaned up writes nothing");

            code.Set("Multiplayer", "Client", null);
            var offline = NewQuest(code, 7, "Complex", open: false);
            End(offline);
            offline.GetType().GetField("cleanupTick")!.GetValue(offline).Should().Be(1200, "the game's own stamp without a client");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void ASpacingThatIsOver_OnTheQuestsOwnClock_LetsTheCompFire()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            // the quest ended 60 days and one tick before the asking map's moment, on its own map's clock
            Clocks(code, inForce: 10_000_000, world: 5);
            Add(code, NewQuest(code, 7, "Complex", open: false, cleanup: 100, mapClock: 3_600_100 + 1));

            Scan(code, 7).Should().Equal("fire");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheScan_RecordsHowManyQuestsItShowedEachColony()
    {
        var code = Code();
        var harmony = Patch(code);
        try
        {
            Clocks(code, 1000, 1000);
            Add(code, NewQuest(code, 7, "Other", open: false));
            Add(code, NewQuest(code, 7, "Other", open: false));
            Add(code, NewQuest(code, 8, "Other", open: false));

            Scan(code, 7);
            Scan(code, 8);
            Scan(code, 9);

            var shown = code.Get<Dictionary<int, int>>("MechanitorQuestScope", "Shown");
            shown[7].Should().Be(2);
            shown[8].Should().Be(1);
            shown[9].Should().Be(0);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- fail cases ----

    [Test]
    public void ABodyWithOtherCounts_LogsOneErrorNamingThePatch_AndTheGateStaysTheGames()
    {
        var code = Code(Stubs.Replace("if (num > 0 && (Find.TickManager.TicksGame - num) < 3600000)",
            "if (num > 0 && quests[0].cleanupTick > 0 && (Find.TickManager.TicksGame - num) < 3600000)"));
        var harmony = Patch(code);
        try
        {
            code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should()
                .Contain("MechanitorQuestScope (StorytellerComp_MechanitorComplexQuest.MakeIntervalIncidents)").And.Contain("found 1 and 3");

            Clocks(code, 1000, 1000);
            Add(code, NewQuest(code, 7, "Complex", open: true));
            Scan(code, 8).Should().BeEmpty("the game's shared gate: colony 7's offer stops colony 8");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AMissingTarget_LogsOneError_AndIsNotApplied()
    {
        var code = Code(Stubs.Replace("public IEnumerable<string> MakeIntervalIncidents(object target)", "public IEnumerable<string> MakeRenamed(object target)"));

        code.Call("MechanitorComplexGateScope", "Prepare").Should().Be(false);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("the game method was not found");
    }

    [TestCase("public bool ended;", "public bool endedRenamed;")]
    [TestCase("cleanedUp", "cleanedUpRenamed")]
    public void TheStampPatch_WithAMissingField_LogsOneError_ReturnsFalse_AndDoesNotThrow(string from, string to)
    {
        // runs the compiled Prepare: the FieldRefs are made only after it finds both fields and the method
        var code = Code(Stubs.Replace(from, to));

        code.Call("MechanitorQuestCleanupStamp", "Prepare").Should().Be(false);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("MechanitorQuestCleanupStamp");
    }

    [Test]
    public void TheStampPatch_PrepareAlsoChecksTheMethod_ByTheSource_AndTheFieldRefsAreNotStaticInitializers()
    {
        // a renamed method cannot be compiled into the stand-ins (the attribute binds it by nameof), so the method check is a source pin
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));

        text.Should().Contain("AccessTools.Method(typeof(Quest),nameof(Quest.CleanupQuestParts))==null");
        text.Should().NotContain("staticreadonlyAccessTools.FieldRef<Quest,bool>");
    }

    [Test]
    public void TheStampPatch_WithBothFields_Prepares()
    {
        var code = Code();

        code.Call("MechanitorQuestCleanupStamp", "Prepare").Should().Be(true);

        code.Get<List<string>>("Log", "errors").Should().BeEmpty();
    }

    [Test]
    public void ThePatch_TargetsTheIteratorsMoveNext_AndTheTelemetryIsNeverReadBySimulatedCode()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));

        text.Should().Contain("AccessTools.EnumeratorMoveNext(iterator)");
        text.Should().Contain("\"MakeIntervalIncidents\"");
        text.Should().Contain("ColonyQuestView.ReplaceQuestsList(original,Name,1,scope)");
        System.Text.RegularExpressions.Regex.Matches(text, @"Shown\[").Count.Should().Be(1, "written once, by the scan");
    }
}
