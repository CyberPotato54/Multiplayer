using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// N25: the per-faction fan-out that <c>Storyteller.StorytellerTick</c>, <c>History.HistoryTick</c> and the lister patches
/// go through (<c>FactionRepeater.Template</c>). The class is cut out of the client file and compiled with stand-ins, then
/// driven by reflection. It visits each faction but the spectator in id order, each inside that faction's context, and a
/// processor that throws is logged without stopping the rest.
/// </summary>
[TestFixture]
public class FactionRepeaterTickTest
{
    private static Assembly? compiled;

    private static Assembly Asm => compiled ??= ClientCompile.CompileText("FactionRepeaterUnderTest", [FactionRepeaterText()], StandIns);

    private static string FactionRepeaterText() =>
        "using System; using System.Collections.Generic; using Multiplayer.Client.Factions; using RimWorld; using Verse;\n" +
        "namespace Multiplayer.Client { " +
        ClientSource.Root("Factions/FactionRepeater.cs").DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "FactionRepeater").ToFullString() + " }";

    private static Type Run => Asm.GetType("Probe.Run")!;

    private static object? Call(string method, params object?[] args) =>
        Run.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    private static T Read<T>(string field) => (T)Run.GetField(field, BindingFlags.Static | BindingFlags.Public)!.GetValue(null)!;

    [SetUp]
    public void SetUp() => Call("Reset");

    [Test]
    public void TheFanOut_VisitsEachNonSpectatorFaction_InIdOrder_InItsOwnContext()
    {
        Call("Fan", true, 0);

        Assert.That(Read<List<string>>("MapLog"), Is.EqualTo(new[]
        {
            "push 1", "data1", "pop", "push 2", "data2", "pop", "push 4", "data4", "pop",
        }));
        Assert.That(Read<bool>("Result"), Is.False, "the original method does not run");
        Assert.That(Read<List<string>>("Errors"), Is.Empty);
    }

    [Test]
    public void AProcessorThatThrows_IsLogged_AndTheOthersStillRun()
    {
        Call("Fan", true, 2);

        var log = Read<List<string>>("MapLog");
        var errors = Read<List<string>>("Errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("faction 2"));
        Assert.That(Read<List<string>>("Visited"), Is.EqualTo(new[] { "data1", "data2", "data4" }));
        Assert.That(log.Count(l => l.StartsWith("push")), Is.EqualTo(3));
        Assert.That(log.Count(l => l == "pop"), Is.EqualTo(3), "every push has its pop");
        Assert.That(Read<bool>("Result"), Is.False);
        Assert.That(Read<bool>("Ignore"), Is.False);
    }

    [Test]
    public void TheIgnoreFlag_IsSetDuringTheFanOut_AndClearedAfter()
    {
        Call("FanNested");

        Assert.That(Read<bool>("InsideFlag"), Is.True, "set while a processor runs");
        Assert.That(Read<bool>("NestedResult"), Is.True, "a nested call runs the original");
        Assert.That(Read<List<string>>("NestedVisited"), Is.Empty, "and visits nothing");
        Assert.That(Read<bool>("Ignore"), Is.False, "cleared after the call");
        Assert.That(Read<List<string>>("Visited"), Is.EqualTo(new[] { "data1", "data2", "data4" }));
    }

    [Test]
    public void WithoutAClient_TheOriginalRuns()
    {
        Call("SetClient", false);
        Call("Fan", true, 0);

        Assert.That(Read<bool>("Result"), Is.True);
        Assert.That(Read<List<string>>("Visited"), Is.Empty);
        Assert.That(Read<List<string>>("MapLog"), Is.Empty);
        Assert.That(Read<bool>("Ignore"), Is.False);
    }

    [Test]
    public void WithoutASpectator_EveryFactionIsVisited()
    {
        // outside a multifaction game there is no world comp and no spectator id to skip
        Call("SetNoSpectator");
        Call("Fan", true, 0);

        Assert.That(Read<List<string>>("Visited"), Is.EqualTo(new[] { "data1", "data2", "data3", "data4" }));
    }

    [Test]
    public void AMapLessFanOut_StillVisitsEveryFaction()
    {
        // StorytellerTickPatch and HistoryTickPatch pass null for the map
        Call("Fan", false, 0);

        Assert.That(Read<bool>("Result"), Is.False);
        Assert.That(Read<List<string>>("Visited"), Is.EqualTo(new[] { "data1", "data2", "data4" }));
        Assert.That(Read<List<string>>("Errors"), Is.Empty);
    }

    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public class Map { public List<string> log = new List<string>(); }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) => errors.Add(text);
            }
        }

        namespace RimWorld
        {
            public class Faction { public static Faction OfPlayer = new Faction(); public int loadID; }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class FactionExtensions
            {
                public static void PushFaction(this Verse.Map map, int id) => map?.log.Add("push " + id);
                public static void PopFaction(this Verse.Map map) => map?.log.Add("pop");
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static MultiplayerWorldComp WorldComp;
            }

            public class MultiplayerWorldComp { public RimWorld.Faction spectatorFaction; }
        }

        namespace Probe
        {
            using Verse;

            public static class Run
            {
                public static bool Ignore;
                public static bool Result, InsideFlag, NestedResult;
                public static List<string> Visited = new List<string>();
                public static List<string> NestedVisited = new List<string>();
                public static List<string> MapLog = new List<string>();
                public static List<string> Errors = new List<string>();

                static SortedDictionary<int, string> Factions() => new SortedDictionary<int, string>
                {
                    { 1, "data1" }, { 2, "data2" }, { 3, "data3" }, { 4, "data4" },
                };

                public static void Reset()
                {
                    Ignore = false;
                    Result = InsideFlag = NestedResult = false;
                    Visited = new List<string>();
                    NestedVisited = new List<string>();
                    MapLog = new List<string>();
                    Verse.Log.errors.Clear();
                    Errors = Verse.Log.errors;
                    Multiplayer.Client.Multiplayer.Client = new object();
                    // Faction 3 is the spectator
                    Multiplayer.Client.Multiplayer.WorldComp =
                        new Multiplayer.Client.MultiplayerWorldComp { spectatorFaction = new RimWorld.Faction { loadID = 3 } };
                }

                public static void SetNoSpectator() => Multiplayer.Client.Multiplayer.WorldComp = null;

                public static void SetClient(bool on) => Multiplayer.Client.Multiplayer.Client = on ? new object() : null;

                // throwOn: the faction number whose processor throws after visiting, 0 for none
                public static void Fan(bool useMap, int throwOn)
                {
                    var map = useMap ? new Map() : null;
                    MapLog = map?.log ?? new List<string>();
                    Result = Multiplayer.Client.FactionRepeater.Template(Factions(), d =>
                    {
                        map?.log.Add(d);
                        Visited.Add(d);
                        if (d == "data" + throwOn) throw new InvalidOperationException("processor failed");
                    }, map, ref Ignore);
                }

                // A processor that runs the template again while the flag is set, as a nested fan-out would
                public static void FanNested()
                {
                    var map = new Map();
                    Result = Multiplayer.Client.FactionRepeater.Template(Factions(), d =>
                    {
                        Visited.Add(d);
                        InsideFlag = Ignore;
                        NestedResult = Multiplayer.Client.FactionRepeater.Template(Factions(), x => NestedVisited.Add(x), map, ref Ignore);
                    }, map, ref Ignore);
                    MapLog = map.log;
                }
            }
        }
        """;
}
