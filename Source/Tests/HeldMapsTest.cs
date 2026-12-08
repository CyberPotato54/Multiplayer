using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// Held colonies and quests (design 6). <c>HeldMaps</c> reads the server's offline holds from the saved visit link record
/// (<c>VisitLinkState.HeldMaps</c>, written by map speed commands only), so every PC sees the same holds at every tick.
/// The behaviour tests compile the client's HeldMaps.cs with stand-ins and the real <c>VisitLinkState</c>; the wiring tests
/// read the HELD-b pickers and the HELD-c prefix through their syntax.
/// </summary>
[TestFixture]
public class HeldMapsTest
{
    private const string HeldFile = "Factions/HeldMaps.cs";
    private const string Wiring = "Wiring";

    private static Assembly? compiled;

    // Compiled on first use, so the wiring tests run even when the file does not compile against the stand-ins.
    // Common's SortedSet<> resolves through the System facade.
    private static Assembly Asm => compiled ??= ClientCompile.Compile("HeldMapsUnderTest", [HeldFile], StandIns,
        typeof(VisitLinkState).Assembly.Location,
        Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.dll"));

    [SetUp]
    public void FreshGame()
    {
        // The wiring tests read the syntax tree only and must not need the compiled file
        if (TestContext.CurrentContext.Test.Properties["Category"].Contains(Wiring)) return;
        Call("Reset");

        // The once-per-map-and-def log memory is static in the compiled file; each test starts with it empty
        var logged = Asm.GetType("Multiplayer.Client.Factions.HeldMaps")!
            .GetField("logged", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        logged.GetType().GetMethod("Clear")!.Invoke(logged, null);
    }

    // ---- IsHeld ----

    [Test]
    public void IsHeld_TheMapsIdInHeldMaps()
    {
        Call("Hold", 5);

        Assert.That(IsHeld(Call("NewMap", 5)), Is.True);
        Assert.That(IsHeld(Call("NewMap", 6)), Is.False);
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public void IsHeld_FalseWithoutMultifactionOrAsyncTime(bool multifaction, bool asyncTime)
    {
        Call("Hold", 5);
        Call("SetFlags", multifaction, asyncTime);

        Assert.That(IsHeld(Call("NewMap", 5)), Is.False);
    }

    [Test]
    public void IsHeld_FalseAtTheMainMenu()
    {
        Call("Hold", 5);
        var map = Call("NewMap", 5);

        Call("RemoveClient");
        Assert.That(IsHeld(map), Is.False);

        Call("Reset");
        Call("RemoveGame");
        Assert.That(IsHeld(map), Is.False);
    }

    [Test]
    public void IsHeld_FalseForANullMap()
    {
        Call("Hold", 5);

        Assert.That(IsHeld(null), Is.False);
    }

    // ---- SkipsWorldIncident (HELD-c) ----

    [Test]
    public void SkipsWorldIncident_OnlyInTheWorldTick()
    {
        Call("Hold", 5);

        Assert.That(Skips("RaidEnemy", Call("NewMap", 5)), Is.False);
    }

    [Test]
    public void SkipsWorldIncident_OnlyForAHeldMapTarget()
    {
        Call("Hold", 5);
        Call("SetTickingWorld", true);

        Assert.That(Skips("RaidEnemy", Call("NewWorldTarget")), Is.False);
        Assert.That(Skips("RaidEnemy", Call("NewMap", 6)), Is.False);
        Assert.That(Call("Logged"), Is.EqualTo(0));
    }

    [Test]
    public void SkipsWorldIncident_HeldMapInTheWorldTick_LogsOncePerMapAndDef()
    {
        Call("Hold", 5);
        Call("SetTickingWorld", true);
        var map = Call("NewMap", 5);

        Assert.That(Skips("RaidEnemy", map), Is.True);
        Assert.That(Skips("RaidEnemy", map), Is.True);
        Assert.That(Call("Logged"), Is.EqualTo(1));

        Assert.That(Skips("ShipChunkDrop", map), Is.True);
        Assert.That(Call("Logged"), Is.EqualTo(2));
    }

    [Test]
    public void SkipsWorldIncident_AHeldCaravanInTheWorldTick_IsDropped_AndLogsOncePerCaravanAndDef()
    {
        Call("HoldCaravan", 0);
        var caravan = Call("NewCaravan", 0);

        Assert.That(Skips("RaidEnemy", caravan), Is.False, "not in the world tick");

        Call("SetTickingWorld", true);
        Assert.That(Skips("RaidEnemy", caravan), Is.True);
        Assert.That(Skips("RaidEnemy", caravan), Is.True);
        Assert.That(Call("Logged"), Is.EqualTo(1));
        Assert.That(Skips("ShipChunkDrop", caravan), Is.True);
        Assert.That(Call("Logged"), Is.EqualTo(2));
    }

    [Test]
    public void SkipsWorldIncident_ACaravanThatIsNotHeld_IsLeftAlone_AndItsKeyDoesNotMeetAMapKey()
    {
        Call("Hold", 0);
        Call("HoldCaravan", 1);
        Call("SetTickingWorld", true);

        Assert.That(Skips("RaidEnemy", Call("NewCaravan", 0)), Is.False);
        Assert.That(Skips("RaidEnemy", Call("NewMap", 0)), Is.True);
        Assert.That(Skips("RaidEnemy", Call("NewCaravan", 1)), Is.True);
        Assert.That(Call("Logged"), Is.EqualTo(2), "map 0 and caravan 1 are two keys");
    }

    // ---- HELD-b wiring: the map pickers (design 6.2 rule 2) ----

    private const string PickersFile = "Factions/HeldMapQuestPatches.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> PatchAttributes(string patchClass) =>
        ClientSource.Root(PickersFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == patchClass)
            .AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToList();

    private static string PickerBody(string patchClass, string method) =>
        Squash(ClientSource.Method(PickersFile, patchClass, method).Body!.ToString());

    [Test, Category(Wiring)]
    public void TheNodeFilter_PostfixesIsAcceptableMap_AndOnlyTurnsTrueToFalse()
    {
        Assert.That(PatchAttributes("QuestNodeGetMap_NotHeld"),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(QuestNode_GetMap),nameof(QuestNode_GetMap.IsAcceptableMap))" }));
        Assert.That(PickerBody("QuestNodeGetMap_NotHeld", "Postfix"),
            Is.EqualTo("{if(__result&&HeldMaps.IsHeld(map))__result=false;}"));
    }

    [Test, Category(Wiring)]
    public void TheGetMapFilter_PostfixesTheValidatorLocalFunction()
    {
        Assert.That(PatchAttributes("QuestGenGetMap_Validator_NotHeld"), Is.EqualTo(new[] { "HarmonyPatch" }));
        Assert.That(Squash(ClientSource.Method(PickersFile, "QuestGenGetMap_Validator_NotHeld", "TargetMethod").ToString()),
            Does.Contain("MpMethodUtil.GetLocalFunc(typeof(QuestGen_Get),nameof(QuestGen_Get.GetMap),localFunc:\"Validator\")"));

        var postfix = ClientSource.Method(PickersFile, "QuestGenGetMap_Validator_NotHeld", "Postfix");
        Assert.That(Squash(postfix.ParameterList.ToString()), Is.EqualTo("(Mapm,refbool__result)"));
        Assert.That(Squash(postfix.Body!.ToString()), Is.EqualTo("{if(__result&&HeldMaps.IsHeld(m))__result=false;}"));
    }

    [Test, Category(Wiring)]
    public void TheGetMapFallback_ReplacesOnlyAHeldResult()
    {
        Assert.That(PatchAttributes("QuestGenGetMap_Fallback_NotHeld"),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(QuestGen_Get),nameof(QuestGen_Get.GetMap))" }));

        var body = PickerBody("QuestGenGetMap_Fallback_NotHeld", "Postfix");
        Assert.That(body, Does.StartWith("{if(HeldMaps.IsHeld(__result))"));
        Assert.That(body, Does.Contain("x.IsPlayerHome&&!HeldMaps.IsHeld(x)"));
    }

    [Test, Category(Wiring)]
    public void ThePickers_ReadNoLocalState()
    {
        var text = ClientSource.Root(PickersFile).ToFullString();

        foreach (var local in new[] { "OfPlayer", "RealPlayerFaction", "CurrentMap", "Rand." })
            Assert.That(text, Does.Not.Contain(local), local);
    }

    // ---- HELD-c wiring: the world tick's TryExecute prefix (design 6.2 rule 3) ----

    private const string StorytellerFile = "AsyncTime/StorytellerPatches.cs";

    [Test, Category(Wiring)]
    public void TheExecutePrefix_DropsBeforeItEntersTheContext()
    {
        var prefix = ClientSource.Method(StorytellerFile, "MapContextIncidentExecute", "Prefix");
        var statements = prefix.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));
        Assert.That(Squash(prefix.ParameterList.ToString()),
            Is.EqualTo("(IncidentWorker__instance,IncidentParmsparms,refMap__state,refbool__result)"));
        Assert.That(statements[0], Is.EqualTo("if(HeldMaps.SkipsWorldIncident(__instance.def,parms)){__result=false;returnfalse;}"));

        var enter = statements.FindIndex(s => s.Contains("AsyncTimeComp.tickingMap=map;"));
        Assert.That(enter, Is.GreaterThan(0), "the context is entered only after the drop check");
        Assert.That(statements[^1], Is.EqualTo("returntrue;"));
    }

    // The drop never sets __state, so the finalizer pops nothing on a drop.
    [Test, Category(Wiring)]
    public void TheExecuteFinalizer_IsUnchanged()
    {
        var finalizer = ClientSource.Method(StorytellerFile, "MapContextIncidentExecute", "Finalizer");

        Assert.That(Squash(finalizer.ToString()), Is.EqualTo(
            "staticvoidFinalizer(Map__state){if(__state!=null){__state.AsyncTime().PostContext();AsyncTimeComp.tickingMap=null;}}"));
    }

    // The design drops at execution only: DefaultParmsNow keeps entering the held map's context as at f1efeada.
    [Test, Category(Wiring)]
    public void TheParmsPrefix_IsUnchanged()
    {
        var prefix = ClientSource.Method(StorytellerFile, "MapContextIncidentParms", "Prefix");

        Assert.That(Squash(prefix.ToString()), Is.EqualTo(
            "staticvoidPrefix(IIncidentTargettarget,refMap__state){//Thismayberunninginsideacontextalreadyif(AsyncTimeComp.tickingMap!=null)return;" +
            "if(AsyncWorldTimeComp.tickingWorld&&targetisMapmap){AsyncTimeComp.tickingMap=map;map.AsyncTime().PreContext();__state=map;}}"));
    }

    // ---- Driving the compiled file ----

    private static bool IsHeld(object? map) =>
        (bool)Asm.GetType("Multiplayer.Client.Factions.HeldMaps")!.GetMethod("IsHeld")!.Invoke(null, [map])!;

    private static bool Skips(string defName, object? target) =>
        (bool)Asm.GetType("Multiplayer.Client.Factions.HeldMaps")!.GetMethod("SkipsWorldIncident")!
            .Invoke(null, [Call("NewDef", defName), Call("NewParms", target)])!;

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for the game and client types HeldMaps.cs reads. The visit link record is the real VisitLinkState.
    private const string StandIns =
        """
        using System.Collections.Generic;

        namespace RimWorld
        {
            public interface IIncidentTarget { }
            public class IncidentDef { public string defName; }
            public class IncidentParms { public IIncidentTarget target; }
        }

        namespace Verse
        {
            public class Map : RimWorld.IIncidentTarget { public int uniqueID; }
        }

        namespace RimWorld.Planet
        {
            public class Caravan : RimWorld.IIncidentTarget { public int ID; }
        }

        namespace Multiplayer.Client.Factions
        {
            // The hold of a caravan is tested with HeldCaravanRule; here only that SkipsWorldIncident asks it.
            public static class HeldCaravans
            {
                public static HashSet<int> held = new HashSet<int>();
                public static bool IsHeld(RimWorld.Planet.Caravan c) => held.Contains(c.ID);
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static MultiplayerGame game;
            }

            public class MultiplayerGame
            {
                public Comp.MultiplayerGameComp gameComp;
                public MultiplayerWorldComp worldComp;
            }

            public class MultiplayerWorldComp { public VisitLinkComp visitLinks = new VisitLinkComp(); }

            public sealed class VisitLinkComp
            {
                public readonly global::Multiplayer.Common.Multifaction.VisitLinkState State =
                    new global::Multiplayer.Common.Multifaction.VisitLinkState();
            }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp
            {
                public bool asyncTime;
                public bool multifaction;
            }
        }

        namespace Multiplayer.Client.AsyncTime
        {
            public class AsyncWorldTimeComp { public static bool tickingWorld; }
        }

        namespace Multiplayer.Client.Util
        {
            public static class MpLog
            {
                public static List<string> lines = new List<string>();
                public static void Debug(string msg) => lines.Add(msg);
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.AsyncTime;
            using global::Multiplayer.Client.Util;

            public class WorldTarget : RimWorld.IIncidentTarget { }

            public static class Game
            {
                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { asyncTime = true, multifaction = true },
                        worldComp = new MultiplayerWorldComp(),
                    };
                    AsyncWorldTimeComp.tickingWorld = false;
                    global::Multiplayer.Client.Factions.HeldCaravans.held.Clear();
                    MpLog.lines.Clear();
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void RemoveGame() => global::Multiplayer.Client.Multiplayer.game = null;

                public static void SetFlags(bool multifaction, bool asyncTime)
                {
                    global::Multiplayer.Client.Multiplayer.game.gameComp.multifaction = multifaction;
                    global::Multiplayer.Client.Multiplayer.game.gameComp.asyncTime = asyncTime;
                }

                public static void SetTickingWorld(bool value) => AsyncWorldTimeComp.tickingWorld = value;
                public static void Hold(int mapId) =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.visitLinks.State.HeldMaps.Add(mapId);

                public static void HoldCaravan(int id) => global::Multiplayer.Client.Factions.HeldCaravans.held.Add(id);
                public static RimWorld.Planet.Caravan NewCaravan(int id) => new RimWorld.Planet.Caravan { ID = id };
                public static Verse.Map NewMap(int id) => new Verse.Map { uniqueID = id };
                public static WorldTarget NewWorldTarget() => new WorldTarget();
                public static RimWorld.IncidentDef NewDef(string name) => new RimWorld.IncidentDef { defName = name };
                public static RimWorld.IncidentParms NewParms(RimWorld.IIncidentTarget target) =>
                    new RimWorld.IncidentParms { target = target };
                public static int Logged() => MpLog.lines.Count;
            }
        }
        """;
}
