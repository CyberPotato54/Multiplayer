using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// AsyncTimeComp.PreContext installs a map's clock, faction and Rand state and PostContext puts back what was there.
/// The brackets nest: a map-cached quest's TicksSinceAppeared or CleanupQuestParts read inside that map's own tick runs
/// SetContextForQuest, which opens the same map's bracket again. With one saved-clock field the inner PreContext saved
/// the map's clock over the outer one's world clock, and the outer PostContext then left the map's tick count in
/// TickManager.ticksGameInt, the clock every world-context reader sees (the A219 WMD report: +38,565 world ticks at
/// timer 37448 of WM1). The client cannot be referenced from this project, so the fixture takes PreContext, PostContext
/// and the fields they use out of the client's AsyncTimeComp.cs and compiles them with small stand-ins for the game.
/// </summary>
[TestFixture]
public class MapContextNestTest
{
    private const string CompSource = "AsyncTime/AsyncTimeComp.cs";
    private const int WorldClock = 224435;
    private const int MapOneClock = 263000;
    private const int MapTwoClock = 250000;

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheClientsMapBracket()
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new[]
        {
            CSharpSyntaxTree.ParseText(BracketUnderTest(), parse),
            CSharpSyntaxTree.ParseText(File.ReadAllText(CommonFile("ContextValueStack.cs")), parse),
            CSharpSyntaxTree.ParseText(GameStandIns, parse),
        };

        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "netstandard.dll" }
            .Select(f => MetadataReference.CreateFromFile(Path.Combine(frameworkDir, f)));

        var compilation = CSharpCompilation.Create("MapContextNestUnderTest", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));

        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(emit.Success, Is.True, string.Join("\n", errors));

        asm = Assembly.Load(image.ToArray());
    }

    [SetUp]
    public void FreshGame() => Probe("Reset");

    // ---- The clock ----

    [Test]
    public void NestedContextOnOneMap_LeavesTheWorldClockAsItWasBeforeTheOuterPreContext()
    {
        var map = NewMap(MapOneClock);

        Pre(map);
        Pre(map);
        Post(map);
        Post(map);

        Assert.That(Clock(), Is.EqualTo(WorldClock));
    }

    [Test]
    public void NestedContextOnOneMap_KeepsTheMapsClockInstalledUntilTheOuterPostContext()
    {
        var map = NewMap(MapOneClock);

        Pre(map);
        Pre(map);
        Assert.That(Clock(), Is.EqualTo(MapOneClock), "the inner bracket sees the map's clock");
        Post(map);
        Assert.That(Clock(), Is.EqualTo(MapOneClock), "the outer bracket still runs on the map's clock");
        Post(map);
    }

    [Test]
    public void ThreeDeepOnOneMap_LeavesTheWorldClockAsItWas()
    {
        var map = NewMap(MapOneClock);

        for (var i = 0; i < 3; i++) Pre(map);
        for (var i = 0; i < 3; i++) Post(map);

        Assert.That(Clock(), Is.EqualTo(WorldClock));
    }

    [Test]
    public void AnotherMapsContextInsideAMapContext_GivesTheOuterMapItsClockBack()
    {
        var one = NewMap(MapOneClock);
        var two = NewMap(MapTwoClock);

        Pre(one);
        Pre(two);
        Assert.That(Clock(), Is.EqualTo(MapTwoClock));
        Post(two);
        Assert.That(Clock(), Is.EqualTo(MapOneClock));
        Post(one);

        Assert.That(Clock(), Is.EqualTo(WorldClock));
    }

    [Test]
    public void OneMapInsideAnotherInsideTheFirst_LeavesTheWorldClockAsItWas()
    {
        var one = NewMap(MapOneClock);
        var two = NewMap(MapTwoClock);

        Pre(one);
        Pre(two);
        Pre(one);
        Assert.That(Clock(), Is.EqualTo(MapOneClock));
        Post(one);
        Assert.That(Clock(), Is.EqualTo(MapTwoClock));
        Post(two);
        Assert.That(Clock(), Is.EqualTo(MapOneClock));
        Post(one);

        Assert.That(Clock(), Is.EqualTo(WorldClock));
    }

    [Test]
    public void BracketsAfterANestedOne_StillRestoreTheWorldClock()
    {
        // A leftover saved clock from the nested pair would be given back by a later, unnested pair.
        var map = NewMap(MapOneClock);
        Pre(map);
        Pre(map);
        Post(map);
        Post(map);

        Probe("SetClock", WorldClock + 6);
        Pre(map);
        Post(map);

        Assert.That(Clock(), Is.EqualTo(WorldClock + 6));
    }

    // ---- Faction and Rand stay balanced ----

    [Test]
    public void NestedContextOnOneMap_PopsEveryFactionAndRandPushItMade()
    {
        var map = NewMap(MapOneClock);

        Pre(map);
        var factionsInOuter = Depth("FactionDepth");
        var randInOuter = Depth("RandDepth");
        Pre(map);
        Post(map);
        Assert.That(Depth("FactionDepth"), Is.EqualTo(factionsInOuter), "the inner bracket pops its own faction");
        Assert.That(Depth("RandDepth"), Is.EqualTo(randInOuter), "the inner bracket pops its own Rand state");
        Post(map);

        Assert.That(Depth("FactionDepth"), Is.EqualTo(0));
        Assert.That(Depth("RandDepth"), Is.EqualTo(0));
    }

    [Test]
    public void NestedContextOnOneMap_GivesTheOuterBracketItsRandStateBack()
    {
        var map = NewMap(MapOneClock);

        Pre(map);
        Probe("DrawRand");
        var outerState = Depth("RandState");
        Pre(map);
        Probe("DrawRand");
        Post(map);

        Assert.That(Depth("RandState"), Is.EqualTo(outerState));
        Post(map);
    }

    // ---- Wiring: the extraction finds the bracket the client runs ----

    [Test]
    public void TheFixtureTakesTheClientsPreContextPostContextAndTheirFields()
    {
        var root = ClientSource.Root(CompSource);
        var members = BracketMembers(root).Select(m => m switch
        {
            MethodDeclarationSyntax method => method.Identifier.Text,
            FieldDeclarationSyntax field => string.Join(",", field.Declaration.Variables.Select(v => v.Identifier.Text)),
            _ => m.Kind().ToString(),
        }).ToList();

        Assert.That(members, Does.Contain("PreContext"));
        Assert.That(members, Does.Contain("PostContext"));
        Assert.That(members, Does.Contain("map"));
        Assert.That(members, Does.Contain("randState"));
    }

    // ---- Driving the compiled bracket ----

    private object NewMap(int clock) => Probe("NewMap", clock)!;
    private void Pre(object comp) => comp.GetType().GetMethod("PreContext")!.Invoke(comp, null);
    private void Post(object comp) => comp.GetType().GetMethod("PostContext")!.Invoke(comp, null);
    private int Clock() => (int)Probe("Clock")!;
    private object Depth(string what) => Probe(what)!;

    private object? Probe(string method, params object?[] args) =>
        asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    private static string CommonFile(string name) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ClientSource.File(CompSource))!, "..", "..", "Common", name));

    // AsyncTimeComp's PreContext and PostContext, and every field of AsyncTimeComp that their bodies name.
    private static List<MemberDeclarationSyntax> BracketMembers(SyntaxNode root)
    {
        var type = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "AsyncTimeComp");
        var methods = type.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text is "PreContext" or "PostContext").ToList();
        Assert.That(methods, Has.Count.EqualTo(2), "one PreContext and one PostContext");

        var names = methods.SelectMany(m => m.DescendantNodes().OfType<IdentifierNameSyntax>())
            .Select(i => i.Identifier.Text).ToHashSet();
        var fields = type.Members.OfType<FieldDeclarationSyntax>()
            .Where(f => !f.Modifiers.Any(SyntaxKind.StaticKeyword))
            .Where(f => f.Declaration.Variables.Any(v => names.Contains(v.Identifier.Text)));

        return fields.Cast<MemberDeclarationSyntax>().Concat(methods).ToList();
    }

    private static string BracketUnderTest()
    {
        var members = BracketMembers(ClientSource.Root(CompSource)).Select(m => m.ToString());
        return
            "using Verse;\nusing RimWorld;\nusing Multiplayer.Common;\n" +
            "namespace Multiplayer.Client\n{\n    public partial class AsyncTimeComp\n    {\n" +
            string.Join("\n\n", members) +
            "\n    }\n}\n";
    }

    // Stand-ins for the game and client types the bracket reads, with a probe. The clock is TickManager.ticksGameInt,
    // and TimeSnapshot saves and installs it the way the client's SetMapTime.cs does.
    private const string GameStandIns =
        """
        using System.Collections.Generic;

        namespace RimWorld
        {
            public class Faction
            {
                public bool IsPlayer = true;
            }
        }

        namespace Verse
        {
            public struct SkyTarget { public float glow; }

            public class SkyManager
            {
                public float curSkyGlowInt;
                public SkyTarget CurrentSkyTarget() => new SkyTarget { glow = 1f };
            }

            public class Map
            {
                public int clock;
                public RimWorld.Faction ParentFaction = new RimWorld.Faction();
                public SkyManager skyManager = new SkyManager();
            }

            public static class Rand
            {
                public static Stack<ulong> stateStack = new Stack<ulong>();
                public static ulong StateCompressed;
                public static void PushState() => stateStack.Push(StateCompressed);
                public static void PopState() => StateCompressed = stateStack.Pop();
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static GameComp GameComp = new GameComp();
                public static WorldComp WorldComp = new WorldComp();
            }

            public class GameComp { public bool multifaction = true; }
            public class WorldComp { public RimWorld.Faction spectatorFaction = new RimWorld.Faction { IsPlayer = false }; }

            public static class FactionExtensions
            {
                public static Stack<RimWorld.Faction> pushed = new Stack<RimWorld.Faction>();
                public static void PushFaction(this Verse.Map map, RimWorld.Faction f, bool force = false) => pushed.Push(f);
                public static void PopFaction(this Verse.Map map) => pushed.Pop();
            }

            public struct TimeSnapshot
            {
                public int ticks;

                public void Set() => Probe.Game.clock = ticks;

                public static TimeSnapshot? GetAndSetFromMap(Verse.Map map)
                {
                    if (map == null) return null;
                    var prev = new TimeSnapshot { ticks = Probe.Game.clock };
                    Probe.Game.clock = map.clock;
                    return prev;
                }
            }

            public partial class AsyncTimeComp { }
        }

        namespace Probe
        {
            public static class Game
            {
                public static int clock;

                public static void Reset()
                {
                    clock = 224435;
                    Verse.Rand.stateStack.Clear();
                    Verse.Rand.StateCompressed = 17;
                    global::Multiplayer.Client.FactionExtensions.pushed.Clear();
                }

                public static void SetClock(int value) => clock = value;
                public static int Clock() => clock;
                public static int FactionDepth() => global::Multiplayer.Client.FactionExtensions.pushed.Count;
                public static int RandDepth() => Verse.Rand.stateStack.Count;
                public static ulong RandState() => Verse.Rand.StateCompressed;
                public static void DrawRand() => Verse.Rand.StateCompressed = Verse.Rand.StateCompressed * 31 + 7;

                public static global::Multiplayer.Client.AsyncTimeComp NewMap(int mapClock)
                {
                    var comp = new global::Multiplayer.Client.AsyncTimeComp();
                    comp.map = new Verse.Map { clock = mapClock };
                    comp.randState = (ulong)mapClock;
                    return comp;
                }
            }
        }
        """;
}
