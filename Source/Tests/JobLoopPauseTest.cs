using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// JOB-1. Pawn_JobTracker.StartJob counts a job when
// !Find.TickManager.Paused || lastJobGivenAtFrame == RealTime.frameCount (decompile Verse.AI/Pawn_JobTracker.cs:258,
// one Paused read, two frameCount reads at :258 and :266). TickManagerPausedPatch answers Paused from Find.CurrentMap,
// the map the PC views, and the frame count is the PC's own. The transpiler replaces the frame count with the pawn's
// map event counter, or the tick timer for a pawn without a map (#996 fa7f328a), and Paused with PausedFor, the pause
// of the pawn's own map or of the world. The methods are run against stand-ins; the transpiler is pinned by its source.
[TestFixture]
public class JobLoopPauseTest
{
    private const string Source = "Patches/Patches.cs";
    private const string PatchClass = "JobTrackerStartFixFrames";

    private const string Stubs = """
        public enum TimeSpeed { Paused, Normal }
        public class TickManager { public bool Paused; }
        public class AsyncTimeComp { public bool Paused; public int eventCount; }
        public class AsyncWorldTimeComp { public TimeSpeed DesiredTimeSpeed; public float rate; }
        public class Map { public AsyncTimeComp comp; }
        public class Pawn { public Map Map; public Map MapHeld; }
        public class Pawn_JobTracker { public Pawn pawn = new Pawn(); }
        public class MultiplayerGame { public AsyncWorldTimeComp asyncWorldTimeComp; }
        public static class Multiplayer { public static object Client; public static MultiplayerGame game; }
        public static class TickPatch { public static int Timer; }
        public static class StubExtensions
        {
            public static AsyncTimeComp AsyncTime(this Map map) => map == null ? null : map.comp;
            public static float ActualRateMultiplier(this AsyncWorldTimeComp comp, TimeSpeed speed) => comp.rate;
        }
        """;

    // ---- FrameCountReplacement (fa7f328a) ----

