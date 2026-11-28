using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the rejoin entry is wired;
// RejoinTargetTest covers the text and the rules.
[TestFixture]
public class RejoinWiringTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ClientLoadingState_RemembersTheServerBeforePlaying()
    {
        var method = ClientSource.Methods("Networking/State/ClientLoadingState.cs", "ClientLoadingState")
            .Single(m => ClientSource.Calls(m).Contains("RejoinMenu.Remember"));
        var calls = ClientSource.Calls(method);
        Assert.That(calls.IndexOf("RejoinMenu.Remember"), Is.LessThan(calls.IndexOf("connection.ChangeState")));
        Assert.That(Squash(method.ToString()), Does.Contain("ChangeState(ConnectionStateEnum.ClientPlaying)"));
    }

    [Test]
    public void RejoinMenu_Remember_ReturnsOnNullSessionAndCatchesEveryFailure()
    {
        var remember = ClientSource.Method("UI/RejoinMenu.cs", "RejoinMenu", "Remember");
        var first = remember.Body!.Statements[0] as IfStatementSyntax;
        Assert.That(first, Is.Not.Null);
        Assert.That(Squash(first!.Condition.ToString()), Is.EqualTo("session==null"));
        Assert.That(first.Statement.ToString(), Does.Contain("return"));

        var tryStatement = remember.Body.Statements.OfType<TryStatementSyntax>().Single();
        Assert.That(ClientSource.Calls(tryStatement.Block), Does.Contain("settings.Write"));
        Assert.That(ClientSource.Calls(remember).Count(c => c.EndsWith("Write")), Is.EqualTo(1));
        var catchClause = tryStatement.Catches.Single();
        Assert.That(Squash(catchClause.Declaration!.Type.ToString()), Does.EndWith("Exception"));
        Assert.That(ClientSource.Calls(catchClause.Block), Does.Contain("Log.Warning"));
        Assert.That(Squash(catchClause.Block.ToString()), Does.Contain("GetType().Name"));
        Assert.That(Squash(catchClause.Block.ToString()), Does.Not.Contain("e.Message"));
    }

    [Test]
    public void MainMenuPatch_InsertsTheOptionRightAfterMultiplayer()
    {
        var body = Squash(ClientSource.Method("UI/MainMenuPatches.cs", "MainMenuPatch", "Prefix").ToString());
        var multiplayer = body.IndexOf(Squash("optList.Insert(newColony + 1, new ListableOptionWithMarker("),
            StringComparison.Ordinal);
        var rejoin = body.IndexOf(Squash("RejoinMenu.Option("), StringComparison.Ordinal);
        Assert.That(multiplayer, Is.GreaterThanOrEqualTo(0));
        Assert.That(rejoin, Is.GreaterThan(multiplayer));
        Assert.That(body, Does.Contain(Squash("optList.Insert(newColony + 2,")));
    }

    [Test]
    public void MainMenuAddHeight_AddsTheRejoinHeight()
    {
        var body = Squash(ClientSource.Method("UI/MainMenuPatches.cs", "MainMenu_AddHeight", "Prefix").ToString());
        Assert.That(body, Does.Contain("RejoinMenu.ExtraHeight"));
    }

    [Test]
    public void RejoinMenu_AsksForTheWindowOnlyUnderShift()
    {
        var click = ClientSource.Method("UI/RejoinMenu.cs", "RejoinMenu", "Click");
        var shift = click.Body!.Statements.OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "Event.current.shift");
        Assert.That(ClientSource.Calls(shift), Does.Contain("SavedLogins.Policy.RequestWindowFor"));

        var all = ClientSource.Calls(click);
        Assert.That(all.Count(c => c.EndsWith("RequestWindowFor")), Is.EqualTo(1));
        Assert.That(all.IndexOf("ClientUtil.TryConnectWithWindow"),
            Is.GreaterThan(all.IndexOf("SavedLogins.Policy.RequestWindowFor")));
        Assert.That(Squash(click.ToString()), Does.Contain("LoginWindowMode.LogIn"));
    }

    [Test]
    public void ServerBrowser_OpensOnDirectOncePerGameStart()
    {
        var body = Squash(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "PostOpen").ToString());
        Assert.That(body, Does.Contain("if(!tabChosen)"));
        Assert.That(body, Does.Contain("RejoinTarget.OpensOnDirect("));
        Assert.That(body, Does.Contain("tab=Tabs.Direct"));
        Assert.That(body, Does.Contain("tabChosen=true"));
    }
}
