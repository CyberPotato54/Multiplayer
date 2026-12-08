using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// WORLD-CTX Task C2: a quest that another quest starts, and a quest from an item or a hack on a temporary map, is generated
/// for a colony instead of the spectator. The push sits in one class with three entry patches and two parent-scope patches.
/// The wiring tests pin the shape (guards, the last statement of each prefix, the finalizers); the behaviour tests compile
/// the client file next to stand-ins and apply the real prefixes and finalizers to stand-in entry points with Harmony. The
/// colonies are A 16 and B 18, the spectator 17.
/// </summary>
[TestFixture]
public class QuestGenContextWiringTest
{
    private const string File = "Factions/QuestGenContext.cs";
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static readonly string[] EntryPatches =
        ["QuestGenContextCanRun", "QuestGenContextMakeAvailable", "QuestGenContextGenerate"];

    private static readonly string[] ParentPatches = ["ParentScopeSubquestGenerator", "ParentScopeAddQuest"];

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // ---- Wiring ----

    [Test]
    public void Enter_IsGuardedAndPushesTheRulesColonyForced()
    {
        var enter = ClientSource.Method(File, "QuestGenContext", "Enter");
        var text = Squash(enter.ToString());

        Assert.That(text, Does.Contain("Multiplayer.Client==null"));
        Assert.That(text, Does.Contain("Multiplayer.game?.gameComp isnot{multifaction:true}".Replace(" ", "")));
        Assert.That(text, Does.Contain("!FactionAddContext.InTickOrCommand"));
        Assert.That(text, Does.Contain("PlayerFactions.IsReal(Faction.OfPlayer)"));
        Assert.That(text, Does.Contain("AsyncTimeComp.tickingMap"));

        var calls = ClientSource.Calls(enter).Select(Squash).ToList();
        Assert.That(calls, Does.Contain("QuestGenColonyRule.Pick"));
        Assert.That(calls, Does.Contain("FactionExtensions.PushFaction"));
        Assert.That(text, Does.Contain("FactionExtensions.PushFaction(null,faction,force:true)"));

        // The push is the last thing done: only a return of true follows it.
        var statements = enter.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[^2], Does.StartWith("FactionExtensions.PushFaction"));
        Assert.That(statements[^1], Is.EqualTo("returntrue;"));
    }

    [Test]
    public void Enter_ReturnsBeforeTouchingAListWhenAColonyIsAlreadyInForce()
    {
        var statements = ClientSource.Method(File, "QuestGenContext", "Enter").Body!.Statements;
        var isReal = statements.Select((s, i) => (s, i))
            .First(x => Squash(x.s.ToString()).Contains("PlayerFactions.IsReal(Faction.OfPlayer)")).i;
        var allReal = statements.Select((s, i) => (s, i))
            .First(x => Squash(x.s.ToString()).Contains("PlayerFactions.AllReal")).i;

        Assert.That(isReal, Is.LessThan(allReal));
    }

    [Test]
    public void Leave_PopsTheFaction()
    {
        var leave = ClientSource.Method(File, "QuestGenContext", "Leave");

        Assert.That(ClientSource.Calls(leave), Is.EqualTo(new[] { "FactionExtensions.PopFaction" }));
    }

    [TestCase("QuestGenContextCanRun", "slate")]
    [TestCase("QuestGenContextMakeAvailable", "vars")]
    [TestCase("QuestGenContextGenerate", "initialVars")]
    public void EachEntryPatch_AssignsTheStateLastAndPopsInAFinalizer(string patch, string slateParameter)
    {
        var prefix = ClientSource.Method(File, patch, "Prefix");
        var parameters = prefix.ParameterList.Parameters.Select(p => Squash(p.ToString())).ToList();
        Assert.That(parameters, Is.EqualTo(new[] { "Slate" + slateParameter, "refbool__state" }));

        var statements = prefix.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[0], Is.EqualTo("if(Multiplayer.Client==null)return;"), "the hot path is one comparison");
        Assert.That(statements[^1], Is.EqualTo($"__state=QuestGenContext.Enter({slateParameter});"),
            "nothing after the assignment can throw");
        Assert.That(statements.Count(s => s.Contains("__state")), Is.EqualTo(1));

        var finalizer = ClientSource.Method(File, patch, "Finalizer");
        Assert.That(finalizer.ParameterList.Parameters.Select(p => Squash(p.ToString())), Is.EqualTo(new[] { "bool__state" }));
        Assert.That(Squash(finalizer.Body!.ToString()), Is.EqualTo("{if(__state)QuestGenContext.Leave();}"));
    }

    [Test]
    public void EachPatch_FailsLoudWhenItsTargetIsMissing()
    {
        foreach (var patch in EntryPatches.Concat(ParentPatches))
        {
            var prepare = Squash(ClientSource.Method(File, patch, "Prepare").ToString());
            Assert.That(prepare, Does.Contain("QuestGenContext.Found(TargetMethod()"), patch);
            Assert.That(ClientSource.Method(File, patch, "TargetMethod").ToString(), Does.Contain("AccessTools.Method"), patch);
        }

        var found = ClientSource.Method(File, "QuestGenContext", "Found");
        Assert.That(ClientSource.Calls(found), Is.EqualTo(new[] { "Log.Error" }), "one error and no other effect");
    }

    [Test]
    public void TheEntryPatchesTargetTheThreeEntryPoints()
    {
        string Target(string patch) =>
            Squash(ClientSource.Method(File, patch, "TargetMethod").ToString());

        Assert.That(Target("QuestGenContextCanRun"),
            Does.Contain("typeof(QuestScriptDef),nameof(QuestScriptDef.CanRun),[typeof(Slate),typeof(IIncidentTarget)]"));
        Assert.That(Target("QuestGenContextMakeAvailable"),
            Does.Contain("typeof(QuestUtility),nameof(QuestUtility.GenerateQuestAndMakeAvailable),[typeof(QuestScriptDef),typeof(Slate)]"));
        Assert.That(Target("QuestGenContextGenerate"),
            Does.Contain("typeof(QuestGen),nameof(QuestGen.Generate),[typeof(QuestScriptDef),typeof(Slate)]"));
    }

    [TestCase("ParentScopeSubquestGenerator", "QuestPart_SubquestGenerator", "QuestPartTick")]
    [TestCase("ParentScopeAddQuest", "QuestPart_AddQuest", "Notify_QuestSignalReceived")]
    public void TheParentScopePatches_SetInThePrefixAndRestoreInAFinalizer(string patch, string type, string method)
    {
        var target = Squash(ClientSource.Method(File, patch, "TargetMethod").ToString());
        Assert.That(target, Does.Contain($"typeof({type}),nameof({type}.{method})"));

        var prefix = ClientSource.Method(File, patch, "Prefix");
        Assert.That(Squash(prefix.ToString()), Does.Contain("__state=QuestGenContext.EnterParent(__instance.quest)"));
        Assert.That(prefix.ParameterList.Parameters.Select(p => Squash(p.ToString())),
            Is.EqualTo(new[] { type + "__instance", "refParentScope__state" }));

        var finalizer = ClientSource.Method(File, patch, "Finalizer");
        Assert.That(Squash(finalizer.ToString()), Does.Contain("QuestGenContext.LeaveParent(__state)"));
    }

    [Test]
    public void EnterParent_StoresARealColonyOwnerAndPushesItLast()
    {
        var enter = ClientSource.Method(File, "QuestGenContext", "EnterParent");
        var text = Squash(enter.ToString());

        Assert.That(ClientSource.Calls(enter).Select(Squash), Does.Contain("QuestOwners.OwnerOf"));
        Assert.That(text, Does.Contain("PlayerFactions.IsReal(colony)"));
        Assert.That(text, Does.Contain("Multiplayer.Client==null"));
        Assert.That(text, Does.Contain("Multiplayer.game?.gameComp isnot{multifaction:true}".Replace(" ", "")));
        Assert.That(text, Does.Contain("!FactionAddContext.InTickOrCommand"));
        Assert.That(text, Does.Contain("PlayerFactions.IsReal(Faction.OfPlayer)"));
        Assert.That(text, Does.Contain("FactionExtensions.PushFaction(null,colony,force:true)"));

        // The push is the last thing done: only the return of the pushed scope follows it.
        var statements = enter.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[^1], Is.EqualTo("returnnewParentScope(previous,true);"));
        Assert.That(statements[^2], Does.StartWith("FactionExtensions.PushFaction("));
    }

    [Test]
    public void LeaveParent_PopsOnlyAPushedScopeThenRestoresTheOuterOwner()
    {
        var leave = ClientSource.Method(File, "QuestGenContext", "LeaveParent");
        var statements = leave.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        Assert.That(statements, Is.EqualTo(new[] { "try{if(scope.Pushed)Leave();}finally{ParentOwner=scope.Previous;}" }));
    }

    [Test]
    public void Enter_DoesTheCheapTestsBeforeBuildingTheColonyList()
    {
        var statements = ClientSource.Method(File, "QuestGenContext", "Enter").Body!.Statements;
        int Index(string text) => statements.Select((s, i) => (s, i)).First(x => Squash(x.s.ToString()).Contains(text)).i;

        Assert.That(Index("ParentOwner==null&&!inMapTick"), Is.LessThan(Index("PlayerFactions.AllReal")));
    }

    [Test]
    public void TheClassSummary_SitsDirectlyAboveTheClass()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File)).Replace("\r\n", "\n");
        var summary = text.IndexOf("/// The one place that makes a quest generate", System.StringComparison.Ordinal);
        var cls = text.IndexOf("internal static class QuestGenContext", System.StringComparison.Ordinal);
        Assert.That(summary, Is.GreaterThan(0));
        Assert.That(text.Substring(summary, cls - summary), Does.Not.Contain("struct ParentScope"));
    }

    [Test]
    public void TheFile_ReadsNoLocalState()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));

        Assert.That(text, Does.Not.Contain("Rand."));
        Assert.That(text, Does.Not.Contain("Find.CurrentMap"));
        Assert.That(text, Does.Not.Contain("Multiplayer.RealPlayerFaction"));
        Assert.That(text, Does.Not.Contain("loadID of a viewer"));
        Assert.That(text, Does.Not.Contain("Find.Selector"));
        Assert.That(text, Does.Not.Contain("DateTime"));
    }

    [Test]
    public void TheExistingPostfixesOfGenerate_AreNotEdited()
    {
        // The new patches add a prefix and a finalizer only; the stamp and the cache stay postfixes.
        Assert.That(ClientSource.Method("Factions/QuestOwners.cs", "StampQuestOwnerOnGeneration", "Postfix"), Is.Not.Null);
        Assert.That(ClientSource.Method("AsyncTime/MultiplayerAsyncQuest.cs", "CacheQuestAfterGeneration", "Postfix"), Is.Not.Null);
    }

    // ---- Behaviour: the real class and patches, stand-in game types ----

    private const string Stubs = """
        public interface IIncidentTarget { }
        public class Signal { }
        public class Quest { public int id; }
        public class Map { public Faction owner; }
        public class Slate
        {
            public Map map;
            public bool TryGet<T>(string name, out T value)
            {
                if (name == "map" && map is T found) { value = found; return true; }
                value = default(T); return false;
            }
        }
        public class Faction
        {
            public static Faction OfPlayer;
            public int loadID; public bool IsPlayer = true;
        }
        public class FactionManager
        {
            public List<Faction> all = new List<Faction>();
            public Faction GetById(int id) { return all.FirstOrDefault(f => f.loadID == id); }
        }
        public static class Find { public static FactionManager FactionManager = new FactionManager(); }
        public class GameComp { public bool multifaction = true; }
        public class MpGame { public GameComp gameComp = new GameComp(); }
        public static class Multiplayer { public static object Client = new object(); public static MpGame game = new MpGame(); }
        public static class FactionAddContext { public static bool InTickOrCommand = true; }
        public static class PlayerFactions
        {
            public static Faction spectator;
            public static bool IsReal(Faction f) { return f != null && f.IsPlayer && f != spectator; }
            public static IEnumerable<Faction> AllReal() { return Find.FactionManager.all.Where(IsReal).OrderBy(f => f.loadID); }
        }
        public class AsyncTimeComp { public static Map tickingMap; }
        public static class MapRouting { public static Faction OwnerOf(Map map) { return map == null ? null : map.owner; } }
        public static class FactionExtensions
        {
            public static List<Faction> stack = new List<Faction>();
            public static int pushes, pops;
            public static void PushFaction(Map map, Faction f, bool force = false)
            {
                pushes++; stack.Add(Faction.OfPlayer); Faction.OfPlayer = f;
            }
            public static Faction PopFaction()
            {
                pops++; var back = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1); Faction.OfPlayer = back; return back;
            }
        }
        public static class QuestOwners
        {
            public static Dictionary<int, int> owners = new Dictionary<int, int>();
            public static int? OwnerOf(Quest q) { int c; return q != null && owners.TryGetValue(q.id, out c) ? c : (int?)null; }
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }

        public class QuestScriptDef
        {
            public bool CanRun(Slate slate, IIncidentTarget target) { Scene.Seen("canrun"); return true; }
        }
        public static class QuestUtility
        {
            public static Quest GenerateQuestAndMakeAvailable(QuestScriptDef root, Slate vars)
            {
                Scene.Seen("make");
                new QuestScriptDef().CanRun(vars, null);
                return QuestGen.Generate(root, vars);
            }
        }
        public static class QuestGen
        {
            public static Quest Generate(QuestScriptDef root, Slate initialVars)
            {
                Scene.Seen("generate");
                if (Scene.boom) throw new InvalidOperationException("generation failed");
                return new Quest();
            }
        }
        public class QuestPart { public Quest quest; public virtual void QuestPartTick() { } public virtual void Notify_QuestSignalReceived(Signal signal) { } }
        public class QuestPart_SubquestGenerator : QuestPart
        {
            public override void QuestPartTick()
            {
                Scene.Seen("tick");
                Scene.Seen("initslate");
                if (Scene.nested)
                {
                    new QuestPart_AddQuest { quest = new Quest { id = 8 } }.Notify_QuestSignalReceived(new Signal());
                    Scene.Seen("tickafter");
                }
                QuestUtility.GenerateQuestAndMakeAvailable(new QuestScriptDef(), Scene.slate);
            }
        }
        public class QuestPart_AddQuest : QuestPart
        {
            public override void Notify_QuestSignalReceived(Signal signal)
            {
                Scene.Seen("signal");
                if (Scene.boom) throw new InvalidOperationException("part failed");
                QuestGen.Generate(new QuestScriptDef(), Scene.slate);
            }
        }

        public static class Scene
        {
            public static Faction a, b, spectator;
            public static Slate slate = new Slate();
            public static bool boom;
            public static List<string> seen = new List<string>();
            public static int? parentSeen;
            public static bool nested;
            public static List<string> parentLog = new List<string>();
            public static void Seen(string where)
            {
                parentLog.Add(where + ":" + (QuestGenContext.ParentOwner == null ? "-" : QuestGenContext.ParentOwner.ToString()));
                seen.Add(where + ":" + (Faction.OfPlayer == null ? -1 : Faction.OfPlayer.loadID));
                parentSeen = QuestGenContext.ParentOwner;
            }
            public static void Reset(int inForce)
            {
                a = new Faction { loadID = 16 }; spectator = new Faction { loadID = 17 }; b = new Faction { loadID = 18 };
                Find.FactionManager.all = new List<Faction> { a, spectator, b };
                PlayerFactions.spectator = spectator;
                Faction.OfPlayer = Find.FactionManager.GetById(inForce);
                Multiplayer.Client = new object(); Multiplayer.game = new MpGame();
                FactionAddContext.InTickOrCommand = true;
                AsyncTimeComp.tickingMap = null;
                FactionExtensions.stack.Clear(); FactionExtensions.pushes = 0; FactionExtensions.pops = 0;
                QuestOwners.owners.Clear(); QuestGenContext.ParentOwner = null;
                slate = new Slate(); boom = false; nested = false; parentLog.Clear(); seen.Clear(); parentSeen = null; Log.errors.Clear();
            }
            public static string Run(string route)
            {
                try
                {
                    if (route == "generate") QuestGen.Generate(new QuestScriptDef(), slate);
                    else if (route == "make") QuestUtility.GenerateQuestAndMakeAvailable(new QuestScriptDef(), slate);
                    else if (route == "canrun") new QuestScriptDef().CanRun(slate, null);
                    else if (route == "tick") new QuestPart_SubquestGenerator { quest = new Quest { id = 7 } }.QuestPartTick();
                    else if (route == "signal") new QuestPart_AddQuest { quest = new Quest { id = 7 } }.Notify_QuestSignalReceived(new Signal());
                    return "ok";
                }
                catch (InvalidOperationException e) { return e.Message; }
            }
            public static int InForce() { return Faction.OfPlayer.loadID; }
        }
        """;

    private static readonly string[] Classes =
        ["QuestGenContext", "ParentScope", .. EntryPatches, .. ParentPatches];

    private static AnomalyStubCode Code() => AnomalyStubCode.ClassesOf(
        Stubs + "\n" + CommonText.Of("Multifaction/QuestGenColonyRule.cs"), (File, Classes));

    private static Harmony Apply(AnomalyStubCode code)
    {
        var harmony = new Harmony("tests.quest-gen-context." + Guid.NewGuid().ToString("N"));
        foreach (var name in EntryPatches.Concat(ParentPatches))
        {
            var patch = code.Type(name);
            Assert.That((bool)patch.GetMethod("Prepare", Any)!.Invoke(null, null)!, Is.True, name + " finds its target");
            var target = (MethodBase)patch.GetMethod("TargetMethod", Any)!.Invoke(null, null)!;
            harmony.Patch(target, prefix: new HarmonyMethod(patch.GetMethod("Prefix", Any)!),
                finalizer: new HarmonyMethod(patch.GetMethod("Finalizer", Any)!));
        }

        return harmony;
    }

    private static string Run(AnomalyStubCode code, string route) => (string)code.Call("Scene", "Run", route)!;

    private static List<string> Seen(AnomalyStubCode code) => code.Get<List<string>>("Scene", "seen");

    private static int InForce(AnomalyStubCode code) => (int)code.Call("Scene", "InForce")!;

    private static int Count(AnomalyStubCode code, string field) =>
        (int)code.Type("FactionExtensions").GetField(field)!.GetValue(null)!;

    private static void Reset(AnomalyStubCode code, int inForce) => code.Call("Scene", "Reset", inForce);

    private static void Owner(AnomalyStubCode code, int quest, int colony) =>
        code.Get<Dictionary<int, int>>("QuestOwners", "owners")[quest] = colony;

    private static void MapTick(AnomalyStubCode code, int? mapOwner)
    {
        var map = Activator.CreateInstance(code.Type("Map"))!;
        if (mapOwner != null)
        {
            var faction = code.Get<object>("Find", "FactionManager");
            var all = (System.Collections.IEnumerable)faction.GetType().GetField("all")!.GetValue(faction)!;
            foreach (var f in all)
                if ((int)f.GetType().GetField("loadID")!.GetValue(f)! == mapOwner) map.GetType().GetField("owner")!.SetValue(map, f);
        }

        code.Type("AsyncTimeComp").GetField("tickingMap")!.SetValue(null, map);
        var slate = code.Get<object>("Scene", "slate");
        slate.GetType().GetField("map")!.SetValue(slate, map);
    }

    [Test]
    public void ASpectatorGeneration_OfAnOwnedParent_RunsUnderTheParentsColony()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 18);

        Assert.That(Run(code, "tick"), Is.EqualTo("ok"));

        // The part runs under B from its first line (its InitSlate and GetSlate read B), and so do the entry points.
        Assert.That(Seen(code), Is.EqualTo(new[]
            { "tick:18", "initslate:18", "make:18", "canrun:18", "generate:18" }));
        Assert.That(InForce(code), Is.EqualTo(17), "the context is back");
        Assert.That(Count(code, "pushes"), Is.EqualTo(1), "nested entry points push nothing more");
        Assert.That(Count(code, "pops"), Is.EqualTo(1));
        Assert.That(code.Get<int?>("QuestGenContext", "ParentOwner"), Is.Null, "the parent scope is closed");
    }

    [Test]
    public void APartInsideAPart_RestoresTheOuterOwnerAndBalancesThePushes()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 18);
        Owner(code, 8, 16);
        code.Set("Scene", "nested", true);

        Run(code, "tick");

        Assert.That(Seen(code), Is.EqualTo(new[]
            { "tick:18", "initslate:18", "signal:18", "generate:18", "tickafter:18", "make:18", "canrun:18", "generate:18" }),
            "a colony already in force is not pushed again");
        Assert.That(code.Get<List<string>>("Scene", "parentLog"), Is.EqualTo(new[]
            { "tick:18", "initslate:18", "signal:16", "generate:16", "tickafter:18", "make:18", "canrun:18", "generate:18" }));
        Assert.That(Count(code, "pushes"), Is.EqualTo(1));
        Assert.That(Count(code, "pops"), Is.EqualTo(1));
        Assert.That(InForce(code), Is.EqualTo(17));
        Assert.That(code.Get<int?>("QuestGenContext", "ParentOwner"), Is.Null);
    }

    [Test]
    public void TheParentScopeWithMultifactionOff_DoesNothing()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 18);
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("multifaction")!.SetValue(comp, false);

        Run(code, "signal");

        Assert.That(code.Get<int?>("Scene", "parentSeen"), Is.Null, "no parent scope was opened");
        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
        Assert.That(InForce(code), Is.EqualTo(17));
    }

    [Test]
    public void TheParentScope_IsSetInsideThePartAndOnlyThere()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 16);

        Run(code, "signal");

        Assert.That(code.Get<int?>("Scene", "parentSeen"), Is.EqualTo(16));
        Assert.That(code.Get<int?>("QuestGenContext", "ParentOwner"), Is.Null);
    }

    [Test]
    public void AParentOwnedByNobody_PushesNothing()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);

        Run(code, "tick");

        Assert.That(Seen(code), Is.EqualTo(new[] { "tick:17", "initslate:17", "make:17", "canrun:17", "generate:17" }));
        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
    }

    [Test]
    public void AParentOwnedByARemovedFaction_PushesNothing()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 99);

        Run(code, "tick");

        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
        Assert.That(code.Get<int?>("QuestGenContext", "ParentOwner"), Is.Null);
    }

    [TestCase(16)]
    [TestCase(18)]
    public void ARealColonyInForce_IsLeftAlone(int colony)
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, colony);
        Owner(code, 7, colony == 16 ? 18 : 16);
        MapTick(code, colony == 16 ? 18 : 16);

        foreach (var route in new[] { "generate", "make", "canrun", "tick", "signal" })
            Run(code, route);

        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
        Assert.That(Seen(code).All(s => s.EndsWith(":" + colony)), Is.True);
    }

    [Test]
    public void ATemporaryMapsGeneration_RunsUnderTheColonyThatWorksThere()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        MapTick(code, 16);

        Run(code, "make");

        Assert.That(Seen(code), Is.EqualTo(new[] { "make:16", "canrun:16", "generate:16" }));
        Assert.That(InForce(code), Is.EqualTo(17));
        Assert.That(Count(code, "pops"), Is.EqualTo(1));
    }

    [Test]
    public void ATemporaryMapWithNoColonist_PushesNothing()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        MapTick(code, null);

        Run(code, "make");

        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
    }

    [Test]
    public void TheWorldTickWithNoParent_StaysOnTheSpectator()
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        // A map is named in the slate, but no map ticks: route J (the monolith and gravship quests) is not touched.
        var slate = code.Get<object>("Scene", "slate");
        slate.GetType().GetField("map")!.SetValue(slate, Activator.CreateInstance(code.Type("Map")));

        Run(code, "make");

        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
        Assert.That(InForce(code), Is.EqualTo(17));
    }

    [TestCase("noclient")]
    [TestCase("nomultifaction")]
    [TestCase("notick")]
    public void OutsideAMultifactionTickOrCommand_NothingIsPushed(string case_)
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 18);
        switch (case_)
        {
            case "noclient": code.Type("Multiplayer").GetField("Client")!.SetValue(null, null); break;
            case "nomultifaction":
                var game = code.Get<object>("Multiplayer", "game");
                var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
                comp.GetType().GetField("multifaction")!.SetValue(comp, false);
                break;
            default: code.Type("FactionAddContext").GetField("InTickOrCommand")!.SetValue(null, false); break;
        }

        Run(code, "tick");

        Assert.That(Count(code, "pushes"), Is.EqualTo(0));
        Assert.That(InForce(code), Is.EqualTo(17));
    }

    [TestCase("generate")]
    [TestCase("make")]
    [TestCase("signal")]
    [TestCase("tick")]
    public void AThrowInsideTheGeneration_LeavesNoColonyPushedAndNoParentScope(string route)
    {
        var code = Code();
        using var _ = new Cleanup(Apply(code));
        Reset(code, 17);
        Owner(code, 7, 18);
        MapTick(code, 18);
        code.Set("Scene", "boom", true);

        var result = Run(code, route);

        Assert.That(result, Does.Contain("failed"));
        Assert.That(InForce(code), Is.EqualTo(17), "the context is back after the throw");
        Assert.That(Count(code, "pushes"), Is.EqualTo(Count(code, "pops")));
        Assert.That(code.Get<int?>("QuestGenContext", "ParentOwner"), Is.Null);
    }

    [Test]
    public void AMissingTarget_LogsOneErrorAndPatchesNothing()
    {
        var code = Code();
        Reset(code, 17);

        Assert.That((bool)code.Call("QuestGenContext", "Found", null, "Some.Method")!, Is.False);
        Assert.That(code.Get<List<string>>("Log", "errors"), Has.Count.EqualTo(1));
        Assert.That(code.Get<List<string>>("Log", "errors")[0], Does.Contain("Some.Method"));
        Assert.That((bool)code.Call("QuestGenContext", "Found", typeof(object).GetMethod("ToString"), "x")!, Is.True);
        Assert.That(code.Get<List<string>>("Log", "errors"), Has.Count.EqualTo(1));
    }

    private sealed class Cleanup(Harmony harmony) : IDisposable
    {
        public void Dispose() => harmony.UnpatchAll(harmony.Id);
    }
}
