using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IDEO-3 (v0.1.3 DLC small items): a funeral or corpse ritual obligation is made in a map's tick or a command, so the
/// constructor stamped a map clock, and Precept_Ritual.Tick judges the nine days on the world clock. The constructor of
/// RitualObligation with four arguments takes its stamp from the world clock when the game runs with async time. The
/// helper (ClockStamps) is compiled from the client file next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class RitualObligationClockTest
{
    private const string StampsFile = "AsyncTime/ClockStamps.cs";
    private const string PatchFile = "Patches/RitualObligationClock.cs";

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
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, StampsFile, "ClockStamps");

    private static CodeInstruction Read(AnomalyStubCode code) =>
        new(OpCodes.Callvirt, code.Type("TickManager").GetProperty("TicksGame")!.GetGetMethod()!);

    private static List<CodeInstruction> Transpile(AnomalyStubCode code, List<CodeInstruction> body, string patch, int expected) =>
        ((IEnumerable<CodeInstruction>)code.Call("ClockStamps", "ReplaceTicksGame", body, patch, expected)!).ToList();

    private static void SetClocks(AnomalyStubCode code, int map, int world)
    {
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, map);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("asyncWorldTimeComp")!.GetValue(game)!;
        comp.GetType().GetField("worldTicks")!.SetValue(comp, world);
    }

    [Test]
    public void TheOneRead_BecomesTheWorldClock_AndKeepsItsLabel()
    {
        var code = Code();
        var read = Read(code);
        var label = new Label();
        read.labels.Add(label);
        var body = new List<CodeInstruction>
        {
            new(OpCodes.Ldsfld, code.Type("Find").GetField("TickManager")!), read, new(OpCodes.Pop), new(OpCodes.Ret),
        };
        var worldClock = code.Type("ClockStamps").GetMethod("WorldClock",
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, [code.Type("TickManager")], null)!;

        var result = Transpile(code, body, "RitualObligationClock", 1);

        Assert.That(result, Has.Count.EqualTo(4));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[1].operand, Is.SameAs(worldClock));
        Assert.That(result[1].labels, Is.EqualTo(new[] { label }));
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);
    }

    [Test]
    public void NoRead_LogsOneErrorNamingThePatch_AndChangesNothing()
    {
        var code = Code();
        var body = new List<CodeInstruction> { new(OpCodes.Nop), new(OpCodes.Ret) };

        var result = Transpile(code, body, "RitualObligationClock", 1);

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Nop, OpCodes.Ret }));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("RitualObligationClock").And.Contain("found 0"));
    }

    [Test]
    public void TwoReadsWhereOneIsExpected_LogsOneError_AndChangesNothing()
    {
        var code = Code();
        var body = new List<CodeInstruction> { Read(code), Read(code), new(OpCodes.Ret) };

        var result = Transpile(code, body, "RitualObligationClock", 1);

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Callvirt, OpCodes.Callvirt, OpCodes.Ret }));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("found 2"));
    }

    [Test]
    public void WorldClock_IsTheWorldsWithAsyncTime()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        Assert.That(code.Call("ClockStamps", "WorldClock", code.Get<object>("Find", "TickManager")), Is.EqualTo(70000));
    }

    // Inside the world's DoSingleTick the game has counted the tick (TicksGame) and the comp has not yet (worldTicks), so the
    // clock the world's judge reads there is one more than worldTicks. A stamp made there and a stamp made between ticks
    // must both be on the judge's clock, so an obligation lives its vanilla length.
    [Test]
    public void WorldClock_InsideTheWorldsSingleTick_IsOneMoreThanWorldTicks_TheClockTheJudgeReads()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        code.Set("AsyncWorldTimeComp", "inWorldDoSingleTick", true);
        Assert.That(code.Call("ClockStamps", "WorldClock", code.Get<object>("Find", "TickManager")), Is.EqualTo(70001));
    }

    [Test]
    public void StampAndJudge_ReadTheSameClock_InTheWorldTick_AndBetweenTicks()
    {
        // World tick number k reads TicksGame = start + k (the game counts first), and the comp's worldTicks is start + k
        // after it. A stamp made inside tick k and one made after it (in a map tick or a command) are both start + k, the value
        // the judge read at tick k, so each lives 540000 ticks and is removed by the judge that reads stamp + 540001.
        const int start = 70000;
        const int k = 25;
        var inTick = Code();
        SetClocks(inTick, 900, start + k - 1);
        inTick.Set("AsyncWorldTimeComp", "inWorldDoSingleTick", true);
        var madeInTheTick = (int)inTick.Call("ClockStamps", "WorldClock", inTick.Get<object>("Find", "TickManager"))!;

        var between = Code();
        SetClocks(between, 900, start + k);
        var madeBetween = (int)between.Call("ClockStamps", "WorldClock", between.Get<object>("Find", "TickManager"))!;

        Assert.That(madeInTheTick, Is.EqualTo(start + k), "the judge's TicksGame at tick k");
        Assert.That(madeBetween, Is.EqualTo(start + k));
        int RemovedAtTick(int stamp) => Enumerable.Range(1, 600000).First(t => stamp + 540000 - (start + t) < 0);
        Assert.That(RemovedAtTick(madeInTheTick) - k, Is.EqualTo(540001));
        Assert.That(RemovedAtTick(madeBetween) - k, Is.EqualTo(540001));
    }

    [Test]
    public void TheWorldTick_RaisesTheFlagOnlyAroundDoSingleTick()
    {
        var tick = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "Tick");
        var statements = tick.DescendantNodes().OfType<StatementSyntax>().Where(s => s is ExpressionStatementSyntax)
            .Select(s => string.Concat(s.ToString().Where(c => !char.IsWhiteSpace(c)))).ToList();
        var raise = statements.IndexOf("inWorldDoSingleTick=true;");
        var single = statements.IndexOf("Find.TickManager.DoSingleTick();");
        var drop = statements.IndexOf("inWorldDoSingleTick=false;");
        var count = statements.IndexOf("worldTicks++;");

        Assert.That(raise, Is.GreaterThanOrEqualTo(0));
        Assert.That(single, Is.GreaterThan(raise));
        Assert.That(drop, Is.GreaterThan(single));
        Assert.That(count, Is.GreaterThan(drop));
        Assert.That(statements.LastIndexOf("inWorldDoSingleTick=false;"), Is.GreaterThan(count), "the finally resets it as well");
    }

    [Test]
    public void WorldClock_IsTheGameClockWithoutAsyncTime()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, false);
        Assert.That(code.Call("ClockStamps", "WorldClock", code.Get<object>("Find", "TickManager")), Is.EqualTo(900));
    }

    [Test]
    public void WorldClock_IsTheGameClockWithoutAClient()
    {
        var code = Code();
        SetClocks(code, 900, 70000);
        code.Set("Multiplayer", "Client", null);
        code.Set("Multiplayer", "game", null);
        Assert.That(code.Call("ClockStamps", "WorldClock", code.Get<object>("Find", "TickManager")), Is.EqualTo(900));
    }

    [Test]
    public void ThePatch_TargetsTheFourArgumentConstructor_AndExpectsOneRead()
    {
        var root = ClientSource.Root(PatchFile);
        var patch = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "RitualObligationClock");
        var attribute = string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(attribute, Does.Contain("typeof(RitualObligation)").And.Contain("MethodType.Constructor"));
        Assert.That(attribute, Does.Contain("typeof(Precept_Ritual),typeof(TargetInfo),typeof(TargetInfo),typeof(TargetInfo)"));

        var transpiler = ClientSource.Method(PatchFile, "RitualObligationClock", "Transpiler");
        var body = string.Concat(transpiler.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(body, Does.Contain("ClockStamps.ReplaceTicksGame(").And.Contain(",1)"));
    }
}
