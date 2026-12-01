using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// BIO-5: a baby whose naming deadline has passed gets the generated default name from <c>Pawn.TickRare</c>, inside its own
/// map's tick. The behaviour tests compile the patch with stand-ins for the game types and drive <c>Apply</c> by
/// reflection; the wiring tests read the patch's and the sync delegates' syntax.
/// </summary>
[TestFixture]
public class BabyNamingDeadlineTest
{
    private const string PatchSource = "Patches/BabyNamingDeadline.cs";
    private const string Wiring = "Wiring";

    private static Assembly? compiled;

    // Common is net48, so the compiled file also needs the reference mscorlib to bind its types
    private static Assembly Asm => compiled ??= ClientCompile.Compile("BabyNamingUnderTest", [PatchSource], StandIns,
        typeof(Multiplayer.Common.BabyNamingRule).Assembly.Location,
        Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll"));

    private static MethodInfo Call(string name) =>
        Asm.GetType("Probe.Game")!.GetMethod(name, BindingFlags.Static | BindingFlags.Public)!;

    private static object? Run(string name, params object?[] args) => Call(name).Invoke(null, args);

    [SetUp]
    public void SetUp() => Run("Reset");

    /// <summary>A pawn with a placeholder name on the map that is ticking, with the clock at <paramref name="ticks"/>.</summary>
    private static int Baby(int id, int deadline, int ticks, string first = "Baby", string? nick = null, string last = "Rigtest")
    {
        Run("SetTicks", ticks);
        return (int)Run("NewPawn", id, first, nick, last, deadline)!;
    }

    private static string First(int p) => (string)Run("First", p)!;
    private static string? Nick(int p) => (string?)Run("RawNick", p);
    private static string Last(int p) => (string)Run("Last", p)!;
    private static int Deadline(int p) => (int)Run("Deadline", p)!;
    private static bool Apply(int p) => (bool)Run("Apply", p)!;
    private static object NameOf(int p) => Run("NameObject", p)!;

    // ---- Behaviour ----

    [Test]
    public void ADueBaby_OnItsMapsOwnTick_GetsTheGeneratedFirstName_KeepsTheLastName()
    {
        var p = Baby(42, deadline: 100, ticks: 101);

        Assert.That(Apply(p), Is.True);
        Assert.That(First(p), Is.EqualTo("Gen42"));
        Assert.That(Nick(p), Is.Null);
        Assert.That(Last(p), Is.EqualTo("Rigtest"));
        Assert.That(Deadline(p), Is.EqualTo(-1));
    }

    [Test]
    public void ANickThatWasSet_IsKept()
    {
        var p = Baby(42, deadline: 100, ticks: 101, nick: "Tiny");

        Assert.That(Apply(p), Is.True);
        Assert.That(First(p), Is.EqualTo("Gen42"));
        Assert.That(Nick(p), Is.EqualTo("Tiny"));
        Assert.That(Last(p), Is.EqualTo("Rigtest"));
    }

    [Test]
    public void TheSamePawnId_GivesTheSameName_AnotherId_AnotherName()
    {
        var a = Baby(7, 100, 101);
        var b = Baby(7, 100, 101);
        var c = Baby(8, 100, 101);
        Apply(a);
        Apply(b);
        Apply(c);

        Assert.That(First(b), Is.EqualTo(First(a)));
        Assert.That(First(c), Is.Not.EqualTo(First(a)));
    }

    [Test]
    public void TheRandStack_IsBalanced_AfterTheName()
    {
        Apply(Baby(42, 100, 101));

        Assert.That(Run("RandDepth"), Is.EqualTo(0));
        Assert.That(Run("RandPushes"), Is.EqualTo(1));
    }

    [TestCase(100, 100, TestName = "ADeadlineNotPassed_TheDeadlineTickItself")]
    [TestCase(100, 99, TestName = "ADeadlineNotPassed_OneTickBefore")]
    public void ADeadlineNotPassed_ChangesNothing(int deadline, int ticks)
    {
        var p = Baby(42, deadline, ticks);
        var before = NameOf(p);

        Assert.That(Apply(p), Is.False);
        Assert.That(NameOf(p), Is.SameAs(before));
        Assert.That(First(p), Is.EqualTo("Baby"));
        Assert.That(Deadline(p), Is.EqualTo(deadline));
        Assert.That(Run("RandPushes"), Is.EqualTo(0));
    }

    [Test]
    public void NoPendingNaming_ChangesNothing()
    {
        var p = Baby(42, deadline: -1, ticks: 5000);
        var before = NameOf(p);

        Assert.That(Apply(p), Is.False);
        Assert.That(NameOf(p), Is.SameAs(before));
        Assert.That(Deadline(p), Is.EqualTo(-1));
    }

    [Test]
    public void AnotherMapsTick_ChangesNothing()
    {
        var p = Baby(42, 100, 101);
        Run("SetTicking", "other");

        Assert.That(Apply(p), Is.False);
        Assert.That(First(p), Is.EqualTo("Baby"));
        Assert.That(Deadline(p), Is.EqualTo(100));
    }

    [Test]
    public void NoTickingMap_ChangesNothing()
    {
        var p = Baby(42, 100, 101);
        Run("SetTicking", "none");

        Assert.That(Apply(p), Is.False);
        Assert.That(First(p), Is.EqualTo("Baby"));
        Assert.That(Deadline(p), Is.EqualTo(100));
    }

    [Test]
    public void ABabyNotOnAMap_ChangesNothing()
    {
        var p = Baby(42, 100, 101);
        Run("SetOnMap", p, false);

        Assert.That(Apply(p), Is.False);
        Assert.That(First(p), Is.EqualTo("Baby"));
        Assert.That(Deadline(p), Is.EqualTo(100));
    }

    [Test]
    public void WithoutAClient_ChangesNothing()
    {
        var p = Baby(42, 100, 101);
        Run("SetClient", false);

        Assert.That(Apply(p), Is.False);
        Assert.That(First(p), Is.EqualTo("Baby"));
        Assert.That(Deadline(p), Is.EqualTo(100));
    }

    [Test]
    public void ANameAlreadyChosen_IsKept_AndTheDeadlineCleared()
    {
        var p = Baby(42, 100, 101, first: "Chosen");
        var before = NameOf(p);

        Assert.That(Apply(p), Is.True);
        Assert.That(NameOf(p), Is.SameAs(before));
        Assert.That(First(p), Is.EqualTo("Chosen"));
        Assert.That(Deadline(p), Is.EqualTo(-1));
        Assert.That(Run("RandPushes"), Is.EqualTo(0));
    }

    [Test]
    public void ANameGeneratorThatThrows_ClearsTheDeadline_KeepsTheName_AndBalancesRand()
    {
        var p = Baby(42, 100, 101);
        var before = NameOf(p);
        Run("SetThrow", true);

        Assert.Throws<TargetInvocationException>(() => Apply(p));
        Assert.That(Deadline(p), Is.EqualTo(-1));
        Assert.That(NameOf(p), Is.SameAs(before));
        Assert.That(Run("RandDepth"), Is.EqualTo(0));

        // The next rare tick finds no pending naming and does not ask the generator again
        Run("SetThrow", false);
        Assert.That(Apply(p), Is.False);
    }

    [Test]
    public void AnEmptyGeneratedFirstName_UsesNothing_AndKeepsThePlaceholder()
    {
        var p = Baby(42, 100, 101);
        var before = NameOf(p);
        Run("SetEmptyFirst", true);

        Assert.That(Apply(p), Is.True);
        Assert.That(NameOf(p), Is.SameAs(before));
        Assert.That(Deadline(p), Is.EqualTo(-1));
    }

    [Test]
    public void AnEmptyLastName_UsesTheGeneratedNameWhole()
    {
        var p = Baby(42, 100, 101, last: "");

        Assert.That(Apply(p), Is.True);
        Assert.That(First(p), Is.EqualTo("Gen42"));
        Assert.That(Nick(p), Is.EqualTo("gen-nick"));
        Assert.That(Last(p), Is.EqualTo("Generated"));
        Assert.That(Deadline(p), Is.EqualTo(-1));
    }

    // ---- Wiring ----

    [Test, Category(Wiring)]
    public void TheNamingPatch_TargetsPawnTickRare()
    {
        var patchClass = ClientSource.Root(PatchSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "BabyNamingDeadline");
        var attribute = patchClass.AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(attribute.ArgumentList!.Arguments.Select(a => a.ToString()),
            Is.EqualTo(new[] { "typeof(Pawn)", "nameof(Pawn.TickRare)" }));
        Assert.That(patchClass.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), Does.Contain("Postfix"));
    }

