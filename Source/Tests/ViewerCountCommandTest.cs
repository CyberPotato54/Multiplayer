using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// The real client PlayerCount handler (AsyncWorldTimeComp.ApplyPlayerCount) compiled against small stand-ins for the game
// types (Find.Maps, the map's and the world's time comp), as DeterminismPicksTest does for other client methods, and run
// on the commands the server really relays. Plus the wiring pins for the sync window: a PlayerCount command adds nothing
// to it (ExecuteCmd's finally) and the report after a join skips the arbiter.
[TestFixture]
public class ViewerCountCommandTest
{
    private const string Stubs = """
        using System.Linq;
        using Multiplayer.Common;
        namespace Multiplayer.Client {
        public class AsyncTimeComp
        {
            public int CurrentPlayerCount;
            public int IncreasePlayerCount() => CurrentPlayerCount += 1;
            public int DecreasePlayerCount() => CurrentPlayerCount = Math.Max(0, CurrentPlayerCount - 1);
        }
        public class Map { public int uniqueID; public AsyncTimeComp time = new AsyncTimeComp(); }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Map map) => map.time; }
        public static class Find { public static List<Map> Maps = new List<Map>(); }
        public class AsyncWorldTimeComp { public int CurrentPlayerCount; }
        public static class Multiplayer { public static AsyncWorldTimeComp AsyncWorldTime = new AsyncWorldTimeComp(); }
        public static class VTRSync { public const int WorldMapId = -2; }
        public static class MpLog { public static void Debug(string s) { } }
        }
        """;

    private sealed class Compiled(Assembly assembly)
    {
        private Type Stub(string name) => assembly.GetType("Multiplayer.Client." + name)!;

        public void Apply(byte[] data) => Stub("Impl").GetMethod("ApplyPlayerCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new ByteReader(data)]);

        public void SetMaps(params int[] ids)
        {
            var maps = (System.Collections.IList)Stub("Find").GetField("Maps")!.GetValue(null)!;
            maps.Clear();
            foreach (var id in ids)
            {
                var map = Activator.CreateInstance(Stub("Map"))!;
                Stub("Map").GetField("uniqueID")!.SetValue(map, id);
                maps.Add(map);
            }
        }

        public int Map(int id)
        {
            foreach (var map in (System.Collections.IList)Stub("Find").GetField("Maps")!.GetValue(null)!)
                if ((int)Stub("Map").GetField("uniqueID")!.GetValue(map)! == id)
                    return (int)Stub("AsyncTimeComp").GetField("CurrentPlayerCount")!.GetValue(Stub("Map").GetField("time")!.GetValue(map))!;
            return -99;
        }

        public int World() => (int)Stub("AsyncWorldTimeComp").GetField("CurrentPlayerCount")!.GetValue(
            Stub("Multiplayer").GetField("AsyncWorldTime")!.GetValue(null))!;
    }

    private static Compiled CompileHandler()
    {
        var method = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ApplyPlayerCount");
        var source = "using System;\nusing System.Collections.Generic;\n" + Stubs +
                     $"\nnamespace Multiplayer.Client {{ public static class Impl {{\n{method.WithAttributeLists(default).ToFullString()}\n}} }}\n";
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("ViewerStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True,
            string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        stream.Position = 0;
        var code = new Compiled(new AssemblyLoadContext(null, true).LoadFromStream(stream));
        code.SetMaps(0, 1);
        return code;
    }

    [Test]
    public void TheRealHandler_AppliesTheBaselineAndTheMoves_AsTheServerRelaysThem()
    {
        var code = CompileHandler();
        // A baseline for two viewers (A on map 0, C on the world), then B reports map 1, then A moves 0 -> 1.
        foreach (var payload in ViewerBaseline.Payloads([(0, 0), (2, ViewerBaseline.WorldMapId)])) code.Apply(payload);
        code.Apply(ViewerBaseline.Transition(ViewerBaseline.NoMapId, 1));
        code.Apply(ViewerBaseline.Transition(0, 1));

        Assert.That(code.Map(0), Is.EqualTo(0));
        Assert.That(code.Map(1), Is.EqualTo(2));
        Assert.That(code.World(), Is.EqualTo(1));
    }

    [Test]
    public void TheRealHandler_IgnoresAMapThatIsGone_AndNeverGoesBelowZeroOnAMap()
    {
        var code = CompileHandler();

        code.Apply(ViewerBaseline.Transition(0, 7)); // leave map 0 (at 0), enter a map that is not there
        code.Apply(ViewerBaseline.Transition(7, 1));

        Assert.That(code.Map(0), Is.EqualTo(0));
        Assert.That(code.Map(1), Is.EqualTo(1));
    }

    [Test]
    public void TheWorldCount_NeverGoesBelowZero()
    {
        var code = CompileHandler();

        code.Apply(ViewerBaseline.Transition(ViewerBaseline.WorldMapId, 0)); // a leave with no matching enter

        Assert.That(code.World(), Is.EqualTo(0));
    }

    [Test]
    public void ExecuteCmd_RecordsNoCommandRandomState_ForAPlayerCountCommand()
    {
        var body = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ExecuteCmd").ToString();
        var gate = body.IndexOf("ViewerBaseline.RecordsCommandRandomState(cmdType)", StringComparison.Ordinal);
        var add = body.IndexOf("Multiplayer.game.sync.TryAddCommandRandomState(randState)", StringComparison.Ordinal);

        Assert.That(gate, Is.GreaterThan(-1));
        Assert.That(add, Is.GreaterThan(gate), "the one add in the finally sits behind the gate");
        Assert.That(body.Substring(gate, add - gate), Does.Not.Contain(";"), "the gate is the condition of that add");
        Assert.That(body, Does.Contain("ApplyPlayerCount(data)"));
        Assert.That(body.Split("TryAddCommandRandomState").Length, Is.EqualTo(2), "no other add for a world command");
    }

    [Test]
    public void ThePlayerCountHandler_DrawsNoRandomNumbers_AndTouchesNoSyncedState()
    {
        var text = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ApplyPlayerCount").ToString();

        Assert.That(text, Does.Not.Contain("Rand."));
        Assert.That(text, Does.Not.Contain("Multiplayer.game.sync"));
        Assert.That(text, Does.Not.Contain("ReaderLog"));
    }

    [Test]
    public void TheReportAfterAJoin_IsSkippedForTheArbiter_SoAMapNoHumanWatchesIsNotCounted()
    {
        var body = ClientSource.Method("Patches/VTRSyncPatch.cs", "VTRSync", "ReportViewAfterJoin").ToString();
        var guard = body.IndexOf("Multiplayer.arbiterInstance", StringComparison.Ordinal);
        var send = body.IndexOf("SendCommand", StringComparison.Ordinal);

        Assert.That(guard, Is.GreaterThan(-1));
        Assert.That(guard, Is.LessThan(send));
    }
}
