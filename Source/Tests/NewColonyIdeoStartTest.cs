using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IDEO-4 (v0.1.3 DLC small items): a colony created after the first had no Scarification or Blinding obligations until a
/// member event, because FactionCreator.InitNewGame never called Ideo.Notify_GameStarted, the call that fills both lists
/// (vanilla makes it from Game.FinalizeInit). The call sits at the end of InitNewGame, which only runs inside the pushed new
/// faction, so the ritual triggers read that colony's pawns. The client cannot be referenced here, so the tests read the syntax.
/// </summary>
public class NewColonyIdeoStartTest
{
    private const string File = "Factions/FactionCreator.cs";

    private static string Squash(SyntaxNode node) =>
        string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax InitNewGame() => ClientSource.Method(File, "FactionCreator", "InitNewGame");

    private static int IndexOfCall(MethodDeclarationSyntax method, string call) =>
        method.Body!.Statements.ToList().FindIndex(s => Squash(s).Contains(call));

    [Test]
    public void InitNewGame_CallsNotifyGameStarted_InsideAnIdeologyGuard()
    {
        var calls = InitNewGame().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString().EndsWith("NotifyGameStarted")).ToList();
        Assert.That(calls, Has.Count.EqualTo(1));

        var guard = calls[0].Ancestors().OfType<IfStatementSyntax>().First();
        var condition = Squash(guard.Condition);
        Assert.That(condition, Does.Contain("ModsConfig.IdeologyActive").And.Contain("classicMode"));
        Assert.That(condition, Does.Contain("Faction.OfPlayer.ideos!=null"));
        Assert.That(Squash(guard.Statement), Does.Contain("Faction.OfPlayer.ideos.AllIdeos"));
    }

    [Test]
    public void TheCall_ComesAfterTheStartingResearchAndTheScenarioParts()
    {
        var method = InitNewGame();
        var research = IndexOfCall(method, "ApplyPlayerStartingResearch");
        var parts = IndexOfCall(method, "PostGameStart(");
        var notify = IndexOfCall(method, "NotifyGameStarted(");

        Assert.That(research, Is.GreaterThanOrEqualTo(0));
        Assert.That(parts, Is.GreaterThan(research));
        Assert.That(notify, Is.GreaterThan(parts));
    }

    [Test]
    public void InitNewGame_RunsOnlyInsideThePushedNewFaction()
    {
        var create = ClientSource.Method(File, "FactionCreator", "CreateFaction");
        var uses = create.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "InitNewGame").ToList();
        Assert.That(uses, Has.Count.EqualTo(1));

        var scope = uses[0].Ancestors().OfType<UsingStatementSyntax>().FirstOrDefault();
        Assert.That(scope, Is.Not.Null);
        Assert.That(Squash(scope!.Expression!), Is.EqualTo("MpScope.PushFaction(newFaction)"));

        var all = ClientSource.Root(File).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(i => i.Expression.ToString() == "InitNewGame");
        Assert.That(all, Is.EqualTo(1));
    }
}
