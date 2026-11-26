using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Hediff_Addiction.Need reads pawn.Dead first, and Hediff.pawn is still null while a pawn that FactionCreator.SendPawn
/// deep-loads during Playing is in its LoadingVars pass, so the getter throws there. The client cannot be referenced
/// from this project, so the test reads the syntax of the Harmony prefix that guards the getter. The prefix must not read
/// pawn.needs: on that null pawn it would throw too.
/// </summary>
public class AddictionNeedGuardTest
{
    private const string File = "Patches/ThingMethodPatches.cs";
    private const string Type = "AddictionNeedWhileLoadingPatch";

    private static ClassDeclarationSyntax PatchClass() =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == Type);

    private static MethodDeclarationSyntax Prefix() => ClientSource.Method(File, Type, "Prefix");

    private static string Squash(SyntaxNode node) => node.ToString().Replace(" ", "").Replace("\r", "").Replace("\n", "");

    [Test]
    public void Patch_TargetsTheGetterOfHediffAddictionNeed()
    {
        var attribute = PatchClass().AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(Squash(attribute.ArgumentList!),
            Is.EqualTo("(typeof(Hediff_Addiction),nameof(Hediff_Addiction.Need),MethodType.Getter)"));
    }

    [Test]
    public void Prefix_RunsTheOriginalWhenThePawnIsSet()
    {
        var first = Prefix().Body!.Statements.First() as IfStatementSyntax;

        Assert.That(first, Is.Not.Null, "the prefix starts with an if");
        Assert.That(Squash(first!.Condition), Is.EqualTo("__instance.pawn!=null"));
        Assert.That(Squash(first.Statement), Is.EqualTo("returntrue;"));
        Assert.That(first.Else, Is.Null);
    }

    [Test]
    public void Prefix_ReturnsNullAndSkipsTheOriginalWhenThePawnIsNull()
    {
        var rest = Prefix().Body!.Statements.Skip(1).Select(Squash).ToList();

        Assert.That(rest, Is.EqualTo(new[] { "__result=null;", "returnfalse;" }));
    }

    [Test]
    public void Prefix_NeverReadsThePawnsNeedsTracker()
    {
        var identifiers = Prefix().DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text);

        Assert.That(identifiers, Has.None.EqualTo("needs"));
    }

    [Test]
    public void Prefix_TakesTheHediffAndTheResultByReference()
    {
        var parameters = Prefix().ParameterList.Parameters.Select(Squash).ToList();

        Assert.That(parameters, Is.EqualTo(new[] { "Hediff_Addiction__instance", "refNeed_Chemical__result" }));
    }
}
