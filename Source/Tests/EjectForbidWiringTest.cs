using Microsoft.CodeAnalysis;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// X1: a book ejected from a bookcase and apparel ejected from an outfit stand are forbidden, as in single player. The
/// forbid runs inside the synced command, so every PC sets it. The wiring tests read the client files' syntax trees; the
/// behaviour tests compile the stand's postfix with stand-ins and run it.
/// </summary>
[TestFixture]
public class EjectForbidWiringTest
{
    private const string SyncSource = "Syncing/Game/SyncMethods.cs";
    private const string PatchSource = "Patches/EjectForbid.cs";
    private const string Wiring = "Wiring";

    private static Assembly? compiled;

    // Compiled on first use, so the wiring tests run even when the file does not compile against the stand-ins.
    private static Assembly Asm => compiled ??= ClientCompile.Compile("EjectForbidUnderTest", [PatchSource], StandIns);

    // ---- Wiring ----

    private static MethodDeclarationSyntax Bookcase() =>
        ClientSource.Method(SyncSource, "SyncMethods", "DoSyncBookcaseTryDrop");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax Postfix() =>
        ClientSource.Method(PatchSource, "OutfitStandEjectForbids", "Postfix");

    private static IEnumerable<AssignmentExpressionSyntax> Forbids(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(a => a.Left.ToString().EndsWith("Forbidden"));

    [Test, Category(Wiring)]
    public void TheBookcaseEject_ForbidsTheDroppedBook()
    {
        var method = Bookcase();
        var body = method.Body!.ToString();

        Assert.That(method.ParameterList.ToString(),
            Is.EqualTo("(Building_Bookcase bookcase, Thing thing, IntVec3 dropLoc, Map map, ThingPlaceMode mode, int count, out Thing resultingThing)"));
        Assert.That(method.AttributeLists.ToString(), Does.Contain("SyncMethod"));
        Assert.That(body, Does.Contain("owner.TryDrop("));
        Assert.That(body, Does.Contain("TryGetComp(out CompForbiddable"));
        Assert.That(body.IndexOf("owner.TryDrop(", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("TryGetComp(", StringComparison.Ordinal)));

        var forbid = Forbids(method).Single();
        Assert.That(forbid.Right.ToString(), Is.EqualTo("true"));
        var test = forbid.Ancestors().OfType<IfStatementSyntax>().First().Condition.ToString();
        Assert.That(test, Does.Contain("resultingThing != null"));
        Assert.That(test, Does.Contain("TryGetComp(out CompForbiddable"));
        // The forbid runs only when the drop succeeded: the success flag is the first operand of the test, and the
        // method returns that flag.
        Assert.That(body, Does.Contain("bool dropped = owner.TryDrop("));
        Assert.That(Squash(test), Does.StartWith("dropped&&"));
        Assert.That(body, Does.Contain("return dropped;"));
    }

    [Test, Category(Wiring)]
    public void TheOutfitStandEject_ForbidsOnlyInACommand()
    {
        var patch = ClientSource.Root(PatchSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "OutfitStandEjectForbids");
        var attribute = patch.AttributeLists.ToString();

        Assert.That(attribute, Does.Contain("typeof(Building_OutfitStand)"));
        Assert.That(attribute, Does.Contain("nameof(Building_OutfitStand.TryDrop)"));
        Assert.That(attribute, Does.Contain("typeof(Thing), typeof(IntVec3), typeof(ThingPlaceMode), typeof(int), typeof(Thing)"));
        Assert.That(attribute, Does.Contain("ArgumentType.Out"));

        var postfix = Postfix();
        Assert.That(postfix.ParameterList.ToString(), Is.EqualTo("(bool __result, Thing dropped)"));

        var guard = postfix.Body!.Statements.OfType<IfStatementSyntax>().First();
        Assert.That(guard.Statement.ToString(), Does.Contain("return"));
        var condition = guard.Condition.ToString();
        Assert.That(condition, Does.Contain("Multiplayer.Client == null"));
        Assert.That(condition, Does.Contain("!Multiplayer.ExecutingCmds"));
        Assert.That(condition, Does.Contain("!__result"));
        Assert.That(condition, Does.Contain("dropped == null"));
    }

    [Test, Category(Wiring)]
    public void AFailedEject_ForbidsNothing()
    {
        // The bookcase forbid sits inside the success test; the stand's forbid comes after the guard that returns
        // on a failed drop.
        var bookcaseForbid = Forbids(Bookcase()).Single();
        Assert.That(bookcaseForbid.Ancestors().OfType<IfStatementSyntax>().Any(), Is.True);

        var postfix = Postfix();
        var forbid = Forbids(postfix).Single();
        var guard = postfix.Body!.Statements.OfType<IfStatementSyntax>().First();
        Assert.That(forbid.SpanStart, Is.GreaterThan(guard.Span.End));
        Assert.That(guard.Condition.ToString(), Does.Contain("!__result"));
    }

    // ---- Behaviour: the outfit stand's postfix ----

    [SetUp]
    public void FreshWorld()
    {
        if (TestContext.CurrentContext.Test.Properties["Category"].Contains(Wiring)) return;
        Call("Reset");
    }

    [Test]
    public void ASuccessfulDrop_InACommand_ForbidsTheThing()
    {
        var thing = Call("NewThing", true)!;

        Postfix(true, thing);

        Assert.That(Call("IsForbidden", thing), Is.True);
    }

    [Test]
    public void AFailedDrop_InACommand_ForbidsNothing()
    {
        var thing = Call("NewThing", true)!;

        Postfix(false, thing);

        Assert.That(Call("IsForbidden", thing), Is.False);
    }

    [Test]
    public void ADropWithNoThing_DoesNotThrow()
    {
        Assert.DoesNotThrow(() => Postfix(true, null));
    }

    [Test]
    public void ADropOutsideACommand_ForbidsNothing()
    {
        var thing = Call("NewThing", true)!;
        Call("SetExecutingCmds", false);

        Postfix(true, thing);

        Assert.That(Call("IsForbidden", thing), Is.False);
    }

    [Test]
    public void ADropWithNoClient_ForbidsNothing()
    {
        var thing = Call("NewThing", true)!;
        Call("RemoveClient");

        Postfix(true, thing);

        Assert.That(Call("IsForbidden", thing), Is.False);
    }

    [Test]
    public void AThingWithoutAForbiddableComp_IsLeftAlone()
    {
        var thing = Call("NewThing", false)!;

        Assert.DoesNotThrow(() => Postfix(true, thing));
    }

    // ---- Driving the compiled file ----

    private static void Postfix(bool result, object? dropped) =>
        Asm.GetType("Multiplayer.Client.Patches.OutfitStandEjectForbids")!
            .GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, [result, dropped]);

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.World")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    private const string StandIns =
        """
        namespace Verse
        {
            public struct IntVec3 { }

            public enum ThingPlaceMode { Direct, Near }

            public class ThingComp { }

            public class Thing
            {
                public Verse.CompForbiddable forbiddable;
            }

            public class CompForbiddable : ThingComp
            {
                public bool Forbidden;
            }

            public static class ThingCompUtility
            {
                public static bool TryGetComp<T>(this Thing thing, out T comp) where T : class
                {
                    comp = thing.forbiddable as T;
                    return comp != null;
                }
            }
        }

        namespace RimWorld
        {
            public class Building_OutfitStand
            {
                public bool TryDrop(Verse.Thing thing, Verse.IntVec3 cell, Verse.ThingPlaceMode mode, int count, out Verse.Thing dropped)
                {
                    dropped = null;
                    return false;
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static bool ExecutingCmds;
            }
        }

        namespace Probe
        {
            using Verse;

            public static class World
            {
                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.ExecutingCmds = true;
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void SetExecutingCmds(bool value) => global::Multiplayer.Client.Multiplayer.ExecutingCmds = value;

                public static Thing NewThing(bool forbiddable) =>
                    new Thing { forbiddable = forbiddable ? new CompForbiddable() : null };

                public static bool IsForbidden(Thing thing) => thing.forbiddable != null && thing.forbiddable.Forbidden;
            }
        }
        """;
}
