using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Pit gate (v0.1.3): the dreadmeld dies in the undercave's tick and PitGate.BeginCollapsing stamps collapseTick on the
/// undercave's clock, but the gate judges it in its own map's tick on that map's clock, so an undercave behind its source by
/// D made the collapse come D early (at once at D of 25000 or more) with the squad inside. The postfix moves the stamp onto
/// the gate's map clock by the same remaining time. The patch class is compiled from the client file next to stand-ins and
/// the real ClockStamp rule.
/// </summary>
[TestFixture]
public class PitGateCollapseClockTest
{
    private const string File = "Patches/PitGateCollapseClock.cs";

    private const string Stubs = """
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public class AsyncTimeComp { public int mapTicks; }
        public class Map { public AsyncTimeComp comp = new AsyncTimeComp(); }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Map map) { return map.comp; } }
        public class Thing { public Map Map; }
        public class PitGate : Thing { private int collapseTick = -999999; }
        public class AsyncWorldTimeComp { public static bool tickingWorld; }
        public class MultiplayerGameComp { public bool asyncTime = true; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static bool InInterface;
            public static MultiplayerGame game = new MultiplayerGame();
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class ClockStamps { public static int world; public static int WorldClock(TickManager tm) { return world; } }
        public static class Driver
        {
            public static PitGate Gate(int stamp, int mapClock, bool onAMap = true)
            {
                var gate = new PitGate();
                typeof(PitGate).GetField("collapseTick", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(gate, stamp);
                if (onAMap) { gate.Map = new Map(); gate.Map.comp.mapTicks = mapClock; }
                return gate;
            }
            public static int Stamp(PitGate gate) { return (int)typeof(PitGate).GetField("collapseTick", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(gate); }
            public static void SetContext(int ticks, bool tickingWorld, int world) { Find.TickManager.ticks = ticks; AsyncWorldTimeComp.tickingWorld = tickingWorld; ClockStamps.world = world; }
        }
        """;

    private static string RealRule() =>
        string.Join("\n", System.IO.File.ReadAllLines(ClientSource.CommonFile("Multifaction/ClockStamp.cs"))
            .Where(l => !l.StartsWith("namespace ")));

    private static AnomalyStubCode Code() =>
        AnomalyStubCode.Classes(Stubs + "\n" + RealRule(), File, "PitGateCollapseClock", "PitGateTicksLeftClock", "PitGateStageClock", "PitGateReadClock");

    private static int Run(AnomalyStubCode code, int stamp, int context, int mapClock, bool onAMap = true,
        bool tickingWorld = false, int? world = null)
    {
        var gate = code.Call("Driver", "Gate", stamp, mapClock, onAMap);
        code.Call("Driver", "SetContext", context, tickingWorld, world ?? -1);
        code.Call("PitGateCollapseClock", "Postfix", gate);
        return (int)code.Call("Driver", "Stamp", gate)!;
    }

    [Test]
    public void TheUndercaveBehindItsSource_TheStampMovesOntoTheGatesClock()
    {
        // Undercave at 1000, gate's map at 40000: the begin stamped 1000 + 25000 and the gate must read 40000 + 25000.
        Assert.That(Run(Code(), stamp: 26000, context: 1000, mapClock: 40000), Is.EqualTo(65000));
    }

    [Test]
    public void TheUndercaveAheadOfItsSource_TheCollapseIsNotBroughtForward()
    {
        Assert.That(Run(Code(), stamp: 90000 + 26000, context: 90000, mapClock: 1000), Is.EqualTo(27000));
    }

    [TestCase(900, 60_000, 25_000)]
    [TestCase(900, 25_500, 27_500)]
    [TestCase(0, 1_000_000, 25_000)]
    [TestCase(1_000_000, 0, 26_000)]
    public void TheRemainingTimeOnTheGatesClock_IsTheDrawnDuration_WhateverTheGap(int undercave, int gate, int duration)
    {
        var stamp = Run(Code(), stamp: undercave + duration, context: undercave, mapClock: gate);
        Assert.That(stamp - gate, Is.EqualTo(duration));
    }

    [Test]
    public void InAMapCommandOfTheGate_BothClocksAgreeAndNothingMoves() =>
        Assert.That(Run(Code(), stamp: 900 + 26000, context: 900, mapClock: 900), Is.EqualTo(26900));

    [Test]
    public void InTheWorldTick_TheGatesInTickClockIsOneMore() =>
        Assert.That(Run(Code(), stamp: 70000 + 26000, context: 70000, mapClock: 900, tickingWorld: true, world: 70000), Is.EqualTo(900 + 26000 + 1));

    [Test]
    public void InAMapTickOrCommand_WhileTheWorldTicks_NothingIsAdded() =>
        // tickingWorld is true but the clock in force is a map's (a bracket), not the world's
        Assert.That(Run(Code(), stamp: 900 + 26000, context: 900, mapClock: 900, tickingWorld: true, world: 70000), Is.EqualTo(26900));

    [Test]
    public void InTheInterface_TheStampIsNotMoved()
    {
        // The sync prefix skips the original in the interface; the postfix still runs and must not shift a stamp not made here
        var code = Code();
        code.Set("Multiplayer", "InInterface", true);
        Assert.That(Run(code, stamp: 26000, context: 1000, mapClock: 40000), Is.EqualTo(26000));
    }

    [Test]
    public void InAMapTick_ThatHappensToEqualTheWorldClock_NothingExtraIsAdded() =>
        Assert.That(Run(Code(), stamp: 70000 + 26000, context: 70000, mapClock: 900, tickingWorld: false, world: 70000), Is.EqualTo(900 + 26000));

