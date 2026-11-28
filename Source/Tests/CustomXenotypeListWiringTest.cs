using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// XENO-1: creating a colony keeps the world's custom xenotype list the same on every PC. <c>PrepForMapGen</c> adds the
/// custom xenotypes of the static starting pawn requests, which only the creating PC holds, and the configure page's
/// <c>PostIdeoChosen</c> clears and refills the list on one PC. The wiring tests read the client files' syntax trees;
/// the behaviour tests compile the page with stand-ins and run it.
/// </summary>
[TestFixture]
public class CustomXenotypeListWiringTest
{
    private const string CreatorSource = "Factions/FactionCreator.cs";
    private const string PageSource = "Factions/Page_ConfigureStartingPawns_Multifaction.cs";
    private const string Wiring = "Wiring";

    private static Assembly? compiled;

    // Compiled on first use, so the wiring tests run even when the file does not compile against the stand-ins.
    private static Assembly Asm => compiled ??= ClientCompile.Compile("CustomXenotypeUnderTest", [PageSource], StandIns);

    // ---- Wiring ----

    [Test, Category(Wiring)]
    public void TheMapGeneration_ClearsTheLocalStartingRequests_ThroughPrepForMapGen_AndPutsThemBack()
    {
        var body = ClientSource.Method(CreatorSource, "FactionCreator", "GenerateNewMap").Body!;
        var statements = body.Statements.Select(s => s.ToString()).ToList();

        var nullFaction = statements.FindIndex(s => s == "Find.GameInitData.playerFaction = null;");
        var saved = statements.FindIndex(s => s.Contains("savedRequests") && s.Contains("new List<PawnGenerationRequest>(startingRequests)"));
        var clear = statements.FindIndex(s => s == "startingRequests.Clear();");
        var tryIndex = body.Statements.ToList().FindIndex(s => s is TryStatementSyntax);

        Assert.That(statements.Any(s => s.Contains("startingRequests = StartingPawnUtility.StartingAndOptionalPawnGenerationRequests;")));
        Assert.That(nullFaction, Is.GreaterThanOrEqualTo(0));
        Assert.That(saved, Is.GreaterThan(nullFaction));
        Assert.That(clear, Is.GreaterThan(saved));
        Assert.That(tryIndex, Is.GreaterThan(clear));

        var tryStatement = (TryStatementSyntax)body.Statements[tryIndex];
        Assert.That(tryStatement.Block.Statements.Select(s => s.ToString()), Does.Contain("Find.GameInitData.PrepForMapGen();"));

        var restore = tryStatement.Finally!.Block.Statements.Select(s => s.ToString()).ToList();
        Assert.That(restore, Is.EqualTo(new[] { "startingRequests.Clear();", "startingRequests.AddRange(savedRequests);" }));
    }

    [Test, Category(Wiring)]
    public void ThePages_KeepTheWorldsCustomXenotypes_AroundPostIdeoChosen()
    {
        var method = ClientSource.Method(PageSource, "Page_ConfigureStartingPawns_Multifaction", "GeneratingPawns");
        var body = method.Body!;

        var copy = body.Statements.OfType<LocalDeclarationStatementSyntax>().Single().ToString();
        Assert.That(copy, Does.Contain("Multiplayer.Client != null"));
        Assert.That(copy, Does.Contain("new List<CustomXenotype>(Current.Game.customXenotypeDatabase.customXenotypes)"));

        var tryStatement = body.Statements.OfType<TryStatementSyntax>().Single();
        Assert.That(tryStatement.Block.ToString(), Does.Contain("_scenario.PostIdeoChosen();"));
        Assert.That(body.Statements.IndexOf(tryStatement), Is.GreaterThan(0));

        var restore = tryStatement.Finally!.Block.ToString();
        Assert.That(restore, Does.Contain("saved != null"));
        Assert.That(restore, Does.Contain("customXenotypes"));
        Assert.That(restore, Does.Contain(".Clear()"));
        Assert.That(restore, Does.Contain(".AddRange(saved)"));
    }

    // ---- Behaviour: the page ----

    [SetUp]
    public void FreshWorld()
    {
        if (TestContext.CurrentContext.Test.Properties["Category"].Contains(Wiring)) return;
        Call("Reset");
    }

    [Test]
    public void TheList_IsTheSameAfterPostIdeoChosen_AsBefore()
    {
        Assert.That(Call("Open"), Is.EqualTo("one,two"));
        Assert.That(Call("Refilled"), Is.True, "the scenario's PostIdeoChosen ran");
    }

