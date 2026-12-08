using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Stage 2, O2: the once-only record is saved in the world comp. The comp saves one string list under "colonyOnce" in
/// Saving and reads it in LoadingVars only (the QuestOwnerComp shape), the world comp calls it right after the colony
/// stamps, and a load drops the entries of factions that are not real colonies.
/// </summary>
[TestFixture]
public class ColonyOnceCompTest
{
    private const string File = "Factions/ColonyOnce.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Conditions(SyntaxNode node) =>
        node.DescendantNodes().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition.ToString())).ToList();

    [Test]
    public void TheCompSavesTheStringsUnderItsLabelInSavingAndReadsThemInLoadingVars()
    {
        var expose = ClientSource.Method(File, "ColonyOnceComp", "Expose");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));

        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refsaved", "\"colonyOnce\"", "LookMode.Value" }));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.Saving"));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.LoadingVars"));

        var squashed = Squash(expose.ToString());
        Assert.That(squashed, Does.Contain("saved=Table.ToSaved()"));
        Assert.That(squashed, Does.Contain("Table=ColonyOnceTable.FromSaved(saved)"));
    }

    [Test]
    public void TheWorldCompHoldsTheCompAndExposesItRightAfterTheColonyStamps()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "colonyOnce")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("ColonyOnceComp"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has the comp");

        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "colonyOnce.Expose"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("colonyOnce.Expose"), Is.EqualTo(calls.IndexOf("colonyStamps.Expose") + 1));
    }

    [Test]
    public void ALoadDropsTheEntriesOfFactionsThatAreNotRealColonies()
    {
        var patch = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "DropOrphanColonyOnceOnLoad");
        Assert.That(patch.AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(Game),nameof(Game.FinalizeInit))" }));
        Assert.That(ClientSource.Calls(ClientSource.Method(File, "DropOrphanColonyOnceOnLoad", "Postfix")),
            Is.EqualTo(new[] { "ColonyOnce.DropOrphans" }));

        var drop = ClientSource.Method(File, "ColonyOnce", "DropOrphans");
        var squashed = Squash(drop.ToString());
        Assert.That(squashed, Does.Contain("table.DropWhere("));
        Assert.That(squashed, Does.Contain("PlayerFactions.IsReal(Find.FactionManager.GetById(id))"));
        Assert.That(squashed, Does.Not.Contain("Faction.OfPlayer"));
    }
}