    [Test]
    public void AnUnsetStamp_StaysUnset() =>
        Assert.That(Run(Code(), stamp: -999999, context: 70000, mapClock: 900), Is.EqualTo(-999999));

    [Test]
    public void WithoutAsyncTime_NothingChanges()
    {
        var code = Code();
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, false);
        Assert.That(Run(code, stamp: 26000, context: 1000, mapClock: 40000), Is.EqualTo(26000));
    }

    [Test]
    public void WithoutAClient_NothingChanges()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        Assert.That(Run(code, stamp: 26000, context: 1000, mapClock: 40000), Is.EqualTo(26000));
    }

    [Test]
    public void BeforeTheGameExists_NothingChangesAndNothingThrows()
    {
        var code = Code();
        code.Set("Multiplayer", "game", null);
        Assert.That(Run(code, stamp: 26000, context: 1000, mapClock: 40000), Is.EqualTo(26000));
    }

    [Test]
    public void AGateOnNoMap_IsLeftAlone() =>
        Assert.That(Run(Code(), stamp: 26000, context: 1000, mapClock: 40000, onAMap: false), Is.EqualTo(26000));

    // ---- the readers: TicksUntilCollapse and CollapseStage count from the gate's own map clock ----

    // The postfix of a getter takes the game's own value (the clock in force) and may replace it.
    private static int Read(AnomalyStubCode code, string patch, int stamp, int viewedClock, int mapClock, int vanilla, bool onAMap = true)
    {
        var gate = code.Call("Driver", "Gate", stamp, mapClock, onAMap);
        code.Call("Driver", "SetContext", viewedClock, false, -1);
        var args = new object?[] { gate, vanilla };
        code.Type(patch).GetMethod("Postfix", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, args);
        return (int)args[1]!;
    }

    [TestCase(66_000, 1_000, 40_000, 26_000, "the undercave behind: it read 65000")]
    [TestCase(27_000, 90_000, 1_000, 26_000, "the undercave ahead: it read -63000")]
    [TestCase(40_000, 12_345, 40_000, 0, "due now")]
    [TestCase(40_000, 12_345, 40_500, -500, "overdue reads negative, as in vanilla")]
    public void TicksUntilCollapse_IsTheTimeLeftOnTheGatesClock_WhateverClockIsViewed(int stamp, int viewed, int gate, int expected, string why) =>
        Assert.That(Read(Code(), "PitGateTicksLeftClock", stamp, viewed, gate, vanilla: stamp - viewed), Is.EqualTo(expected), why);

    [TestCase(43_600, 40_000, 1)]
    [TestCase(43_599, 40_000, 2)]
    [TestCase(40_000, 40_000, 2)]
    [TestCase(39_000, 40_000, 2)]
    public void CollapseStage_IsVanillasThresholdOnTheGatesClock(int stamp, int gate, int stage) =>
        Assert.That(Read(Code(), "PitGateStageClock", stamp, viewedClock: 1, gate, vanilla: 99), Is.EqualTo(stage));

    [Test]
    public void CollapseStage_OfAnUndercaveBehind_ShowsStageTwoWhenTheGateIsInItsLastHour()
    {
        // 3000 ticks left on the gate's clock; the undercave's clock is 25000 behind, where vanilla read 28000 left (stage 1)
        Assert.That(Read(Code(), "PitGateStageClock", stamp: 43_000, viewedClock: 15_000, mapClock: 40_000, vanilla: 1), Is.EqualTo(2));
    }

    [TestCase("PitGateTicksLeftClock")]
    [TestCase("PitGateStageClock")]
    public void TheReaders_KeepTheGamesValue_WithoutAsyncTime_AClient_Or_AMap(string patch)
    {
        var off = Code();
        var game = off.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, false);
        Assert.That(Read(off, patch, 66_000, 1_000, 40_000, vanilla: 777), Is.EqualTo(777), "async off");

        var none = Code();
        none.Set("Multiplayer", "Client", null);
        Assert.That(Read(none, patch, 66_000, 1_000, 40_000, vanilla: 777), Is.EqualTo(777), "no client");

        Assert.That(Read(Code(), patch, 66_000, 1_000, 40_000, vanilla: 777, onAMap: false), Is.EqualTo(777), "no map");
    }

    [Test]
    public void TheGetterPatches_AreMarkedAsGetterPostfixes()
    {
        foreach (var (name, property) in new[] { ("PitGateTicksLeftClock", "TicksUntilCollapse"), ("PitGateStageClock", "CollapseStage") })
        {
            var patch = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);
            var attribute = string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
            Assert.That(attribute, Is.EqualTo($"[HarmonyPatch(typeof(PitGate),nameof(PitGate.{property}),MethodType.Getter)]"));
            var methods = patch.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
            Assert.That(methods, Does.Contain("Postfix").And.Not.Contain("Prefix").And.Not.Contain("Transpiler"));
        }
    }

    [Test]
    public void ThePatch_IsAPostfixOnBeginCollapsing_AndIsOffWhenTheFieldIsMissing()
    {
        var patch = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "PitGateCollapseClock");
        var attribute = string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(attribute, Is.EqualTo("[HarmonyPatch(typeof(PitGate),nameof(PitGate.BeginCollapsing))]"));

        var methods = patch.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
        Assert.That(methods, Does.Contain("Postfix").And.Contain("Prepare"));
        Assert.That(methods, Does.Not.Contain("Prefix").And.Not.Contain("Transpiler"));

        var prepare = string.Concat(ClientSource.Method(File, "PitGateCollapseClock", "Prepare").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(prepare, Does.Contain("AccessTools.Field(typeof(PitGate),StampField)!=null").And.Contain("Log.Error").And.Contain("returnfalse;"));
        Assert.That(patch.ToString(), Does.Contain("collapseTick"));
    }
}