    [Test, Category(Wiring)]
    public void TheNamingPatch_ReadsNoUiOrLocalState()
    {
        string[] forbidden =
        [
            "Faction.OfPlayer", "Find.CurrentMap", "Find.WindowStack", "Find.LetterStack", "Messages", "UI.", "Time.",
            "WorldRendererUtility", "Multiplayer.RealPlayerFaction"
        ];

        var nodes = ClientSource.Root(PatchSource).DescendantNodes()
            .Where(n => n is MemberAccessExpressionSyntax or IdentifierNameSyntax)
            .Select(n => n.ToString())
            .ToList();
        var hits = nodes.Where(n => forbidden.Any(f => n.StartsWith(f, StringComparison.Ordinal))).ToList();

        Assert.That(nodes, Is.Not.Empty);
        Assert.That(hits, Is.Empty);
    }

    [Test, Category(Wiring)]
    public void TheOldDefaultChoice_IsGone()
    {
        var text = File.ReadAllText(ClientSource.File("Syncing/Game/SyncDelegates.cs"));

        Assert.That(text, Does.Not.Contain("SetBabyName"));
        Assert.That(text, Does.Contain("GiveTimeToNameStillborn"));
    }

    // ---- Stand-ins ----

    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public abstract class Name { public abstract bool IsValid { get; } }

