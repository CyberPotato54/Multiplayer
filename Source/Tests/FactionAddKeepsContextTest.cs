using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// FactionManager.Add and Remove both call the private RecacheFactions, which sets ofPlayer to the first player faction.
/// Inside a tick or a command the pushed colony is often another one, and the rest of the push then reads the wrong
/// colony on every PC (spec 2.5, W0). The fixture compiles the client's FactionAddContext.cs with stand-ins whose
/// recache does what the game's does for ofPlayer, and runs the patch's prefix, the recache and the postfix in the
/// order Harmony runs them.
/// </summary>
[TestFixture]
public class FactionAddKeepsContextTest
{
    private const string PatchSource = "Factions/FactionAddContext.cs";
    private const string PatchType = "Multiplayer.Client.Factions.FactionAddContext";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileThePatch()
    {
        asm = ClientCompile.Compile("FactionAddContextUnderTest", [PatchSource], GameStandIns);
    }

    [SetUp]
    public void FreshGame() => CallStatic("Probe.Game", "Reset");

    [Test]
    public void InAWorldTick_TheRecacheKeepsThePushedColony()
    {
        SetFlag("SetTickingWorld", true);

        Assert.That(RecacheWithBPushed(), Is.EqualTo("B"));
    }

    [Test]
    public void InAMapTick_TheRecacheKeepsThePushedColony()
    {
        CallStatic("Probe.Game", "TickAMap");

        Assert.That(RecacheWithBPushed(), Is.EqualTo("B"));
    }

    [Test]
    public void InACommand_TheRecacheKeepsThePushedColony()
    {
        SetFlag("SetExecutingCmds", true);

        Assert.That(RecacheWithBPushed(), Is.EqualTo("B"));
    }

    [Test]
    public void OutsideTicksAndCommands_TheRecacheStands()
    {
        Assert.That(RecacheWithBPushed(), Is.EqualTo("A"));
    }

    [Test]
    public void WithoutAClient_TheRecacheStands()
    {
        CallStatic("Probe.Game", "RemoveClient");
        SetFlag("SetTickingWorld", true);

        Assert.That(RecacheWithBPushed(), Is.EqualTo("A"));
    }

    [Test]
    public void NotMultifaction_TheRecacheStands()
    {
        SetFlag("SetMultifaction", false);
        SetFlag("SetTickingWorld", true);

        Assert.That(RecacheWithBPushed(), Is.EqualTo("A"));
    }

    [Test]
    public void AFactionNoLongerListed_IsNotPutBack()
    {
        SetFlag("SetTickingWorld", true);

        Assert.That(RecacheWithBPushed(unlistB: true), Is.EqualTo("A"));
    }

    [Test]
    public void ThePatchTargetsRecacheFactions()
    {
        var patchClass = ClientSource.Root(PatchSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FactionAddContext");
        var attribute = patchClass.AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(Squash(attribute.ArgumentList!), Is.EqualTo("(typeof(FactionManager),\"RecacheFactions\")"));
    }

    // ---- Driving the compiled patch ----

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    // A, spectator and B are player factions in that list order and B is pushed. Harmony runs the prefix, the recache
    // and the postfix; the result is the name of ofPlayer afterwards.
    private string RecacheWithBPushed(bool unlistB = false)
    {
        var manager = CallStatic("Probe.Game", "NewManagerWithBPushed")!;

        var prefixArgs = new[] { manager, null };
        Patch("Prefix").Invoke(null, prefixArgs);
        manager.GetType().GetMethod("RecacheFactions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(manager, null);
        if (unlistB) CallStatic("Probe.Game", "Unlist", manager, "B");
        Patch("Postfix").Invoke(null, [manager, prefixArgs[1]]);

        return (string)CallStatic("Probe.Game", "OfPlayerName", manager)!;
    }

    private void SetFlag(string setter, bool value) => CallStatic("Probe.Game", setter, value);

    private MethodInfo Patch(string method) =>
        asm.GetType(PatchType)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private object? CallStatic(string type, string method, params object?[] args) =>
        asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, args);

    // Stand-ins for the game and client types FactionAddContext.cs reads, with the members it uses, and a probe. The
    // stand-in recache sets ofPlayer to the first player faction, as FactionManager.RecacheFactions does.
    private const string GameStandIns =
        """
        using System.Collections.Generic;

        namespace Verse
        {
            public class Map { }
        }

        namespace RimWorld
        {
            public class Faction
            {
                public string name;
                public bool IsPlayer;
            }

            public class FactionManager
            {
                public Faction ofPlayer;
                public List<Faction> allFactions = new List<Faction>();

                private void RecacheFactions()
                {
                    ofPlayer = null;
                    for (int i = 0; i < allFactions.Count; i++)
                    {
                        if (allFactions[i].IsPlayer)
                        {
                            ofPlayer = allFactions[i];
                            break;
                        }
                    }
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client = new object();
                public static MultiplayerGame game;
                public static bool ExecutingCmds;
            }

            public class MultiplayerGame
            {
                public Comp.MultiplayerGameComp gameComp;
            }

            public class AsyncTimeComp
            {
                public static Verse.Map tickingMap;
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

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.AsyncTime;
            using RimWorld;

            public static class Game
            {
                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { multifaction = true },
                    };
                    global::Multiplayer.Client.Multiplayer.ExecutingCmds = false;
                    AsyncWorldTimeComp.tickingWorld = false;
                    AsyncTimeComp.tickingMap = null;
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void SetMultifaction(bool value) =>
                    global::Multiplayer.Client.Multiplayer.game.gameComp.multifaction = value;
                public static void SetTickingWorld(bool value) => AsyncWorldTimeComp.tickingWorld = value;
                public static void SetExecutingCmds(bool value) => global::Multiplayer.Client.Multiplayer.ExecutingCmds = value;
                public static void TickAMap() => AsyncTimeComp.tickingMap = new Verse.Map();

                public static FactionManager NewManagerWithBPushed()
                {
                    var manager = new FactionManager();
                    manager.allFactions.Add(new Faction { name = "A", IsPlayer = true });
                    manager.allFactions.Add(new Faction { name = "Spectator", IsPlayer = true });
                    manager.allFactions.Add(new Faction { name = "B", IsPlayer = true });
                    manager.ofPlayer = manager.allFactions[2];
                    return manager;
                }

                public static void Unlist(FactionManager manager, string name) =>
                    manager.allFactions.RemoveAll(f => f.name == name);

                public static string OfPlayerName(FactionManager manager) => manager.ofPlayer?.name;
            }
        }
        """;
}
