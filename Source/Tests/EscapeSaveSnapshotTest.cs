using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// OD2-SAVE-1 part 1 (A234, design 4.12): the Escape menu's Save saved the live game on the clicking PC
// (SaveGameData), which runs vanilla's saving cleanups on that PC only (Flood.ExposeData rebuilds its cell weights),
// so a later tick differed from the other PCs. The window now writes the session's last snapshot: the last join
// point's world plus the commands since. These tests read the client's source.
[TestFixture]
public class EscapeSaveSnapshotTest
{
    private const string Window = "Windows/SaveGameWindow.cs";
    private const string Saving = "Session/Autosaving.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Calls(SyntaxNode node) => ClientSource.Calls(node);

    [Test]
    public void TheOkButtonAndTheEnterKey_SaveFromTheEscapeMenu()
    {
        var accept = ClientSource.Method(Window, "SaveGameWindow", "Accept");
        Assert.That(accept.ParameterList.Parameters, Is.Empty);
        Assert.That(Squash(accept.Body!.ToString()), Does.Contain("Autosaving.SaveFromEscapeMenu(curText);"));

        var key = ClientSource.Method(Window, "SaveGameWindow", "OnAcceptKeyPressed");
        Assert.That(Calls(key), Is.EqualTo(new[] { "Accept" }));

        var contents = ClientSource.Method(Window, "SaveGameWindow", "DoWindowContents");
        var accepts = contents.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Accept").ToList();
        Assert.That(accepts, Has.Count.EqualTo(1), "one OK button");
        Assert.That(accepts[0].ArgumentList.Arguments, Is.Empty);

        Assert.That(System.IO.File.ReadAllText(ClientSource.File(Window)), Does.Not.Contain("Dev: save replay"));
    }

    [Test]
    public void TheWindowNeverSavesTheLiveGame()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(Window));
        foreach (var name in new[] { "SaveGameToFile_Overwrite", "SaveGameData", "CreateGameDataSnapshot" })
            Assert.That(text, Does.Not.Contain(name), name);
    }

    [Test]
    public void TheEscapeMenuSave_WritesTheSessionSnapshot_NeverTheLiveGame()
    {
        var method = ClientSource.Method(Saving, "Autosaving", "SaveFromEscapeMenu");
        Assert.That(method.Modifiers.Select(m => m.Text), Is.SupersetOf(new[] { "public", "static" }));
        Assert.That(method.ParameterList.Parameters.Select(p => p.Type!.ToString()), Is.EqualTo(new[] { "string" }));
        var fileName = method.ParameterList.Parameters[0].Identifier.Text;
        var statements = method.Body!.Statements;

        // The snapshot is read into a local when the button is clicked.
        var local = statements[0] as LocalDeclarationStatementSyntax;
        Assert.That(local, Is.Not.Null, "the first statement declares the snapshot");
        var variable = local!.Declaration.Variables.Single();
        Assert.That(Squash(variable.Initializer!.Value.ToString()), Is.EqualTo("Multiplayer.session?.dataSnapshot"));
        var snapshot = variable.Identifier.Text;

        // Without a snapshot it returns before it queues anything: never a live save.
        var guard = statements[1] as IfStatementSyntax;
        Assert.That(guard, Is.Not.Null, "the second statement checks the snapshot");
        Assert.That(Squash(guard!.Condition.ToString()), Is.EqualTo($"{snapshot}==null"));
        Assert.That(guard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any(), Is.True);
        Assert.That(Calls(guard), Has.None.EqualTo("LongEventHandler.QueueLongEvent"));

        var queue = statements.Skip(2).SelectMany(s => s.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            .Where(i => i.Expression.ToString() == "LongEventHandler.QueueLongEvent").ToList();
        Assert.That(queue, Has.Count.EqualTo(1));
        Assert.That(queue[0].ArgumentList.Arguments[1].ToString(), Is.EqualTo("\"MpSaving\""));

        var body = (ParenthesizedLambdaExpressionSyntax)queue[0].ArgumentList.Arguments[0].Expression;
        var inner = ((BlockSyntax)body.Body).Statements;
        Assert.That(Squash(inner[0].ToString()),
            Is.EqualTo($"if(!SaveGameToFile_Overwrite({fileName},{snapshot}))return;"));
        Assert.That(Squash(inner[1].ToString()),
            Is.EqualTo("SendAutosavingRequest(JoinPointRequestReason.Save);"));

        Assert.That(Calls(method), Has.None.Contains("SaveGameData").And.None.Contains("CreateGameDataSnapshot"));
    }

    // I-8 (L5 review M-3): the Escape menu's save writes in a long event, after the click. A session that ended in
    // between must not turn a written file into a reported failure, so the save time is set only on a live session.
    [Test]
    public void TheSaveTime_IsSetOnlyWhenASessionIsLeft()
    {
        var method = ClientSource.Root(Saving).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "SaveGameToFile_Overwrite" &&
                         m.ParameterList.Parameters.Last().Type!.ToString() == "GameDataSnapshot");
        var text = Squash(method.Body!.ToString());

        Assert.That(text, Does.Contain("if(Multiplayer.sessionis{}session)session.lastSaveAt=Time.realtimeSinceStartup;"));
        Assert.That(text, Does.Not.Contain("Multiplayer.session.lastSaveAt"));
    }

    // I-8 review: with the save time guarded, a save whose session ended before the long event returns true, and the
    // event goes on to the join point request. Without a client the request is dropped, so no exception reaches the
    // long event handler.
    [Test]
    public void TheJoinPointRequest_IsDroppedWithoutAClient()
    {
        var send = ClientSource.Method(Saving, "Autosaving", "SendAutosavingRequest");
        var first = Squash(send.Body!.Statements[0].ToString());

        Assert.That(first, Is.EqualTo("if(TickPatch.Simulating||Multiplayer.Client==null)return;"));
    }

    [Test]
    public void TheWindowSaysWhatItSaves()
    {
        var note = ClientSource.Root(Window).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Modifiers.Any(m => m.Text == "const"))
            .SelectMany(f => f.Declaration.Variables)
            .Single(v => v.Identifier.Text == "SnapshotNote");
        Assert.That(note.Initializer!.Value.ToString(), Is.EqualTo("\"Saves the game, including everything played since the last join point.\""));

        var contents = ClientSource.Method(Window, "SaveGameWindow", "DoWindowContents");
        Assert.That(contents.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text),
            Has.Some.EqualTo("SnapshotNote"));
    }
}
