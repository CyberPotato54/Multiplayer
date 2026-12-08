using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Tests;

/// <summary>
/// F1 (v0.1.3 DLC clocks): the helpers ClockStamps gained for the Anomaly timers. A selective replacement of the tick read
/// that feeds named fields, the static form (GenTicks.TicksGame), the field read replacement, and a world clock that does
/// not throw before the game exists. The helper is compiled from the client file next to stand-ins and driven by
/// reflection, as RitualObligationClockTest does.
/// </summary>
[TestFixture]
public class ClockStampsFeedingTest
{
    private const string StampsFile = "AsyncTime/ClockStamps.cs";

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
        public class Anomaly
        {
            public int lastLevelChangeTick;
            public int fireLevelIncidentTick;
            public int otherTick;
            public int Read() { return 5; }
            public static int Colony(Anomaly a) { return a.otherTick; }
        }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, StampsFile, "ClockStamps");

    private static CodeInstruction TicksRead(AnomalyStubCode code) =>
        new(OpCodes.Callvirt, code.Type("TickManager").GetProperty("TicksGame")!.GetGetMethod()!);

    private static CodeInstruction GenRead(AnomalyStubCode code) =>
        new(OpCodes.Call, code.Type("GenTicks").GetProperty("TicksGame")!.GetGetMethod()!);

    private static FieldInfo Field(AnomalyStubCode code, string name) => code.Type("Anomaly").GetField(name)!;

    private static CodeInstruction Store(AnomalyStubCode code, string name) => new(OpCodes.Stfld, Field(code, name));

    private static MethodInfo Clock(AnomalyStubCode code, params Type[] args) =>
        code.Type("ClockStamps").GetMethod("WorldClock", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
            null, args, null)!;

    private static List<string> Errors(AnomalyStubCode code) => code.Get<List<string>>("Log", "errors");

    // The shape of GameComponent_Anomaly.Notify_LevelChanged: the stamp of lastLevelChangeTick, the stamp of
    // fireLevelIncidentTick, and a third read that goes into incidentQueue.Add and a ret.
    private static List<CodeInstruction> LevelChangedBody(AnomalyStubCode code, out List<CodeInstruction> reads)
    {
        var first = TicksRead(code);
        var second = TicksRead(code);
        var third = TicksRead(code);
        reads = [first, second, third];
        return
        [
            new(OpCodes.Ldarg_0), new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), first, Store(code, "lastLevelChangeTick"),
            new(OpCodes.Ldarg_0), new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), second, new(OpCodes.Conv_R4),
            new(OpCodes.Ldc_R4, 2500f), new(OpCodes.Mul), new(OpCodes.Conv_I4), Store(code, "fireLevelIncidentTick"),
            new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), third, new(OpCodes.Callvirt, code.Type("Anomaly").GetMethod("Read")!),
            new(OpCodes.Ret),
        ];
    }

    private static List<CodeInstruction> Feed(AnomalyStubCode code, List<CodeInstruction> body, string patch, int reads, int replaced,
        params string[] fields) =>
        ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceTicksGameFeeding", body, patch, reads, replaced,
            fields.Select(f => Field(code, f)).ToList())!).ToList();

    private static void SetClocks(AnomalyStubCode code, int map, int world)
    {
        code.Get<object>("Find", "TickManager").GetType().GetField("ticks")!.SetValue(code.Get<object>("Find", "TickManager"), map);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("asyncWorldTimeComp")!.GetValue(game)!;
        comp.GetType().GetField("worldTicks")!.SetValue(comp, world);
    }

    // ---- ReplaceTicksGameFeeding ----

    [Test]
    public void Feeding_ReplacesTheTwoReadsThatFeedTheNamedFields_AndLeavesTheThird()
    {
        var code = Code();
        var body = LevelChangedBody(code, out var reads);
        var label = new Label();
        reads[1].labels.Add(label);
        var worldClock = Clock(code, code.Type("TickManager"));

        var result = Feed(code, body, "Notify_LevelChanged", 3, 2, "lastLevelChangeTick", "fireLevelIncidentTick");

        Assert.That(result, Has.Count.EqualTo(body.Count));
        Assert.That(reads[0].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(reads[0].operand, Is.SameAs(worldClock));
        Assert.That(reads[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(reads[1].operand, Is.SameAs(worldClock));
        Assert.That(reads[1].labels, Is.EqualTo(new[] { label }), "a label of a replaced instruction stays");
        Assert.That(reads[2].opcode, Is.EqualTo(OpCodes.Callvirt), "the read that goes into Add is not touched");
        Assert.That(Errors(code), Is.Empty);
    }

    [Test]
    public void Feeding_WrongReadCount_LogsOneErrorNamingThePatchAndTheNumbers_AndChangesNothing()
    {
        var code = Code();
        var body = LevelChangedBody(code, out var reads);
        body.Insert(0, TicksRead(code)); // a fourth read

        var result = Feed(code, body, "Notify_LevelChanged", 3, 2, "lastLevelChangeTick", "fireLevelIncidentTick");

        Assert.That(result.Count(i => i.opcode == OpCodes.Callvirt && i.operand is MethodInfo { Name: "get_TicksGame" }), Is.EqualTo(4));
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("Notify_LevelChanged").And.Contain("expected 3 TicksGame reads").And.Contain("found 4 reads"));
    }

    [Test]
    public void Feeding_WrongReplacedCount_LogsOneError_AndChangesNothing()
    {
        var code = Code();
        var body = LevelChangedBody(code, out var reads);

        // The body feeds only one of the two named fields.
        var result = Feed(code, body, "Notify_LevelChanged", 3, 2, "lastLevelChangeTick", "otherTick");

        Assert.That(reads.All(r => r.opcode == OpCodes.Callvirt), Is.True, "nothing replaced");
        Assert.That(result, Has.Count.EqualTo(body.Count));
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("Notify_LevelChanged").And.Contain("of which 2 feed").And.Contain("found 3 reads of which 1"));
    }

    [Test]
    public void Feeding_ASearchStopsAtARet_SoALaterStoreDoesNotCountForAnEarlierRead()
    {
        var code = Code();
        var read = TicksRead(code);
        var body = new List<CodeInstruction>
        {
            new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), read, new(OpCodes.Pop), new(OpCodes.Ret),
            new(OpCodes.Ldarg_0), new(OpCodes.Ldc_I4_0), Store(code, "lastLevelChangeTick"), new(OpCodes.Ret),
        };

        Feed(code, body, "Stub", 1, 1, "lastLevelChangeTick");

        Assert.That(read.opcode, Is.EqualTo(OpCodes.Callvirt));
        Assert.That(Errors(code), Has.Count.EqualTo(1));
    }

    [Test]
    public void FeedingWithAClockPerField_GivesEachFieldItsOwnReplacement()
    {
        var code = Code();
        var body = LevelChangedBody(code, out var reads);
        var world = Clock(code, code.Type("TickManager"));
        // The overload that takes a clock for each field: here lastLevelChangeTick gets the world clock, the other field none.
        var clockOf = code.Type("ClockStamps").GetMethod("ReplaceTicksGameFeedingWith",
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
            null, [typeof(IEnumerable<CodeInstruction>), typeof(string), typeof(int), typeof(int),
                typeof(Func<,>).MakeGenericType(typeof(FieldInfo), typeof(MethodInfo))], null);
        Assert.That(clockOf, Is.Not.Null, "an overload with a clock chosen per field");
        Func<FieldInfo, MethodInfo?> pick = f => f.Name == "lastLevelChangeTick" ? world : null;

        var result = ((IEnumerable<CodeInstruction>)clockOf!.Invoke(null, [body, "Stub", 3, 1, pick])!).ToList();

        Assert.That(result, Has.Count.EqualTo(body.Count));
        Assert.That(reads[0].operand, Is.SameAs(world));
        Assert.That(reads[1].opcode, Is.EqualTo(OpCodes.Callvirt), "no clock for fireLevelIncidentTick here");
        Assert.That(Errors(code), Is.Empty);
    }

    // ---- ReplaceGenTicksGame ----

    [Test]
    public void GenTicks_TheStaticRead_BecomesTheWorldClockWithNoArgument_AndKeepsItsLabel()
    {
        var code = Code();
        var read = GenRead(code);
        var label = new Label();
        read.labels.Add(label);
        var body = new List<CodeInstruction> { read, new(OpCodes.Ldc_I4, 300), new(OpCodes.Add), new(OpCodes.Pop), new(OpCodes.Ret) };

        var result = ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceGenTicksGame", body, "TriggerGrayPall", 1)!).ToList();

        Assert.That(result, Has.Count.EqualTo(5));
        Assert.That(result[0].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[0].operand, Is.SameAs(Clock(code)), "WorldClock() has no argument, like the static read");
        Assert.That(result[0].labels, Is.EqualTo(new[] { label }));
        Assert.That(Errors(code), Is.Empty);
    }

    [Test]
    public void GenTicks_WrongCount_LogsOneError_AndChangesNothing()
    {
        var code = Code();
        var body = new List<CodeInstruction> { GenRead(code), GenRead(code), new(OpCodes.Ret) };

        var result = ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceGenTicksGame", body, "TriggerGrayPall", 1)!).ToList();

        Assert.That(result.All(i => i.opcode != OpCodes.Call || i.operand is not MethodInfo { Name: "WorldClock" }), Is.True);
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("TriggerGrayPall").And.Contain("expected 1").And.Contain("found 2"));
    }

    // ---- ReplaceFieldRead ----

    [Test]
    public void FieldRead_BecomesACallWithTheInstanceOnTheStack()
    {
        var code = Code();
        var read = new CodeInstruction(OpCodes.Ldfld, Field(code, "otherTick"));
        var label = new Label();
        read.labels.Add(label);
        var body = new List<CodeInstruction> { new(OpCodes.Ldarg_0), read, new(OpCodes.Pop), new(OpCodes.Ret) };
        var replacement = code.Type("Anomaly").GetMethod("Colony")!;

        var result = ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceFieldRead", body, "Reader",
            Field(code, "otherTick"), replacement, 1)!).ToList();

        Assert.That(result, Has.Count.EqualTo(4));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[1].operand, Is.SameAs(replacement));
        Assert.That(result[1].labels, Is.EqualTo(new[] { label }));
        Assert.That(Errors(code), Is.Empty);
    }

    [Test]
    public void FieldRead_WrongCount_LogsOneError_AndChangesNothing()
    {
        var code = Code();
        var body = new List<CodeInstruction> { new(OpCodes.Ldarg_0), new(OpCodes.Ldfld, Field(code, "lastLevelChangeTick")), new(OpCodes.Ret) };

        var result = ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceFieldRead", body, "Reader",
            Field(code, "otherTick"), code.Type("Anomaly").GetMethod("Colony")!, 1)!).ToList();

        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Ldfld));
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("Reader").And.Contain("expected 1").And.Contain("found 0"));
    }

    // ---- WorldClock ----

    [Test]
    public void WorldClock_NoArgument_IsTheWorldsWithAsyncTime()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(70000));
    }

    [Test]
    public void WorldClock_InsideTheWorldsSingleTick_IsOneMore_AsTheTickManagerFormIs()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        code.Set("AsyncWorldTimeComp", "inWorldDoSingleTick", true);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(70001));
    }

    [Test]
    public void WorldClock_BeforeTheGameExists_IsTheGameClock_AndDoesNotThrow()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        code.Set("Multiplayer", "game", null);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(900));
    }

    [Test]
    public void WorldClock_WithAGameButNoWorldTimeComp_IsTheGameClock()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        var game = code.Get<object>("Multiplayer", "game");
        game.GetType().GetField("asyncWorldTimeComp")!.SetValue(game, null);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(900));
    }

    [Test]
    public void WorldClock_WithAGameButNoGameComp_IsTheGameClock()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        var game = code.Get<object>("Multiplayer", "game");
        game.GetType().GetField("gameComp")!.SetValue(game, null);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(900));
    }

    [Test]
    public void WorldClock_WithoutAsyncTime_IsTheGameClock()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, false);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(900));
        Assert.That(code.Call("ClockStamps", "WorldClock", code.Get<object>("Find", "TickManager")), Is.EqualTo(900));
    }

    [Test]
    public void WorldClock_WithoutAClient_IsTheGameClock()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        code.Set("Multiplayer", "Client", null);
        Assert.That(code.Call("ClockStamps", "WorldClock"), Is.EqualTo(900));
    }

    [Test]
    public void ReplaceTicksGameWith_ANullClock_LogsItsOwnMessage_NotTheCountMessage()
    {
        var code = Code();
        var body = new List<CodeInstruction> { new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), TicksRead(code), new(OpCodes.Ret) };

        var result = ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceTicksGameWith", body, "Patch X", 1, null)!).ToList();

        Assert.That(result, Has.Count.EqualTo(3));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Callvirt), "nothing is replaced");
        var errors = Errors(code);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("Patch X").And.Contain("no replacement clock").And.Not.Contain("expected"));
    }

    [Test]
    public void TheNewHelpers_AreInTheClientFile_AndTheK2MembersAreStillThere()
    {
        var names = ClientSource.Methods(StampsFile, "ClockStamps").Select(m => m.Identifier.Text).ToList();
        Assert.That(names, Does.Contain("ReplaceTicksGame").And.Contain("ReplaceTicksGameFeeding").And.Contain("ReplaceTicksGameFeedingWith")
            .And.Contain("ReplaceGenTicksGame").And.Contain("ReplaceFieldRead").And.Contain("WorldClock"));
    }
}
