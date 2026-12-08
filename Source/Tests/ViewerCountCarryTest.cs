using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Tests;

// The real ViewerCountCarry (the whole class, from the client source) compiled against small stand-ins for the game
// types, and run through a reload: counts captured, the game "reloads" (every count back to 0, as a loaded game has it),
// the deferred action that LongEventHandler runs after the load. A reload inside a running game carries the counts; the
// reload before a game is hosted (HostUtil.CreateGameData) carries nothing, so a host that was built from a replay or a
// multiplayer save starts at 0 as the new server's records (-1) and a joiner do.
[TestFixture]
public class ViewerCountCarryTest
{
    private const string Stubs = """
        namespace Verse {
        public class Map { public int uniqueID; public Multiplayer.Client.AsyncTimeComp time = new Multiplayer.Client.AsyncTimeComp(); }
        public static class Find { public static List<Map> Maps = new List<Map>(); }
        public static class LongEventHandler
        {
            public static List<Action> Deferred = new List<Action>();
            public static void ExecuteWhenFinished(Action action) => Deferred.Add(action);
        }
        }
        namespace Multiplayer.Client {
        public class AsyncTimeComp
        {
            public int CurrentPlayerCount;
            public void RestorePlayerCount(int count) => CurrentPlayerCount = count;
        }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Verse.Map map) => map.time; }
        public class AsyncWorldTimeComp
        {
            public int CurrentPlayerCount;
            public void RestorePlayerCount(int count) => CurrentPlayerCount = count;
        }
        public static class Multiplayer { public static AsyncWorldTimeComp AsyncWorldTime = new AsyncWorldTimeComp(); }
        }
        namespace Multiplayer.Client.Util { public static class MpLog { public static void Debug(string s) { } } }
        """;

    private sealed class Compiled(Assembly assembly)
    {
        private Type T(string name) => assembly.GetType(name)!;

        public void SetCounts(int world, params (int Map, int Count)[] maps)
        {
            var list = (System.Collections.IList)T("Verse.Find").GetField("Maps")!.GetValue(null)!;
            list.Clear();
            foreach (var (id, count) in maps)
            {
                var map = Activator.CreateInstance(T("Verse.Map"))!;
                T("Verse.Map").GetField("uniqueID")!.SetValue(map, id);
                SetPlayerCount(T("Verse.Map").GetField("time")!.GetValue(map)!, count);
                list.Add(map);
            }

            SetPlayerCount(T("Multiplayer.Client.Multiplayer").GetField("AsyncWorldTime")!.GetValue(null)!, world);
        }

        private static void SetPlayerCount(object comp, int count) =>
            comp.GetType().GetField("CurrentPlayerCount")!.SetValue(comp, count);

        // The game after a load: new comps, every count 0.
        public void Reload()
        {
            var maps = ((System.Collections.IList)T("Verse.Find").GetField("Maps")!.GetValue(null)!).Cast<object>().ToList();
            foreach (var map in maps)
                SetPlayerCount(T("Verse.Map").GetField("time")!.GetValue(map)!, 0);
            SetPlayerCount(T("Multiplayer.Client.Multiplayer").GetField("AsyncWorldTime")!.GetValue(null)!, 0);
        }

        public object Capture(bool carry) => T("Multiplayer.Client.ViewerCountCarry").GetMethod("Capture")!.Invoke(null, [carry])!;

        public void RestoreAfterLoad(object carry)
        {
            carry.GetType().GetMethod("RestoreAfterLoad")!.Invoke(carry, null);
            // What LongEventHandler runs after the long event.
            var deferred = (List<Action>)T("Verse.LongEventHandler").GetField("Deferred")!.GetValue(null)!;
            foreach (var action in deferred.ToList()) action();
            deferred.Clear();
        }

        public int Map(int id) => (int)T("Verse.Map").GetField("time")!.FieldType.GetField("CurrentPlayerCount")!.GetValue(
            T("Verse.Map").GetField("time")!.GetValue(((System.Collections.IList)T("Verse.Find").GetField("Maps")!.GetValue(null)!)
                .Cast<object>().First(m => (int)T("Verse.Map").GetField("uniqueID")!.GetValue(m)! == id)))!;

        public int World() => (int)T("Multiplayer.Client.AsyncWorldTimeComp").GetField("CurrentPlayerCount")!.GetValue(
            T("Multiplayer.Client.Multiplayer").GetField("AsyncWorldTime")!.GetValue(null))!;
    }

    private static Compiled Compile()
    {
        // The stand-ins go after the real file, whose usings must come first.
        var source = "using System;\nusing System.Collections.Generic;\n" +
                     File.ReadAllText(ClientSource.File("AsyncTime/ViewerCountCarry.cs")) + "\n" + Stubs;
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("CarryStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        return new Compiled(new AssemblyLoadContext(null, true).LoadFromStream(stream));
    }

    [Test]
    public void AReloadInARunningGame_PutsTheCountsBack_AfterTheLoad()
    {
        var code = Compile();
        code.SetCounts(1, (0, 2), (1, 1));

        var carry = code.Capture(true);
        code.Reload();
        Assert.That((code.World(), code.Map(0), code.Map(1)), Is.EqualTo((0, 0, 0)), "a load starts at 0");
        code.RestoreAfterLoad(carry);

        Assert.That((code.World(), code.Map(0), code.Map(1)), Is.EqualTo((1, 2, 1)));
    }

    [Test]
    public void TheReloadBeforeHosting_PutsNothingBack_SoTheHostStartsAtZero()
    {
        var code = Compile();
        // What a replay built: counts the new server's records (-1 for every player) do not hold.
        code.SetCounts(1, (0, 2), (1, 1));

        var carry = code.Capture(false);
        code.Reload();
        code.RestoreAfterLoad(carry);

        Assert.That((code.World(), code.Map(0), code.Map(1)), Is.EqualTo((0, 0, 0)));
    }
}