    [Test]
    public void AMapLessPawn_UsesTheTimerForFrames()
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "FrameCountReplacement"));
        code.Set("Multiplayer", "Client", new object());
        code.Set("TickPatch", "Timer", 1234);

        Assert.That(code.Call("FrameCountReplacement", 99, Tracker(code, null)), Is.EqualTo(1234),
            "a carried, caravan or world pawn reads the tick timer, which is the same on every PC");
    }

    [Test]
    public void APawnOnAMap_UsesItsMapsEventCounter()
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "FrameCountReplacement"));
        code.Set("Multiplayer", "Client", new object());
        code.Set("TickPatch", "Timer", 1234);
        var map = MapWith(code, paused: false, eventCount: 56);

        Assert.That(code.Call("FrameCountReplacement", 99, Tracker(code, map)), Is.EqualTo(56));
    }

    [Test]
    public void ACarriedPawn_UsesItsHoldersMapEventCounter()
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "FrameCountReplacement"));
        code.Set("Multiplayer", "Client", new object());
        code.Set("TickPatch", "Timer", 1234);
        var map = MapWith(code, paused: false, eventCount: 56);

        Assert.That(code.Call("FrameCountReplacement", 99, Tracker(code, map, spawned: false)), Is.EqualTo(56));
    }

    [Test]
    public void WithoutAClient_FramesAreTheFrameCount()
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "FrameCountReplacement"));
        code.Set("TickPatch", "Timer", 1234);

        Assert.That(code.Call("FrameCountReplacement", 99, Tracker(code, null)), Is.EqualTo(99));
    }

    // ---- PausedFor ----

    private static ImplCompile.Compiled PausedFor(bool client = true, bool game = true)
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "PausedFor"));
        if (client) code.Set("Multiplayer", "Client", new object());
        if (game) code.Set("Multiplayer", "game", Activator.CreateInstance(code.Stub("MultiplayerGame")));
        return code;
    }

    private static bool Call(ImplCompile.Compiled code, bool vanillaPaused, object? mapHeld) =>
        (bool)code.Call("PausedFor", TickManager(code, vanillaPaused), Tracker(code, mapHeld))!;

    [Test]
    public void WithoutAClient_ReadsTheVanillaGetter()
    {
        var code = PausedFor(client: false);
        var map = MapWith(code, paused: false);

        Assert.That(Call(code, vanillaPaused: true, map), Is.True);
        Assert.That(Call(code, vanillaPaused: false, MapWith(code, paused: true)), Is.False);
    }

    [Test]
    public void WithoutAGame_ReadsTheVanillaGetter()
    {
        // StartJob runs while a map loads, before Multiplayer.game is set
        var code = PausedFor(game: false);

        Assert.That(Call(code, vanillaPaused: true, MapWith(code, paused: false)), Is.True);
        Assert.That(Call(code, vanillaPaused: false, null), Is.False);
    }

    [Test]
    public void APawnOnAPausedMap_IsPaused_WhateverTheViewedMap()
    {
        var code = PausedFor();

        Assert.That(Call(code, vanillaPaused: false, MapWith(code, paused: true)), Is.True);
    }

    [Test]
    public void APawnOnARunningMap_IsNotPaused()
    {
        var code = PausedFor();

        Assert.That(Call(code, vanillaPaused: true, MapWith(code, paused: false)), Is.False);
    }

    [Test]
    public void ACarriedPawn_ReadsItsHoldersMap()
    {
        var code = PausedFor();
        SetWorld(code, 1f);

        Assert.That((bool)code.Call("PausedFor", TickManager(code, false),
            Tracker(code, MapWith(code, paused: true), spawned: false))!, Is.True);
    }

    [TestCase(0f, true)]
    [TestCase(1f, false)]
    public void AMapLessPawn_ReadsTheWorldClock(float worldRate, bool paused)
    {
        var code = PausedFor();
        SetWorld(code, worldRate);

        Assert.That(Call(code, vanillaPaused: !paused, null), Is.EqualTo(paused));
    }

    // The world's DesiredTimeSpeed and ActualRateMultiplier read every map's time comp, so a map without one would throw
    // there. That state is not reached in play (MapSetup adds the comp before content generation, a load adds one to
    // every map); the vanilla getter answers, as before this patch.
    [TestCase(1f, true)]
    [TestCase(0f, false)]
    public void AMapWithoutTimeComp_ReadsTheVanillaGetter(float worldRate, bool vanillaPaused)
    {
        var code = PausedFor();
        SetWorld(code, worldRate);
        var map = Activator.CreateInstance(code.Stub("Map"))!;

        Assert.That(Call(code, vanillaPaused, map), Is.EqualTo(vanillaPaused));
    }

    [Test]
    public void WithoutAWorldTimeComp_ReadsTheVanillaGetter()
    {
        var code = PausedFor();

        Assert.That(Call(code, vanillaPaused: true, null), Is.True);
        Assert.That(Call(code, vanillaPaused: false, null), Is.False);
    }

    // ---- The transpiler ----

    [Test]
    public void TheTranspiler_ReplacesPausedOnce_AndLogsWhenTheCountDiffers()
    {
        var patch = ClientSource.Root(Source).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == PatchClass);
        var fields = patch.Members.OfType<FieldDeclarationSyntax>().Select(f => Squash(f.ToString())).ToList();
        Assert.That(fields, Does.Contain(
            "staticreadonlyMethodInfoPausedGetter=AccessTools.PropertyGetter(typeof(TickManager),nameof(TickManager.Paused));"));
        Assert.That(fields, Does.Contain(
            "staticreadonlyMethodInfoPausedForMethod=AccessTools.Method(typeof(JobTrackerStartFixFrames),nameof(PausedFor));"));

        var transpiler = ClientSource.Method(Source, PatchClass, "Transpiler");

        // The Paused call is replaced: the TickManager stays on the stack, the tracker is loaded, PausedFor is called,
        // and the loop goes on without yielding the vanilla getter call.
        var replace = transpiler.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "inst.Calls(PausedGetter)");
        var body = Squash(replace.Statement.ToString());
        Assert.That(body, Does.Contain("yieldreturnnewCodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(inst)"));
        Assert.That(body.IndexOf("OpCodes.Ldarg_0", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("yieldreturnnewCodeInstruction(OpCodes.Call,PausedForMethod);", StringComparison.Ordinal)));
        Assert.That(body, Does.Contain("pausedPatched++;"));
        Assert.That(body, Does.EndWith("continue;}"));
        Assert.That(body, Does.Not.Contain("yieldreturninst;"));

        var check = transpiler.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "pausedPatched!=1");
        Assert.That(ClientSource.Calls(check.Statement), Is.EqualTo(new[] { "Log.Error" }));
        Assert.That(transpiler.ToString(), Does.Not.Contain("throw "));

        // fa7f328a's frame count check stays
        Assert.That(transpiler.DescendantNodes().OfType<IfStatementSyntax>()
            .Count(i => Squash(i.Condition.ToString()) == "patched==0"), Is.EqualTo(1));
    }

    // ---- helpers ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static object TickManager(ImplCompile.Compiled code, bool paused)
    {
        var manager = Activator.CreateInstance(code.Stub("TickManager"))!;
        code.Stub("TickManager").GetField("Paused")!.SetValue(manager, paused);
        return manager;
    }

    // A spawned pawn has Map and MapHeld set to its map. A carried pawn has no Map and MapHeld is its holder's map; a
    // caravan or world pawn has neither.
    private static object Tracker(ImplCompile.Compiled code, object? mapHeld, bool spawned = true)
    {
        var tracker = Activator.CreateInstance(code.Stub("Pawn_JobTracker"))!;
        var pawn = code.Stub("Pawn_JobTracker").GetField("pawn")!.GetValue(tracker)!;
        code.Stub("Pawn").GetField("MapHeld")!.SetValue(pawn, mapHeld);
        code.Stub("Pawn").GetField("Map")!.SetValue(pawn, spawned ? mapHeld : null);
        return tracker;
    }

    private static object MapWith(ImplCompile.Compiled code, bool paused, int eventCount = 0)
    {
        var comp = Activator.CreateInstance(code.Stub("AsyncTimeComp"))!;
        code.Stub("AsyncTimeComp").GetField("Paused")!.SetValue(comp, paused);
        code.Stub("AsyncTimeComp").GetField("eventCount")!.SetValue(comp, eventCount);
        var map = Activator.CreateInstance(code.Stub("Map"))!;
        code.Stub("Map").GetField("comp")!.SetValue(map, comp);
        return map;
    }

    private static void SetWorld(ImplCompile.Compiled code, float rate)
    {
        var world = Activator.CreateInstance(code.Stub("AsyncWorldTimeComp"))!;
        code.Stub("AsyncWorldTimeComp").GetField("rate")!.SetValue(world, rate);
        var game = code.Field<object>("Multiplayer", "game");
        code.Stub("MultiplayerGame").GetField("asyncWorldTimeComp")!.SetValue(game, world);
    }
}
