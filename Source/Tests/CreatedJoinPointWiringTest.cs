using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// OD2-SAVE-1 part 2 (A234, design 4.12): a new colony reaches the server's world only through a join point, so the
// creating client asks for one with the Created reason right after it tells the server its new faction. The server's
// rules for Created are in JoinPointRequestLimitTest; these tests read the client's source.
[TestFixture]
public class CreatedJoinPointWiringTest
{
    private const string Creator = "Factions/FactionCreator.cs";
    private const string Saving = "Session/Autosaving.cs";
    private const string Send = "Autosaving.SendCreatedRequest";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static string ClientRoot() => Path.GetDirectoryName(ClientSource.File("MultiplayerGame.cs"))!;

    private static IfStatementSyntax IssuerBlock()
    {
        var create = ClientSource.Method(Creator, "FactionCreator", "CreateFaction");
        return create.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "executingOnlyOnIssuer");
    }

    [Test]
    public void TheIssuerAsksForTheJoinPointRightAfterSettingItsFaction()
    {
        var statements = ((BlockSyntax)IssuerBlock().Statement).Statements;
        var setFaction = statements.Single(s => s.ToString().Contains("new ClientSetFactionPacket"));
        var index = statements.IndexOf(setFaction);

        Assert.That(index + 1, Is.LessThan(statements.Count), "a statement follows the set-faction packet");
        Assert.That(Squash(statements[index + 1].ToString()), Is.EqualTo(Send + "();"));
    }

    [Test]
    public void OnlyTheIssuerBlockSendsIt()
    {
        var sends = ClientSource.Root(Creator).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == Send).ToList();
        Assert.That(sends, Has.Count.EqualTo(1));
        Assert.That(sends[0].Ancestors().OfType<IfStatementSyntax>().First().Condition.ToString(),
            Is.EqualTo("executingOnlyOnIssuer"));

        var named = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ClientRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(ClientRoot(), file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) ||
                relative.StartsWith("obj/", StringComparison.Ordinal))
                continue;
            if (ClientSource.Root(relative).DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => m.ToString() == "JoinPointRequestReason.Created"))
                named.Add(relative);
        }

        Assert.That(named, Is.EqualTo(new[] { Saving }));
    }

    [Test]
    public void SendCreatedRequest_SendsCreated()
    {
        var method = ClientSource.Method(Saving, "Autosaving", "SendCreatedRequest");

        Assert.That(method.Modifiers.Select(m => m.Text), Is.SupersetOf(new[] { "public", "static" }));
        Assert.That(Squash(method.Body!.ToString()),
            Does.Contain("Multiplayer.Client.Send(newClientAutosavingPacket(JoinPointRequestReason.Created));"));
    }

    [Test]
    public void SendCreatedRequest_TellsThePlayer_WhenItCannotSend()
    {
        // A creator who catches up when their creation runs cannot send (SendAutosavingRequest drops it silently), so
        // they are told once to save by hand.
        var method = ClientSource.Method(Saving, "Autosaving", "SendCreatedRequest");
        var first = method.Body!.Statements.First() as IfStatementSyntax;

        Assert.That(first, Is.Not.Null, "the first statement is an if");
        Assert.That(first!.Condition.ToString(), Is.EqualTo("TickPatch.Simulating"));
        var block = Squash(first.Statement.ToString());
        Assert.That(block, Does.Contain("Messages.Message(JoinPointRequestLimiter.CreatedNotStored,"));
        Assert.That(first.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any(), Is.True);
        Assert.That(method.Body.Statements.Count(s => s.ToString().Contains("Multiplayer.Client.Send")), Is.EqualTo(1));
    }
}
