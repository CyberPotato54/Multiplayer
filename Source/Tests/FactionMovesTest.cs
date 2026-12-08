using System.Reflection;

namespace Tests;

/// <summary>
/// F4, client side: the faction a game takes for an id from the wire. The real FactionMoves.cs is compiled with stand-ins for
/// the game and driven by reflection: a player faction with world data is taken; an NPC faction, an unknown id and a
/// faction without world data are not (the caller then keeps the faction it has), and the load paths fall back on null.
/// </summary>
[TestFixture]
public class FactionMovesTest
{
    private static Assembly? compiled;

    // The rule is the common library's own source, compiled in with the client file.
    private static Assembly Asm => compiled ??= ClientCompile.Compile("FactionMovesUnderTest", ["Factions/FactionMoves.cs"],
        "namespace Multiplayer.Common { " + CommonText.Of("FactionMoveRule.cs") + " } " + StandIns);

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.Run")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    [TestCase(30, true)]
    [TestCase(0, false)] // an NPC faction (the forged id of the rig)
    [TestCase(31, false)] // a player faction the world comp holds no data for
    [TestCase(20018, false)] // no such faction
    [TestCase(32, false)] // a faction whose def is missing (a removed mod)
    public void Installable_IsAPlayerFactionWithWorldData_Only(int id, bool taken) =>
        Assert.That(Call("Installable", id), Is.EqualTo(taken));

    [TestCase(30, true)]
    [TestCase(31, true)]
    [TestCase(0, false)]
    [TestCase(20018, false)]
    [TestCase(32, false)]
    public void TheLoadPaths_TakeAPlayerFaction_AndFallBackOnAnythingElse(int id, bool taken) =>
        Assert.That(Call("Startable", id), Is.EqualTo(taken));

    private const string StandIns = @"
        namespace Verse
        {
            public class FactionDef { public bool isPlayer; }
            public static class Find { public static RimWorld.FactionManager FactionManager; }
        }

        namespace RimWorld
        {
            public class Faction { public int loadID; public Verse.FactionDef def; }
            public class FactionManager { public System.Collections.Generic.List<Faction> all = new System.Collections.Generic.List<Faction>(); }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer { public static MultiplayerWorldComp WorldComp; }
            public class MultiplayerWorldComp { public System.Collections.Generic.SortedDictionary<int, object> factionData = new System.Collections.Generic.SortedDictionary<int, object>(); }

            public static class Extensions
            {
                public static RimWorld.Faction GetById(this RimWorld.FactionManager manager, int id) =>
                    manager.all.Find(f => f.loadID == id);
            }
        }

        namespace Probe
        {
            using RimWorld;
            using Verse;

            public static class Run
            {
                static void Setup()
                {
                    var manager = new FactionManager();
                    manager.all.Add(new Faction { loadID = 0, def = new FactionDef { isPlayer = false } });
                    manager.all.Add(new Faction { loadID = 30, def = new FactionDef { isPlayer = true } });
                    manager.all.Add(new Faction { loadID = 31, def = new FactionDef { isPlayer = true } });
                    manager.all.Add(new Faction { loadID = 32, def = null });
                    Find.FactionManager = manager;
                    var comp = new Multiplayer.Client.MultiplayerWorldComp();
                    comp.factionData[0] = new object();
                    comp.factionData[30] = new object();
                    comp.factionData[32] = new object();
                    Multiplayer.Client.Multiplayer.WorldComp = comp;
                }

                public static bool Installable(int id) { Setup(); return Multiplayer.Client.FactionMoves.InstallableOrNull(id) != null; }
                public static bool Startable(int id) { Setup(); return Multiplayer.Client.FactionMoves.PlayerFactionOrNull(id) != null; }
            }
        }";
}
