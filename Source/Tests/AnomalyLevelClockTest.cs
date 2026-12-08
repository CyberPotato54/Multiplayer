using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// ANO-9, A1 (v0.1.3 DLC clocks): the monolith's level timers are stamped on the world clock, the clock their judge reads in
/// the world tick. The client file is compiled next to stand-ins of the game's classes, and the transpilers are applied to a
/// stand-in with the shape of the game's methods (checked against the IL of game 1.6.4871) by Harmony, as the mod does.
/// </summary>
[TestFixture]
public class AnomalyLevelClockTest
{
    private const string PatchFile = "Patches/AnomalyLevelClock.cs";

    private static readonly string[] PatchClasses =
    [
        "AnomalyLevelClock", "AnomalyLevelChangedClock", "AnomalyLastLevelReadClock", "AnomalyGrayPallStampClock",
        "AnomalyHarbingerSpawnedClock", "AnomalyHarbingerDiedClock",
    ];

    private const string Stubs = """
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public static class GenTicks { public static int TicksGame { get { return Find.TickManager.TicksGame; } } }
        public class AsyncWorldTimeComp { public int worldTicks; public static bool inWorldDoSingleTick; }
        public class MultiplayerGameComp { public bool asyncTime = true; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); public AsyncWorldTimeComp asyncWorldTimeComp = new AsyncWorldTimeComp(); }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static MultiplayerGame game = new MultiplayerGame();
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public class IncidentQueue { public List<int> fireTicks = new List<int>(); public bool Add(string def, int fireTick, object parms) { fireTicks.Add(fireTick); return true; } }
        public class GameComponent_Anomaly
        {
            public int lastLevelChangeTick = -99999;
            public int fireLevelIncidentTick = -99999;
            public int fireGrayPallTick = -99999;
            public int nextHarbingerTreeCheckTick = 0;
            public IncidentQueue incidentQueue = new IncidentQueue();
            public float delay = 1000f;

            public void Notify_LevelChanged(bool silent = false)
            {
                lastLevelChangeTick = Find.TickManager.TicksGame;
                if (!silent)
                {
                    fireLevelIncidentTick = (int)((float)Find.TickManager.TicksGame + delay);
                }
                incidentQueue.Add("VoidCuriosity", Find.TickManager.TicksGame + 500, null);
            }

            public int TicksSinceLastLevelChange { get { return Find.TickManager.TicksGame - lastLevelChangeTick; } }
            public void TriggerGrayPall() { fireGrayPallTick = GenTicks.TicksGame + 300; }
            public void Notify_HarbingerTreeSpawned() { nextHarbingerTreeCheckTick = (int)((float)Find.TickManager.TicksGame + 60000f); }
            public void Notify_HarbingerTreeDied() { nextHarbingerTreeCheckTick = (int)((float)Find.TickManager.TicksGame + 480000f); }
        }
        """;

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(Stubs,
        ("AsyncTime/ClockStamps.cs", ["ClockStamps"]), (PatchFile, PatchClasses));

    private static List<string> Errors(AnomalyStubCode code) => code.Get<List<string>>("Log", "errors");

    private static void SetClocks(AnomalyStubCode code, int map, int world, bool asyncTime = true)
    {
        code.Get<object>("Find", "TickManager").GetType().GetField("ticks")!.SetValue(code.Get<object>("Find", "TickManager"), map);
        var game = code.Get<object>("Multiplayer", "game");
        var worldComp = game.GetType().GetField("asyncWorldTimeComp")!.GetValue(game)!;
        worldComp.GetType().GetField("worldTicks")!.SetValue(worldComp, world);
        var gameComp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        gameComp.GetType().GetField("asyncTime")!.SetValue(gameComp, asyncTime);
    }

    private static object NewAnomaly(AnomalyStubCode code) => Activator.CreateInstance(code.Type("GameComponent_Anomaly"))!;

    private static T Read<T>(object anomaly, string field) => (T)anomaly.GetType().GetField(field)!.GetValue(anomaly)!;

    private static MethodInfo Target(AnomalyStubCode code, string method) =>
        code.Type("GameComponent_Anomaly").GetMethod(method, Any)!;

    private static MethodInfo Transpiler(AnomalyStubCode code, string patchClass) =>
        code.Type(patchClass).GetMethod("Transpiler", Any)!;

    // Patches the stand-in's method with the transpiler of a patch class, as Harmony does in the game.
    private static void Patch(AnomalyStubCode code, Harmony harmony, string method, string patchClass, bool property = false)
    {
        var original = property ? code.Type("GameComponent_Anomaly").GetProperty(method, Any)!.GetGetMethod(true)! : Target(code, method);
        harmony.Patch(original, transpiler: new HarmonyMethod(Transpiler(code, patchClass)));
    }

