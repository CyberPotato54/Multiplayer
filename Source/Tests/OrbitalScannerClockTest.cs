using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// ODY-9 (v0.1.3 DLC small items): the orbital scanner's signal is stamped with the world clock in the world tick and
/// awaited on the scanner map's clock. The postfix of ReceiveSignal moves the stamp onto the map clock by the same
/// remaining time. The patch class is compiled from the client file next to stand-ins and the real ClockStamp rule.
/// </summary>
[TestFixture]
public class OrbitalScannerClockTest
{
    private const string File = "Patches/OrbitalScannerClock.cs";

    private const string Stubs = """
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public class AsyncTimeComp { public int mapTicks; }
        public class Map { public AsyncTimeComp comp = new AsyncTimeComp(); }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Map map) { return map.comp; } }
        public class Thing { public Map Map; }
        public class CompOrbitalScanner { private int locateSignalTick = -1; public Thing parent = new Thing(); }
        public class MultiplayerGameComp { public bool asyncTime = true; }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static MultiplayerGameComp GameComp = new MultiplayerGameComp();
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class Driver
        {
            public static CompOrbitalScanner Scanner(int stamp, int mapClock, bool onAMap = true)
            {
                var scanner = new CompOrbitalScanner();
                typeof(CompOrbitalScanner).GetField("locateSignalTick", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scanner, stamp);
                if (onAMap) { scanner.parent.Map = new Map(); scanner.parent.Map.comp.mapTicks = mapClock; }
                return scanner;
            }
            public static int Stamp(CompOrbitalScanner scanner) { return (int)typeof(CompOrbitalScanner).GetField("locateSignalTick", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(scanner); }
            public static void SetContext(int ticks) { Find.TickManager.ticks = ticks; }
        }
        """;

    // The real rule, without its namespace line
    private static string RealRule() =>
        string.Join("\n", System.IO.File.ReadAllLines(ClientSource.CommonFile("Multifaction/ClockStamp.cs"))
            .Where(l => !l.StartsWith("namespace ")));

    private static AnomalyStubCode Code() =>
        AnomalyStubCode.Classes(Stubs + "\n" + RealRule(), File, "OrbitalScannerClock");

    private static int Run(AnomalyStubCode code, int stamp, int context, int mapClock, bool onAMap = true)
    {
        var scanner = code.Call("Driver", "Scanner", stamp, mapClock, onAMap);
        code.Call("Driver", "SetContext", context);
        code.Call("OrbitalScannerClock", "Postfix", scanner);
        return (int)code.Call("Driver", "Stamp", scanner)!;
    }

    [Test]
    public void InTheWorldTick_TheStampMovesToTheMapsClock() =>
        Assert.That(Run(Code(), stamp: 70000 + 500000, context: 70000, mapClock: 900), Is.EqualTo(900 + 500000));

    [Test]
    public void InAMapCommand_BothClocksAgreeAndNothingMoves() =>
        Assert.That(Run(Code(), stamp: 900 + 500000, context: 900, mapClock: 900), Is.EqualTo(900 + 500000));

    [Test]
    public void AnUnsetStamp_StaysUnset() =>
        Assert.That(Run(Code(), stamp: -1, context: 70000, mapClock: 900), Is.EqualTo(-1));

    [Test]
    public void WithoutAsyncTime_NothingChanges()
    {
        var code = Code();
        var comp = code.Get<object>("Multiplayer", "GameComp");
        comp.GetType().GetField("asyncTime")!.SetValue(comp, false);
        Assert.That(Run(code, stamp: 570000, context: 70000, mapClock: 900), Is.EqualTo(570000));
    }

    [Test]
    public void WithoutAClient_NothingChanges()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        code.Set("Multiplayer", "GameComp", null);
        Assert.That(Run(code, stamp: 570000, context: 70000, mapClock: 900), Is.EqualTo(570000));
    }

    [Test]
    public void AScannerOnNoMap_IsLeftAlone() =>
        Assert.That(Run(Code(), stamp: 570000, context: 70000, mapClock: 900, onAMap: false), Is.EqualTo(570000));

    [Test]
    public void ThePatch_IsAPostfixOnReceiveSignal_AndIsOffWhenTheFieldIsMissing()
    {
        var patch = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "OrbitalScannerClock");
        var attribute = string.Concat(patch.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(attribute, Is.EqualTo("[HarmonyPatch(typeof(CompOrbitalScanner),nameof(CompOrbitalScanner.ReceiveSignal))]"));

        var methods = patch.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
        Assert.That(methods, Does.Contain("Postfix").And.Contain("Prepare"));
        Assert.That(methods, Does.Not.Contain("Prefix").And.Not.Contain("Transpiler"));

        var prepare = string.Concat(ClientSource.Method(File, "OrbitalScannerClock", "Prepare").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(prepare, Does.Contain("AccessTools.Field(typeof(CompOrbitalScanner),StampField)!=null").And.Contain("Log.Error").And.Contain("returnfalse;"));
        Assert.That(patch.ToString(), Does.Contain("locateSignalTick"));
    }
}