    [Test]
    public void TheListObject_IsTheSame_AfterThePage()
    {
        var before = Call("ListIdentity");

        Call("Open");

        Assert.That(Call("ListIdentity"), Is.EqualTo(before));
    }

    [Test]
    public void ThePostIdeoChosenThatThrows_StillRestoresTheList()
    {
        Call("ThrowInPostIdeo");

        Assert.That(Call("OpenThrowing"), Is.EqualTo("one,two"));
    }

    [Test]
    public void WithNoClient_TheListIsLeftToPostIdeoChosen()
    {
        Call("RemoveClient");

        Assert.That(Call("Open"), Is.EqualTo("from-scenario"));
    }

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.World")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for the game types the page reads. The scenario's PostIdeoChosen clears the world's custom xenotype list
    // and puts another entry in, as the game does.
    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;

        namespace UnityEngine
        {
            public struct Rect { }
        }

        namespace Verse
        {
            using RimWorld;

            public enum ProgramState { Entry, Playing }

            public class GameInitData
            {
                public Faction playerFaction;
            }

            public class Game
            {
                public GameInitData InitData = new GameInitData();
                public CustomXenotypeDatabase customXenotypeDatabase = new CustomXenotypeDatabase();
            }

            public static class Current
            {
                public static Game Game;
                public static ProgramState programStateInt;
            }

            public static class Find
            {
                public static Scenario Scenario;
                public static FactionManager FactionManager;
            }
        }

        namespace RimWorld
        {
            public class FactionDef { }

            public class CustomXenotype
            {
                public string name;
            }

            public class CustomXenotypeDatabase
            {
                public List<CustomXenotype> customXenotypes = new List<CustomXenotype>();
            }

            public class Faction
            {
                public bool temporary;
            }

            public class FactionGeneratorParms
            {
                public FactionGeneratorParms(FactionDef def) { }
            }

            public static class FactionGenerator
            {
                public static Faction NewGeneratedFaction(FactionGeneratorParms parms) => new Faction();
            }

            public class FactionManager
            {
                public List<Faction> toRemove = new List<Faction>();
                public void AddKeepingOfPlayer(Faction f) { }
                public void RemoveKeepingOfPlayer(Faction f) { }
            }

            public class PlayerFactionPart
            {
                public FactionDef factionDef = new FactionDef();
            }

            public class Scenario
            {
                public PlayerFactionPart playerFaction = new PlayerFactionPart();
                public Action OnPostIdeoChosen;

                public void PostIdeoChosen() => OnPostIdeoChosen();
            }

            public class Page_ConfigureStartingPawns
            {
                public virtual void PreOpen() { }
                public virtual void PostOpen() { }
                public virtual void DoWindowContents(UnityEngine.Rect rect) { }
                public virtual bool CanDoNext() => true;
                public virtual void PostClose() { }
                public virtual void DoNext() { }
                public virtual void DoBack() { }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class CreationScenario
            {
                public static IDisposable Enter() => new Scope();

                private class Scope : IDisposable
                {
                    public void Dispose() { }
                }
            }
        }

        namespace Probe
        {
            using System.Linq;
            using RimWorld;
            using Verse;

            public static class World
            {
                private static List<CustomXenotype> List => Current.Game.customXenotypeDatabase.customXenotypes;
                public static bool refilled;
                public static bool throws;

                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    Current.Game = new Game();
                    Current.programStateInt = ProgramState.Playing;
                    Find.FactionManager = new FactionManager();
                    refilled = false;
                    throws = false;
                    List.Add(new CustomXenotype { name = "one" });
                    List.Add(new CustomXenotype { name = "two" });
                    Find.Scenario = new Scenario
                    {
                        OnPostIdeoChosen = () =>
                        {
                            List.Clear();
                            List.Add(new CustomXenotype { name = "from-scenario" });
                            refilled = true;
                            if (throws) throw new InvalidOperationException("scenario");
                        },
                    };
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void ThrowInPostIdeo() => throws = true;
                public static bool Refilled() => refilled;
                public static int ListIdentity() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(List);

                public static string Open()
                {
                    var page = (Page_ConfigureStartingPawns)Activator.CreateInstance(
                        typeof(global::Multiplayer.Client.Factions.CreationScenario).Assembly.GetType(
                            "Multiplayer.Client.Factions.Page_ConfigureStartingPawns_Multifaction")!, true)!;
                    page.PreOpen();
                    return string.Join(",", List.Select(x => x.name));
                }

                public static string OpenThrowing()
                {
                    try { Open(); }
                    catch (System.Reflection.TargetInvocationException) { }
                    catch (InvalidOperationException) { }
                    return string.Join(",", List.Select(x => x.name));
                }
            }
        }
        """;
}
