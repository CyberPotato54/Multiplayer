using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// ANO-9, A2 (v0.1.3 DLC clocks): the gray pall is registered in the world tick, so its condition's startTick is the world
/// clock, but the condition is judged (Expired, TicksLeft) in the monolith map's tick on that map's clock. The postfix of
/// RegisterCondition moves the start onto the map's clock when a condition for a map is registered in the world tick. The
/// patch class is compiled from the client file next to stand-ins and the real ClockStamp rule.
/// </summary>
[TestFixture]
public class GrayPallConditionClockTest
{
    private const string File = "Patches/GrayPallConditionClock.cs";

    private const string Stubs = """
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public class AsyncTimeComp { public int mapTicks; }
        public class Map { public AsyncTimeComp comp = new AsyncTimeComp(); }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Map map) { return map.comp; } }
        public class GameCondition { public int startTick; public bool Permanent; }
        public class GameConditionManager { public Map ownerMap; }
        public class AsyncWorldTimeComp { public static bool tickingWorld; }
        public class MultiplayerGameComp { public bool asyncTime = true; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static MultiplayerGame game = new MultiplayerGame();
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class ClockStamps { public static int world; public static int WorldClock(TickManager tm) { return world; } }
        public static class Driver
        {
            public static GameConditionManager Manager(bool withMap, int mapClock, bool withTimeComp = true)
            {
                var manager = new GameConditionManager();
                if (withMap) { manager.ownerMap = new Map(); manager.ownerMap.comp.mapTicks = mapClock; }
                return manager;
            }
            public static void SetContext(int ticks, bool tickingWorld, int world) { Find.TickManager.ticks = ticks; AsyncWorldTimeComp.tickingWorld = tickingWorld; ClockStamps.world = world; }
        }
        """;

    // The real rule, without its namespace line
    private static string RealRule() =>
        string.Join("\n", System.IO.File.ReadAllLines(ClientSource.CommonFile("Multifaction/ClockStamp.cs"))
            .Where(l => !l.StartsWith("namespace ")));

    private static AnomalyStubCode Code() =>
        AnomalyStubCode.Classes(Stubs + "\n" + RealRule(), File, "GrayPallConditionClock");

    private static int Run(AnomalyStubCode code, int start, int context, int mapClock, bool tickingWorld = true,
        bool withMap = true, bool permanent = false, int? world = null)
    {
        var manager = code.Call("Driver", "Manager", withMap, mapClock, true);
        var cond = Activator.CreateInstance(code.Type("GameCondition"))!;
        cond.GetType().GetField("startTick")!.SetValue(cond, start);
        cond.GetType().GetField("Permanent")!.SetValue(cond, permanent);
        code.Call("Driver", "SetContext", context, tickingWorld, world ?? context);
        code.Call("GrayPallConditionClock", "Postfix", manager, cond);
        return (int)cond.GetType().GetField("startTick")!.GetValue(cond)!;
    }

    private static void SetAsync(AnomalyStubCode code, bool on)
    {
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, on);
    }

    [Test]
    public void InTheWorldTick_TheStartMovesOntoTheMapsClock() =>
        Assert.That(Run(Code(), start: 70000, context: 70000, mapClock: 900), Is.EqualTo(901));

    [Test]
    public void AStartAheadOfTheClockInForce_KeepsItsOffset() =>
        Assert.That(Run(Code(), start: 75000, context: 70000, mapClock: 900), Is.EqualTo(5901));

    [TestCase(900, 3_600_000, "behind by a year")]
    [TestCase(3_600_900, 70000, "ahead by a year")]
    public void TheConditionLasts_ItsDurationPlusOneOnTheMapsClock_WhateverTheGap(int map, int world, string why)
    {
        const int duration = 90000;
        var start = Run(Code(), start: world, context: world, mapClock: map);

        // Expired is TicksGame > startTick + Duration, read in the map's tick on the map's clock.
        var firstExpiredMapTick = start + duration + 1;
        Assert.That(firstExpiredMapTick - (map + 1), Is.EqualTo(duration + 1), why); // from the map's in-tick clock, mapTicks + 1
    }

    [Test]
    public void InAMapTick_Or_AMapCommand_NothingChanges() =>
        Assert.That(Run(Code(), start: 900, context: 900, mapClock: 900, tickingWorld: false), Is.EqualTo(900));

    [Test]
    public void InAWorldTickBracketOfTheMap_BothClocksAreTheMapsAndNothingMoves() =>
        // A quest cached to the map or an incident of the map registers inside a bracket: the clock in force is the map's.
        Assert.That(Run(Code(), start: 900, context: 900, mapClock: 900, tickingWorld: true, world: 70000), Is.EqualTo(900));

    [Test]
    public void TheWorldsOwnManager_HasNoMapAndNothingChanges() =>
        Assert.That(Run(Code(), start: 70000, context: 70000, mapClock: 900, withMap: false), Is.EqualTo(70000));

    [Test]
    public void APermanentCondition_IsNeverJudgedByItsStart_AndStays() =>
        Assert.That(Run(Code(), start: 70000, context: 70000, mapClock: 900, permanent: true), Is.EqualTo(70000));

    [Test]
    public void WithoutAsyncTime_NothingChanges()
    {
        var code = Code();
        SetAsync(code, false);
        Assert.That(Run(code, start: 70000, context: 70000, mapClock: 900), Is.EqualTo(70000));
    }

    [Test]
    public void WithoutAClient_NothingChanges()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        Assert.That(Run(code, start: 70000, context: 70000, mapClock: 900), Is.EqualTo(70000));
    }

    [Test]
    public void BeforeTheGameExists_NothingChangesAndNothingThrows()
    {
        var code = Code();
        code.Set("Multiplayer", "game", null);
        Assert.That(Run(code, start: 70000, context: 70000, mapClock: 900), Is.EqualTo(70000));
    }

    [Test]
    public void TheStartOfAConditionNeverFallsBelowOne()
    {
        // The world clock may be far ahead of the map: a start just after it must not read as unset.
        Assert.That(Run(Code(), start: 5, context: 70000, mapClock: 0), Is.EqualTo(1));
    }

    [Test]
    public void ThePatch_IsAPostfixOfRegisterCondition_ThatChecksItsFieldsInPrepare()
    {
        var root = ClientSource.Root(File);
        var patch = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "GrayPallConditionClock");
        var attribute = string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(attribute, Does.Contain("typeof(GameConditionManager)").And.Contain("nameof(GameConditionManager.RegisterCondition)"));

        var postfix = string.Concat(ClientSource.Method(File, "GrayPallConditionClock", "Postfix").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(postfix, Does.Contain("AsyncWorldTimeComp.tickingWorld"));
        Assert.That(postfix, Does.Contain("Find.TickManager").And.Contain("tickManager.TicksGame").And.Contain("ClockStamps.WorldClock(tickManager)"));
        Assert.That(postfix, Does.Contain("ClockStamp.Rebase("));

        var prepare = string.Concat(ClientSource.Method(File, "GrayPallConditionClock", "Prepare").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(prepare, Does.Contain("ownerMap").And.Contain("RegisterCondition").And.Contain("Log.Error").And.Contain("returnfalse"));
    }

    [Test]
    public void ThePatch_ReadsNoViewerState()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));
        Assert.That(text, Does.Not.Contain("Find.CurrentMap").And.Not.Contain("Faction.OfPlayer").And.Not.Contain("RealPlayerFaction"));
    }
}