            public class NameTriple : Name
            {
                private string firstInt, nickInt, lastInt;
                public string First => firstInt;
                public string Last => lastInt;
                public string Nick => !string.IsNullOrEmpty(nickInt) ? nickInt : First;
                public bool NickSet => !string.IsNullOrEmpty(nickInt);
                public string RawNick => nickInt;
                public override bool IsValid => !string.IsNullOrEmpty(First) && !string.IsNullOrEmpty(Last);

                public NameTriple(string first, string nick, string last)
                {
                    firstInt = first.Trim();
                    nickInt = nick?.Trim();
                    lastInt = last.Trim();
                }
            }

            public class NameSingle : Name
            {
                public string Name { get; }
                public NameSingle(string name) { Name = name; }
                public override bool IsValid => !string.IsNullOrEmpty(Name);
            }

            public enum NameStyle { Full, Numeric }

            public class Map { }

            public class Pawn_GeneTracker { public RimWorld.XenotypeDef Xenotype; }

            public class Pawn
            {
                public Name Name { get; set; }
                public int babyNamingDeadline = -1;
                public int thingIDNumber;
                public Map MapHeld { get; set; }
                public Pawn_GeneTracker genes;
                public void TickRare() { }
            }

            public class TickManager { public int TicksGame; }

            public static class Find
            {
                public static TickManager TickManager = new TickManager();
            }

            public static class Rand
            {
                public static int seed;
                public static int Depth;
                public static int Pushes;
                public static int Seed { set { seed = value; } }
                public static void PushState() { Depth++; Pushes++; }
                public static void PopState() { Depth--; }
            }

            public struct TaggedString
            {
                private readonly string text;
                public TaggedString(string text) { this.text = text; }
                public TaggedString CapitalizeFirst() => new TaggedString(text);
                public static implicit operator string(TaggedString s) => s.text;
            }

            public static class TranslateExtensions
            {
                public static TaggedString Translate(this string key) => new TaggedString(key);
            }
        }

        namespace RimWorld
        {
            using Verse;

            public class XenotypeDef { }

            public static class PawnBioAndNameGenerator
            {
                public static bool Throw;
                public static bool ReturnEmptyFirst;

                public static Name GeneratePawnName(Pawn pawn, NameStyle style = NameStyle.Full, string forcedLastName = null,
                    bool forceNoNick = false, XenotypeDef xenotype = null)
                {
                    if (Throw) throw new InvalidOperationException("name generator failed");
                    return new NameTriple(ReturnEmptyFirst ? "" : "Gen" + Rand.seed, "gen-nick", "Generated");
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer { public static object Client; }

            public static class AsyncTimeComp { public static Verse.Map tickingMap; }
        }

        namespace Probe
        {
            using Verse;

            public static class Game
            {
                static readonly List<Pawn> pawns = new List<Pawn>();
                static Map map, otherMap;

                public static void Reset()
                {
                    pawns.Clear();
                    map = new Map();
                    otherMap = new Map();
                    Multiplayer.Client.Multiplayer.Client = new object();
                    Multiplayer.Client.AsyncTimeComp.tickingMap = map;
                    Find.TickManager.TicksGame = 0;
                    Rand.Depth = 0;
                    Rand.Pushes = 0;
                    Rand.seed = 0;
                    RimWorld.PawnBioAndNameGenerator.Throw = false;
                    RimWorld.PawnBioAndNameGenerator.ReturnEmptyFirst = false;
                }

                public static void SetTicks(int ticks) => Find.TickManager.TicksGame = ticks;
                public static void SetClient(bool on) => Multiplayer.Client.Multiplayer.Client = on ? new object() : null;
                public static void SetThrow(bool on) => RimWorld.PawnBioAndNameGenerator.Throw = on;
                public static void SetEmptyFirst(bool on) => RimWorld.PawnBioAndNameGenerator.ReturnEmptyFirst = on;
                public static void SetOnMap(int p, bool on) => pawns[p].MapHeld = on ? map : null;

                public static void SetTicking(string which) =>
                    Multiplayer.Client.AsyncTimeComp.tickingMap = which == "own" ? map : which == "other" ? otherMap : null;

                public static int NewPawn(int id, string first, string nick, string last, int deadline)
                {
                    pawns.Add(new Pawn
                    {
                        thingIDNumber = id, babyNamingDeadline = deadline, MapHeld = map,
                        Name = new NameTriple(first, nick, last)
                    });
                    return pawns.Count - 1;
                }

                public static bool Apply(int p)
                {
                    var type = typeof(Game).Assembly.GetType("Multiplayer.Client.Patches.BabyNamingDeadline");
                    var method = type.GetMethod("Apply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    return (bool)method.Invoke(null, new object[] { pawns[p] });
                }

                public static string First(int p) => ((NameTriple)pawns[p].Name).First;
                public static string Last(int p) => ((NameTriple)pawns[p].Name).Last;
                public static string RawNick(int p) => ((NameTriple)pawns[p].Name).RawNick;
                public static int Deadline(int p) => pawns[p].babyNamingDeadline;
                public static object NameObject(int p) => pawns[p].Name;
                public static int RandDepth() => Rand.Depth;
                public static int RandPushes() => Rand.Pushes;
            }
        }
        """;
}
