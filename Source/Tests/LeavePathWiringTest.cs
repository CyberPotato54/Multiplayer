using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Item 4 part 2: one leave entry. The client cannot be referenced from this project, so these tests read its source and
// pin that the menu's quits and the close gate go through LeavePath, which falls through to part 1's quit save.
[TestFixture]
public class LeavePathWiringTest
{
    private const string Menu = "UI/MainMenuPatches.cs";

    [TestCase("AskQuitToOS")]
    [TestCase("AskQuitToMainMenu")]
    public void TheMenuQuits_GoThroughTheLeavePath(string method)
    {
        var calls = ClientSource.Calls(ClientSource.Method(Menu, "MainMenuPatch", method));
        Assert.That(calls, Does.Contain("LeavePath.Begin"));
        Assert.That(calls, Does.Not.Contain("QuitSave.TryBegin"));
        Assert.That(calls, Does.Not.Contain("Root.Shutdown"));
    }

    [Test]
    public void TheGate_PassesTheListState_BeginsTheLeavePath_AndLeavesAnyway()
    {
        var gate = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "OnWantsToQuit");
        var text = gate.ToString();
        Assert.That(text, Does.Contain("LeavePath.ListOpenedAt"));
        Assert.That(text, Does.Contain("LeavePath.Begin(QuitTarget.OS, LeaveEntry.CloseRequest)"));
        Assert.That(text, Does.Contain("case QuitGateAction.LeaveAnyway"));
    }

    // Review Focus 2.
    [Test]
    public void Begin_FallsThroughToTodaysPathOnAnyException()
    {
        var begin = ClientSource.Method("Session/LeavePath.cs", "LeavePath", "Begin");
        var catches = begin.DescendantNodes().OfType<CatchClauseSyntax>().ToList();
        Assert.That(catches, Has.Count.EqualTo(1));
        Assert.That(ClientSource.Calls(catches[0].Block), Does.Contain("Go"));
        Assert.That(ClientSource.Calls(begin), Does.Contain("LeaveCheck.Shows"));
    }

    // Review of part 2, finding 1: the waiting box and the catch-up box draw above a list that opened before them, so the
    // list takes no input. The waiting box's Quit (a menu entry) must then leave as Leave anyway does.
    [Test]
    public void AMenuQuitWhileTheListIsOpen_LeavesAnyway()
    {
        var begin = ClientSource.Method("Session/LeavePath.cs", "LeavePath", "Begin");
        var open = begin.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "ListOpenedAt != null");
        var menu = open.Statement.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "entry == LeaveEntry.Menu");
        Assert.That(ClientSource.Calls(menu.Statement), Is.EqualTo(new[] { "LeaveAnyway" }));
    }

    [Test]
    public void Go_IsTodaysQuitSave_AndTheOsQuitMarksTheLeave()
    {
        Assert.That(ClientSource.Calls(ClientSource.Method("Session/LeavePath.cs", "LeavePath", "Go")),
            Is.EqualTo(new[] { "QuitSave.TryBegin" }));
        var quit = ClientSource.Method("Session/LeavePath.cs", "LeavePath", "Quit").ToString();
        Assert.That(quit, Does.Contain("QuitSave.QuitToOs()"));
        Assert.That(quit, Does.Not.Contain("Root.Shutdown"));
        var toOs = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "QuitToOs").ToString();
        Assert.That(toOs.IndexOf("leaving = true", StringComparison.Ordinal),
            Is.LessThan(toOs.IndexOf("Root.Shutdown()", StringComparison.Ordinal)).And.GreaterThanOrEqualTo(0));
    }
}
