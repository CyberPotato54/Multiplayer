using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Q4: the settings row and the window, read as syntax (a client window cannot run in a test).
[TestFixture]
public class FrozenCopiesWiringTest
{
    private const string Settings = "Settings/MpSettingsUI.cs";
    private const string Window = "Windows/FrozenCopiesWindow.cs";

    private static string Squash(string s) => Regex.Replace(s, @"\s+", "");

    [Test]
    public void TheSettingsPage_HasTheRow()
    {
        var general = Squash(ClientSource.Method(Settings, "MpSettingsUI", "DoGeneralSettings").ToString());
        Assert.That(general, Does.Contain("DoSavedLogins(listing);DoFrozenCopies(listing);"));

        var row = Squash(ClientSource.Method(Settings, "MpSettingsUI", "DoFrozenCopies").ToString());
        Assert.That(row, Does.Contain("Find.WindowStack.Add(newFrozenCopiesWindow())"));
        Assert.That(row, Does.Contain("FrozenCopiesTexts.SectionTitle"));
        Assert.That(row, Does.Not.Contain("FrozenCopies.MarkedFolders"));
    }

    [Test]
    public void TheWindow_DoesNoFileWork_ItselfAndMovesThroughCommon()
    {
        var text = File.ReadAllText(ClientSource.File(Window));
        foreach (var word in new[] { "Directory.", "File.", "Delete", "Directory.Move", "File.Move" })
            Assert.That(text, Does.Not.Contain(word), word);
        var squashed = Squash(text);
        Assert.That(squashed, Does.Contain("FrozenCopies.MoveToRemoved("));
        Assert.That(squashed, Does.Contain("FrozenCopies.Select("));
        Assert.That(squashed, Does.Contain("ModsConfig.ActiveModsInLoadOrder"));
    }

    [Test]
    public void TheWindow_ConfirmsRemoveAll_ButNotRemoveUnused()
    {
        var remove = Squash(ClientSource.Method(Window, "FrozenCopiesWindow", "Remove").ToString());
        Assert.That(remove, Does.Contain("if(scope==FrozenRemoval.All)Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("));
        Assert.That(remove, Does.Contain("elseDoRemove(scope);"));
    }

    [Test]
    public void TheWindow_ReadsTheListAgain_AtTheClickAndAfterTheConfirmation()
    {
        foreach (var method in new[] { "Remove", "DoRemove" })
        {
            var first = ClientSource.Method(Window, "FrozenCopiesWindow", method).Body!.Statements
                .First(s => s is not LocalDeclarationStatementSyntax);
            Assert.That(Squash(first.ToString()), Is.EqualTo("Reload();"), method);
        }

        var doRemove = Squash(ClientSource.Method(Window, "FrozenCopiesWindow", "DoRemove").ToString());
        Assert.That(doRemove.IndexOf("ModsConfig.ActiveModsInLoadOrder", StringComparison.Ordinal),
            Is.GreaterThan(doRemove.IndexOf("Reload();", StringComparison.Ordinal)));
        Assert.That(doRemove.IndexOf("ModsConfig.ActiveModsInLoadOrder", StringComparison.Ordinal),
            Is.LessThan(doRemove.IndexOf("FrozenCopies.MoveToRemoved(", StringComparison.Ordinal)));
    }

    [Test]
    public void TheWindow_IsInterfaceOnly() => InterfaceOnly.AssertClean(Window);

    [Test]
    public void TheWindow_ReportsAFailedRemoval_WithTheExceptionTypeOnly()
    {
        var doRemove = Squash(ClientSource.Method(Window, "FrozenCopiesWindow", "DoRemove").ToString());
        var tryAt = doRemove.IndexOf("try{result=FrozenCopies.MoveToRemoved(", StringComparison.Ordinal);
        Assert.That(tryAt, Is.GreaterThanOrEqualTo(0));
        Assert.That(doRemove, Does.Contain("catch(Exceptione){"));
        Assert.That(doRemove, Does.Contain("status=FrozenCopiesTexts.MoveFailed(e.GetType().Name);return;"));
        Assert.That(doRemove, Does.Not.Contain("MoveFailed(e.Message"));
    }
}
