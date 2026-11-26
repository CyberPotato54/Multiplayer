using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// RI-2 (design 4.3, port of #996 f409a3d5, 546b68da, bec7f23f): the world tick runs in the spectator's context, so
/// date festivals and caravan battle wins need the player faction they are about pushed around them. The push reads the
/// fork's one owner rule: <c>MapRouting.OwnerOf</c> for a battlefield and <c>PlayerFactions.IsReal</c> for an ideo's
/// follower. The wiring tests read the client file's syntax tree; the behaviour tests compile it with stand-ins and run
/// the prefixes and finalizers in the order Harmony runs them.
/// </summary>
[TestFixture]
public class WorldTickOwnerContextTest
{
    private const string PatchSource = "Factions/WorldTickOwnerContext.cs";
    private const string BattlefieldPatch = "Multiplayer.Client.Factions.CaravansBattlefieldCheckWonBattle_OwnerContext";
    private const string IdeoPatch = "Multiplayer.Client.Factions.IdeoTick_FollowerContext";

    private const string Wiring = "Wiring";

    private const int A = 16, Spectator = 17, B = 18, C = 20, Npc = 30;

    private static Assembly? compiled;

    // Compiled on first use, so the wiring tests run even when the file does not compile against the stand-ins.
    private static Assembly Asm => compiled ??= ClientCompile.Compile("WorldTickOwnerUnderTest", [PatchSource], StandIns);

    // ---- Wiring ----

    private static string FileText() => ClientSource.Root(PatchSource).ToFullString();

    [Test, Category(Wiring)]
    public void TheBattlefieldOwner_IsTheForksRoutingOwner()
    {
        var calls = ClientSource.Calls(ClientSource.Method(PatchSource, "CaravansBattlefieldCheckWonBattle_OwnerContext", "Prefix"));

        Assert.That(calls, Does.Contain("MapRouting.OwnerOf"));
        Assert.That(calls, Does.Contain("WorldTickOwnerContext.TryPush"));
        Assert.That(FileText(), Does.Not.Contain("SpawnedPawnsInFaction"));
        Assert.That(FileText(), Does.Not.Contain("MapOwner("));
    }

    [Test, Category(Wiring)]
    public void TheIdeoFollower_UsesThePlayerFactionRule()
    {
        var calls = ClientSource.Calls(ClientSource.Method(PatchSource, "WorldTickOwnerContext", "IdeoFollower"));

        Assert.That(calls, Does.Contain("PlayerFactions.IsReal"));
        Assert.That(FileText(), Does.Not.Contain("IsPlayerFaction"));
        Assert.That(FileText(), Does.Not.Contain("spectatorFaction"));
    }

    [TestCase("CaravansBattlefieldCheckWonBattle_OwnerContext", Category = Wiring)]
    [TestCase("IdeoTick_FollowerContext", Category = Wiring)]
    public void BothPatches_PopInAFinalizer(string patchClass)
    {
        var finalizer = ClientSource.Method(PatchSource, patchClass, "Finalizer");

        Assert.That(ClientSource.Calls(finalizer), Does.Contain("FactionExtensions.PopFaction"));
    }

    // ---- Behaviour: the ideo follower ----

    [SetUp]
    public void FreshWorld()
    {
        // The wiring tests read the syntax tree only and must not need the compiled file
        if (TestContext.CurrentContext.Test.Properties["Category"].Contains(Wiring)) return;
        Call("Reset");
    }