    private static Harmony PatchAll(AnomalyStubCode code)
    {
        var harmony = new Harmony("tests.anomaly-level-clock." + Guid.NewGuid().ToString("N"));
        Patch(code, harmony, "Notify_LevelChanged", "AnomalyLevelChangedClock");
        Patch(code, harmony, "TicksSinceLastLevelChange", "AnomalyLastLevelReadClock", property: true);
        Patch(code, harmony, "TriggerGrayPall", "AnomalyGrayPallStampClock");
        Patch(code, harmony, "Notify_HarbingerTreeSpawned", "AnomalyHarbingerSpawnedClock");
        Patch(code, harmony, "Notify_HarbingerTreeDied", "AnomalyHarbingerDiedClock");
        return harmony;
    }

    // ---- the stamps, by behaviour ----

    [Test]
    public void TheLevelIncidentAndTheLastLevelStamp_TakeTheWorldClock_AndTheQueueEntryStaysOnTheMapClock()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);

            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]);

            Assert.That(Read<int>(anomaly, "fireLevelIncidentTick"), Is.EqualTo(70000 + 1000), "the delay counts on the world clock");
            Assert.That(Read<int>(anomaly, "lastLevelChangeTick"), Is.EqualTo(70000));
            var queue = Read<object>(anomaly, "incidentQueue");
            Assert.That((List<int>)queue.GetType().GetField("fireTicks")!.GetValue(queue)!, Is.EqualTo(new[] { 900 + 500 }),
                "the VoidCuriosity entry keeps the clock in force; IncidentQueueAddOnMapClock moves it");
            Assert.That(Errors(code), Is.Empty);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void ASilentLevelChange_StampsOnlyTheLastLevel()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);

            Target(code, "Notify_LevelChanged").Invoke(anomaly, [true]);

            Assert.That(Read<int>(anomaly, "fireLevelIncidentTick"), Is.EqualTo(-99999));
            Assert.That(Read<int>(anomaly, "lastLevelChangeTick"), Is.EqualTo(70000));
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheWorldsOwnTick_StampsWhatItsJudgeReads_OneMoreThanTheCounter()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 70001, world: 70000);
            code.Set("AsyncWorldTimeComp", "inWorldDoSingleTick", true);
            var anomaly = NewAnomaly(code);

            Target(code, "TriggerGrayPall").Invoke(anomaly, []);
            Target(code, "Notify_HarbingerTreeSpawned").Invoke(anomaly, []);

            Assert.That(Read<int>(anomaly, "fireGrayPallTick"), Is.EqualTo(70001 + 300));
            Assert.That(Read<int>(anomaly, "nextHarbingerTreeCheckTick"), Is.EqualTo(70001 + 60000));
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheGrayPallStamp_AndTheHarbingerNotices_TakeTheWorldClock()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);

            Target(code, "TriggerGrayPall").Invoke(anomaly, []);
            Assert.That(Read<int>(anomaly, "fireGrayPallTick"), Is.EqualTo(70000 + 300));

            Target(code, "Notify_HarbingerTreeSpawned").Invoke(anomaly, []);
            Assert.That(Read<int>(anomaly, "nextHarbingerTreeCheckTick"), Is.EqualTo(70000 + 60000));

            Target(code, "Notify_HarbingerTreeDied").Invoke(anomaly, []);
            Assert.That(Read<int>(anomaly, "nextHarbingerTreeCheckTick"), Is.EqualTo(70000 + 480000));
            Assert.That(Errors(code), Is.Empty);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheAlertAndMusicRead_TicksSinceLastLevelChange_OnTheClockItIsWrittenOn()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);
            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]);

            // 100 world ticks later, viewed under a map whose clock is far behind
            SetClocks(code, map: 1000, world: 70100);
            var since = (int)code.Type("GameComponent_Anomaly").GetProperty("TicksSinceLastLevelChange")!.GetValue(anomaly)!;

            Assert.That(since, Is.EqualTo(100), "not 1000 - 70000");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void WithoutAsyncTime_EveryStampIsTheGameClock_AsInVanilla()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: 900, world: 70000, asyncTime: false);
            var anomaly = NewAnomaly(code);

            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]);
            Target(code, "TriggerGrayPall").Invoke(anomaly, []);
            Target(code, "Notify_HarbingerTreeDied").Invoke(anomaly, []);

            Assert.That(Read<int>(anomaly, "lastLevelChangeTick"), Is.EqualTo(900));
            Assert.That(Read<int>(anomaly, "fireLevelIncidentTick"), Is.EqualTo(1900));
            Assert.That(Read<int>(anomaly, "fireGrayPallTick"), Is.EqualTo(1200));
            Assert.That(Read<int>(anomaly, "nextHarbingerTreeCheckTick"), Is.EqualTo(900 + 480000));
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- the lifetime of the level incident, on a map far behind and far ahead of the world ----

    // The judge of GameComponent_Anomaly.GameComponentTick: in the world tick, TicksGame = counter + 1 > fireLevelIncidentTick.
    // From the stamp's moment, the number of world ticks until the first one where that is true.
    private static int WorldTicksUntilFired(int stamp, int worldNow) => stamp - worldNow;

    [TestCase(900, 3_600_000, 1000, "behind by a year")]
    [TestCase(3_600_900, 70000, 1000, "ahead by a year")]
    [TestCase(70000, 70000, 1000, "level with the world")]
    public void TheLevelIncident_WaitsItsDelayInWorldTicks_WhateverTheMapClockIs(int map, int world, int delay, string why)
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            SetClocks(code, map: map, world: world);
            var anomaly = NewAnomaly(code);

            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]);

            Assert.That(WorldTicksUntilFired(Read<int>(anomaly, "fireLevelIncidentTick"), world), Is.EqualTo(delay), why);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- the pair of lastLevelChangeTick ----

    [Test]
    public void IfTheGetterIsNotReplaced_TheLastLevelStampStaysOnTheGameClock_ButTheLevelIncidentStillMoves()
    {
        var code = Code();
        var harmony = new Harmony("tests.anomaly-level-clock." + Guid.NewGuid().ToString("N"));
        try
        {
            Patch(code, harmony, "Notify_LevelChanged", "AnomalyLevelChangedClock");
            // The getter's transpiler meets a body that is not the game's: no read.
            var bad = new List<CodeInstruction> { new(OpCodes.Ldc_I4_0), new(OpCodes.Ret) };
            ((IEnumerable<CodeInstruction>)Transpiler(code, "AnomalyLastLevelReadClock").Invoke(null, [bad])!).ToList();

            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);
            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]);

            Assert.That(Read<int>(anomaly, "lastLevelChangeTick"), Is.EqualTo(900), "written and read on the same clock, the game's");
            Assert.That(Read<int>(anomaly, "fireLevelIncidentTick"), Is.EqualTo(71000), "its judge is untouched and on the world clock");
            Assert.That(Errors(code), Has.Count.EqualTo(1));
            Assert.That(Errors(code)[0], Does.Contain("TicksSinceLastLevelChange").And.Contain("found 0"));
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void IfNotifyLevelChangedIsNotReplaced_TheGetterReadsTheGameClockToo()
    {
        var code = Code();
        var harmony = new Harmony("tests.anomaly-level-clock." + Guid.NewGuid().ToString("N"));
        try
        {
            Patch(code, harmony, "TicksSinceLastLevelChange", "AnomalyLastLevelReadClock", property: true);
            var bad = new List<CodeInstruction> { new(OpCodes.Ldc_I4_0), new(OpCodes.Ret) };
            ((IEnumerable<CodeInstruction>)Transpiler(code, "AnomalyLevelChangedClock").Invoke(null, [bad])!).ToList();

            SetClocks(code, map: 900, world: 70000);
            var anomaly = NewAnomaly(code);
            Target(code, "Notify_LevelChanged").Invoke(anomaly, [false]); // unpatched: the game's stamps
            SetClocks(code, map: 1000, world: 70100);
            var since = (int)code.Type("GameComponent_Anomaly").GetProperty("TicksSinceLastLevelChange")!.GetValue(anomaly)!;

            Assert.That(since, Is.EqualTo(100), "map clock minus a map clock stamp");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheFlags_FollowTheLastRun_OfEachTranspiler()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            Assert.That(code.Get<bool>("AnomalyLevelClock", "LevelChangedApplied"), Is.True);
            Assert.That(code.Get<bool>("AnomalyLevelClock", "SinceReadApplied"), Is.True);

            // Harmony runs the transpiler again on the original body when another patch lands; a run on a changed body clears the flag.
            var bad = new List<CodeInstruction> { new(OpCodes.Ldc_I4_0), new(OpCodes.Ret) };
            ((IEnumerable<CodeInstruction>)Transpiler(code, "AnomalyLevelChangedClock").Invoke(null, [bad])!).ToList();
            Assert.That(code.Get<bool>("AnomalyLevelClock", "LevelChangedApplied"), Is.False);
            Assert.That(code.Get<bool>("AnomalyLevelClock", "SinceReadApplied"), Is.True);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- failing loudly and changing nothing ----

    [TestCase("AnomalyLevelChangedClock", "Notify_LevelChanged")]
    [TestCase("AnomalyLastLevelReadClock", "TicksSinceLastLevelChange")]
    [TestCase("AnomalyGrayPallStampClock", "TriggerGrayPall")]
    [TestCase("AnomalyHarbingerSpawnedClock", "Notify_HarbingerTreeSpawned")]
    [TestCase("AnomalyHarbingerDiedClock", "Notify_HarbingerTreeDied")]
    public void ABodyWithADifferentCount_LogsOneErrorNamingThePatch_AndChangesNothing(string patchClass, string method)
    {
        var code = Code();
        var body = new List<CodeInstruction> { new(OpCodes.Ldc_I4_0), new(OpCodes.Pop), new(OpCodes.Ret) };

        var result = ((IEnumerable<CodeInstruction>)Transpiler(code, patchClass).Invoke(null, [body])!).ToList();

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Ldc_I4_0, OpCodes.Pop, OpCodes.Ret }));
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("AnomalyLevelClock").And.Contain(method));
    }

    [Test]
    public void AMissingTarget_LogsOneError_AndThePatchIsNotApplied()
    {
        var code = Code();

        var applied = (bool)code.Call("AnomalyLevelClock", "Prepare", null, "AnomalyLevelClock (x)")!;

        Assert.That(applied, Is.False);
        Assert.That(Errors(code), Has.Count.EqualTo(1));
        Assert.That(Errors(code)[0], Does.Contain("AnomalyLevelClock (x)").And.Contain("not found"));
    }

    [Test]
    public void AFoundTarget_IsKeptOutOfInlining()
    {
        var code = Code();

        var applied = (bool)code.Call("AnomalyLevelClock", "Prepare", Target(code, "TriggerGrayPall"), "p")!;

        Assert.That(applied, Is.True);
        Assert.That(code.Get<List<string>>("MpUtil", "kept"), Is.EqualTo(new[] { "TriggerGrayPall" }));
    }

    // ---- what the file patches ----

    [Test]
    public void ThePatches_TargetTheFiveMethods_AndNeverGameComponentTick()
    {
        var root = ClientSource.Root(PatchFile);
        var targets = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() is "AccessTools.Method" or "AccessTools.PropertyGetter")
            .Select(i => string.Concat(i.ArgumentList.Arguments[1].ToString().Where(c => !char.IsWhiteSpace(c))))
            .Where(a => !a.StartsWith("nameof(AnomalyLevelClock.") && !a.StartsWith("nameof(ClockStamps."))
            .ToList();

        Assert.That(targets, Is.EquivalentTo(new[]
        {
            "\"Notify_LevelChanged\"", "nameof(GameComponent_Anomaly.TicksSinceLastLevelChange)", "\"TriggerGrayPall\"",
            "nameof(GameComponent_Anomaly.Notify_HarbingerTreeSpawned)", "nameof(GameComponent_Anomaly.Notify_HarbingerTreeDied)",
        }));
        Assert.That(targets.Any(t => t.Contains("GameComponentTick")), Is.False);
    }

    [Test]
    public void NotifyLevelChanged_ExpectsThreeReadsAndTwoReplaced_TheOtherFourExpectOne()
    {
        var text = string.Concat(File.ReadAllText(ClientSource.File(PatchFile)).Where(c => !char.IsWhiteSpace(c)));
        Assert.That(text, Does.Contain("ReplaceTicksGameFeedingWith(insts,Name,3,2,"));
        Assert.That(text, Does.Contain("ReplaceTicksGameWith(insts,Name,1,pairClock)"));
        Assert.That(text, Does.Contain("ReplaceGenTicksGame(insts,Name,1)"));
        Assert.That(text.Split("ReplaceTicksGame(insts,Name,1)").Length - 1, Is.EqualTo(2));
    }

    [Test]
    public void EveryPatch_ChecksItsTargetInPrepare_AndKeepsItOutOfInlining()
    {
        foreach (var patch in PatchClasses.Skip(1))
        {
            var prepare = string.Concat(ClientSource.Method(PatchFile, patch, "Prepare").ToString().Where(c => !char.IsWhiteSpace(c)));
            Assert.That(prepare, Does.Contain("AnomalyLevelClock.Prepare(TargetMethod(),Name)"), patch);
        }

        var shared = string.Concat(ClientSource.Method(PatchFile, "AnomalyLevelClock", "Prepare").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(shared, Does.Contain("MpUtil.MarkNoInlining(target)"));
    }
}
