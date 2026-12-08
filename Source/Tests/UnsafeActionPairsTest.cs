using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// A guard (the greyed button) and its cancel (the refusal in the command) of this branch are one all-or-nothing pair
/// (v0.1.3 DLC fix round, M4): the pair's Resolve looks up everything the pair patches and answers once, and every class
/// of the pair returns that answer from its Prepare. UnsafeActionPairs is compiled from the client file next to a Log
/// stand-in; the wiring is read as syntax.
/// </summary>
[TestFixture]
public class UnsafeActionPairsTest
{
    private const string Ns = "Multiplayer.Client.Guardrails.";

    private const string StandIns = """
        namespace Verse
        {
            public static class Log
            {
                public static System.Collections.Generic.List<string> Errors = new System.Collections.Generic.List<string>();
                public static void Error(string text) { Errors.Add(text); }
            }
        }

        namespace Probe
        {
            public static class Pair
            {
                public static void One(string a, int b) { }
                public static void Two(string c) { }
                public static System.Reflection.MethodBase Find(string name) => typeof(Pair).GetMethod(name);
                public static System.Reflection.MethodBase Gone() => null;
                public static System.Reflection.MethodBase Throws() => throw new System.Exception("no");
            }
        }
        """;

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() => asm = ClientCompile.Compile("UnsafeActionPairsUnderTest", ["Guardrails/UnsafeActionPairs.cs"], StandIns);

    private List<string> Errors() => (List<string>)asm.GetType("Verse.Log")!.GetField("Errors")!.GetValue(null)!;

    [SetUp]
    public void Reset() => Errors().Clear();

    private bool Resolve(params (string what, string how, string[] parameters)[] targets)
    {
        var type = asm.GetType(Ns + "UnsafeActionPairs")!;
        var targetType = type.GetNestedType("Target", BindingFlags.NonPublic | BindingFlags.Public)!;
        var array = Array.CreateInstance(targetType, targets.Length);
        var pair = asm.GetType("Probe.Pair")!;
        for (int i = 0; i < targets.Length; i++)
        {
            var (what, how, parameters) = targets[i];
            Func<MethodBase> find = how switch
            {
                "gone" => () => (MethodBase)pair.GetMethod("Gone")!.Invoke(null, null)!,
                "throws" => () => throw new InvalidOperationException(),
                _ => () => pair.GetMethod(how)!,
            };
            array.SetValue(Activator.CreateInstance(targetType, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, [what, find, parameters], null), i);
        }

        return (bool)type.GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["PAIR-X", array])!;
    }

    [Test]
    public void EveryTargetThere_IsWhole_AndSaysNothing()
    {
        Assert.That(Resolve(("One", "One", ["a", "b"]), ("Two", "Two", ["c"])), Is.True);
        Assert.That(Errors(), Is.Empty);
    }

    [Test]
    public void OneTargetGone_TakesThePairOff_WithOneErrorNamingThePairAndTheTarget()
    {
        Assert.That(Resolve(("One", "One", []), ("Missing thing", "gone", [])), Is.False);

        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Errors()[0], Does.Contain("PAIR-X").And.Contain("Missing thing").And.Contain("both off"));
    }

    [Test]
    public void ATargetThatThrows_TakesThePairOff()
    {
        Assert.That(Resolve(("Explodes", "throws", [])), Is.False);
        Assert.That(Errors(), Has.Count.EqualTo(1));
    }

    [Test]
    public void AParameterTheClassReadsByName_ThatIsGone_TakesThePairOff()
    {
        Assert.That(Resolve(("Two", "Two", ["arrivalAction"])), Is.False);
        Assert.That(Errors()[0], Does.Contain("parameter arrivalAction"));
    }

    [Test]
    public void SeveralGone_StillOneError_ListingEach()
    {
        Assert.That(Resolve(("A", "gone", []), ("B", "gone", [])), Is.False);
        Assert.That(Errors(), Has.Count.EqualTo(1));
        Assert.That(Errors()[0], Does.Contain("A").And.Contain("B"));
    }

    // ---- the wiring: each class of a pair returns the pair's one answer ----

    private static ClassDeclarationSyntax Class(string file, string name) =>
        ClientSource.Root(file).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);

    [TestCase("Guardrails/ArchonexusAcceptGuard.cs", "ArchonexusAcceptGuard", "ArchonexusPair")]
    [TestCase("Guardrails/UnsafeActionCancels.cs", "ArchonexusAcceptCancel", "ArchonexusPair")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelGuard", "OrbitPair")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelSiteGuard", "OrbitPair")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelAttackGuard", "OrbitPair")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelMapGuard", "OrbitPair")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelShuttleMapGuard", "OrbitPair")]
    [TestCase("Guardrails/UnsafeActionCancels.cs", "OrbitTravelCancel", "OrbitPair")]
    public void EveryClassOfAPair_PreparesOnThePairsAnswer(string file, string name, string pair)
    {
        var prepare = Class(file, name).Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Prepare");
        var text = string.Concat(prepare.ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(text, Is.EqualTo($"staticboolPrepare()=>{pair}.Whole;"), name);
    }

    // The launch cancel reads the destination tile and the arrival action only, so no private field of the game is left
    // that could fail on its own and leave the pair half applied.
    [Test]
    public void OrbitTravelCancel_ReadsNoPrivateGameField()
    {
        var text = string.Concat(Class("Guardrails/UnsafeActionCancels.cs", "OrbitTravelCancel").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(text, Does.Not.Contain("SiteField"));
        Assert.That(text, Does.Not.Contain("AccessTools.Field"));
    }

    // Every method a guard of ORBIT-TRAVEL or ARCHON-MOVE patches by attribute is looked up by its pair.
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelGuard")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelSiteGuard")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelAttackGuard")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelMapGuard")]
    [TestCase("Guardrails/OrbitTravelGuard.cs", "OrbitTravelShuttleMapGuard")]
    [TestCase("Guardrails/ArchonexusAcceptGuard.cs", "ArchonexusAcceptGuard")]
    [TestCase("Guardrails/UnsafeActionCancels.cs", "ArchonexusAcceptCancel")]
    public void EveryMethodAGuardPatches_IsLookedUpByItsPair(string file, string name)
    {
        var attribute = Class(file, name).AttributeLists.SelectMany(l => l.Attributes).Single(a => a.Name.ToString() == "HarmonyPatch");
        var nameOf = attribute.ArgumentList!.Arguments[1].ToString(); // nameof(Type.Method)
        var pairText = string.Concat(System.IO.File.ReadAllText(ClientSource.File("Guardrails/UnsafeActionPairTargets.cs")).Where(c => !char.IsWhiteSpace(c)));

        Assert.That(pairText, Does.Contain(string.Concat(nameOf.Where(c => !char.IsWhiteSpace(c)))), name);
    }
}