    [Test]
    public void IdeoFollower_TheFirstRealFollowerInFactionListOrder()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, false), (Spectator, true), (B, true), (C, true));
        Follow(ideo, Spectator, B, C);

        Assert.That(Call("Follower", ideo), Is.EqualTo(B));
    }

    [Test]
    public void IdeoFollower_NeverThePlayerSpectator()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, true), (Spectator, true), (B, true));
        Follow(ideo, Spectator);

        Assert.That(Call("Follower", ideo), Is.Null);
    }

    [Test]
    public void IdeoFollower_SharedIdeo_TheFirstFollower()
    {
        var ideo = Call("NewIdeo")!;
        Factions((C, true), (A, true));
        Follow(ideo, C, A);

        Assert.That(Call("Follower", ideo), Is.EqualTo(C));
    }

    // ---- Behaviour: the ideo tick ----

    [Test]
    public void IdeoTick_InTheWorldTick_PushesTheFollowerForcedAndPops()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, true), (Spectator, true), (B, true));
        Follow(ideo, B);
        Call("SetTickingWorld", true);

        var state = Prefix(IdeoPatch, ideo);
        Assert.That(state, Is.True);
        Assert.That(Call("Log"), Is.EqualTo("push 18 True"));

        Finalizer(IdeoPatch, state);
        Assert.That(Call("Log"), Is.EqualTo("push 18 True,pop"));
    }

    [Test]
    public void IdeoTick_OutsideTheWorldTick_NoPush()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, true), (Spectator, true), (B, true));
        Follow(ideo, B);

        var state = Prefix(IdeoPatch, ideo);
        Finalizer(IdeoPatch, state);

        Assert.That(state, Is.False);
        Assert.That(Call("Log"), Is.EqualTo(""));
    }

    [Test]
    public void IdeoTick_NoRealFollower_NoPush()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, true), (Spectator, true), (Npc, false));
        Follow(ideo, Npc);
        Call("SetTickingWorld", true);

        var state = Prefix(IdeoPatch, ideo);
        Finalizer(IdeoPatch, state);

        Assert.That(state, Is.False);
        Assert.That(Call("Log"), Is.EqualTo(""));
    }

    // ---- Behaviour: the caravan battlefield ----

    [Test]
    public void Battlefield_OwnerPushed_FromMapRouting()
    {
        Factions((A, true), (Spectator, true), (B, true));
        var field = Call("NewBattlefield", false, true)!;
        Call("SetOwner", field, B);

        var state = Prefix(BattlefieldPatch, field);
        Assert.That(state, Is.True);
        Assert.That(Call("Log"), Is.EqualTo("push 18 True"));

        Finalizer(BattlefieldPatch, state);
        Assert.That(Call("Log"), Is.EqualTo("push 18 True,pop"));
    }

    [Test]
    public void Battlefield_NoOwner_NoPush()
    {
        Factions((A, true), (Spectator, true), (B, true));
        var field = Call("NewBattlefield", false, true)!;

        var state = Prefix(BattlefieldPatch, field);
        Finalizer(BattlefieldPatch, state);

        Assert.That(state, Is.False);
        Assert.That(Call("Log"), Is.EqualTo(""));
        Assert.That(Call("OwnerCalls"), Is.EqualTo(1));
    }

    [Test]
    public void Battlefield_AlreadyWon_NoScan()
    {
        Factions((A, true), (Spectator, true), (B, true));
        var field = Call("NewBattlefield", true, true)!;
        Call("SetOwner", field, B);

        var state = Prefix(BattlefieldPatch, field);

        Assert.That(state, Is.False);
        Assert.That(Call("OwnerCalls"), Is.EqualTo(0));
        Assert.That(Call("Log"), Is.EqualTo(""));
    }

    [Test]
    public void NotMultifaction_OrNoClient_NothingRuns()
    {
        var ideo = Call("NewIdeo")!;
        Factions((A, true), (Spectator, true), (B, true));
        Follow(ideo, B);
        var field = Call("NewBattlefield", false, true)!;
        Call("SetOwner", field, B);
        Call("SetTickingWorld", true);

        Call("SetMultifaction", false);
        Assert.That(Prefix(IdeoPatch, ideo), Is.False);
        Assert.That(Prefix(BattlefieldPatch, field), Is.False);

        Call("SetMultifaction", true);
        Call("RemoveClient");
        Assert.That(Prefix(IdeoPatch, ideo), Is.False);
        Assert.That(Prefix(BattlefieldPatch, field), Is.False);

        Assert.That(Call("Log"), Is.EqualTo(""));
        Assert.That(Call("OwnerCalls"), Is.EqualTo(0));
    }

    // ---- Driving the compiled file ----

    private static void Factions(params (int id, bool isPlayer)[] list)
    {
        foreach (var (id, isPlayer) in list) Call("AddFaction", id, isPlayer);
        Call("SetSpectator", Spectator);
    }

    private static void Follow(object ideo, params int[] ids)
    {
        foreach (var id in ids) Call("Follow", id, ideo);
    }

    private static bool Prefix(string patchType, object instance)
    {
        var args = new[] { instance, (object)false };
        PatchMethod(patchType, "Prefix").Invoke(null, args);
        return (bool)args[1];
    }

    private static void Finalizer(string patchType, bool state) =>
        PatchMethod(patchType, "Finalizer").Invoke(null, [state]);

    private static MethodInfo PatchMethod(string type, string method) =>
        Asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.World")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for the game and client types WorldTickOwnerContext.cs reads, with only the members the bent file needs:
    // no mapPawns, no MultiplayerWorldComp, no GameComp property. The owner rule and the player faction rule are stubs
    // with the fork's meaning; the push and pop write a log.
    private const string StandIns =
        """
        using System.Collections.Generic;

        namespace Verse
        {
            public class Map { }

            public static class Find
            {
                public static RimWorld.FactionManager FactionManager;
            }
        }

        namespace RimWorld
        {
            public class Ideo
            {
                public void IdeoTick() { }
            }

            public class FactionIdeosTracker
            {
                public List<Ideo> list = new List<Ideo>();
                public bool Has(Ideo i) => list.Contains(i);
            }

            public class Faction
            {
                public int loadID;
                public bool IsPlayer;
                public FactionIdeosTracker ideos;
            }

            public class FactionManager
            {
                public List<Faction> AllFactionsListForReading = new List<Faction>();
            }
        }

        namespace RimWorld.Planet
        {
            public class CaravansBattlefield
            {
                public bool wonBattle;
                public bool HasMap;
                public Verse.Map Map;
                public void CheckWonBattle() { }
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
            }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp
            {
                public bool multifaction;
            }
        }

        namespace Multiplayer.Client.AsyncTime
        {
            public class AsyncWorldTimeComp
            {
                public static bool tickingWorld;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            using RimWorld;
            using Verse;

            public static class PlayerFactions
            {
                public static Faction Spectator;
                public static bool IsReal(Faction f) => f != null && f.IsPlayer && f != Spectator;
            }

            public static class MapRouting
            {
                public static Dictionary<Map, Faction> owners = new Dictionary<Map, Faction>();
                public static int calls;

                public static Faction OwnerOf(Map m)
                {
                    calls++;
                    return m != null && owners.TryGetValue(m, out var f) ? f : null;
                }
            }

            public static class FactionExtensions
            {
                public static List<string> log = new List<string>();

                public static void PushFaction(this Map map, Faction f, bool force = false) =>
                    log.Add("push " + f.loadID + " " + force);

                public static Faction PopFaction()
                {
                    log.Add("pop");
                    return null;
                }
            }
        }

        namespace Probe
        {
            using System.Linq;
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.AsyncTime;
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using RimWorld.Planet;
            using Verse;

            public static class World
            {
                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { multifaction = true },
                    };
                    AsyncWorldTimeComp.tickingWorld = false;
                    Find.FactionManager = new FactionManager();
                    PlayerFactions.Spectator = null;
                    MapRouting.owners.Clear();
                    MapRouting.calls = 0;
                    FactionExtensions.log.Clear();
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void SetMultifaction(bool value) =>
                    global::Multiplayer.Client.Multiplayer.game.gameComp.multifaction = value;
                public static void SetTickingWorld(bool value) => AsyncWorldTimeComp.tickingWorld = value;

                private static Faction ById(int id) =>
                    Find.FactionManager.AllFactionsListForReading.First(f => f.loadID == id);

                public static void AddFaction(int id, bool isPlayer) =>
                    Find.FactionManager.AllFactionsListForReading.Add(
                        new Faction { loadID = id, IsPlayer = isPlayer, ideos = new FactionIdeosTracker() });

                public static void SetSpectator(int id) =>
                    PlayerFactions.Spectator = Find.FactionManager.AllFactionsListForReading.FirstOrDefault(f => f.loadID == id);

                public static Ideo NewIdeo() => new Ideo();
                public static void Follow(int id, Ideo ideo) => ById(id).ideos.list.Add(ideo);
                public static int? Follower(Ideo ideo) => WorldTickOwnerContext.IdeoFollower(ideo)?.loadID;

                public static CaravansBattlefield NewBattlefield(bool won, bool hasMap) =>
                    new CaravansBattlefield { wonBattle = won, HasMap = hasMap, Map = hasMap ? new Map() : null };

                public static void SetOwner(CaravansBattlefield field, int id) => MapRouting.owners[field.Map] = ById(id);

                public static int OwnerCalls() => MapRouting.calls;
                public static string Log() => string.Join(",", FactionExtensions.log);
            }
        }
        """;
}
