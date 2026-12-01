using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source (P3).
[TestFixture]
public class CleanJoinMergedWiringTest
{
    private const string Offer = "Windows/CleanJoinOffer.cs";
    private const string SyncWindow = "Windows/ModSyncWindow.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax ShowMerged() => ClientSource.Method(Offer, "CleanJoinOffer", "ShowMerged");

    [Test]
    public void TheMergedBox_ShowsOnlyWhenTheFreezeOfferApplies()
    {
        var statements = ShowMerged().Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[0], Is.EqualTo("if(!ModSyncOffer.ShouldOffer(remote,inBootstrap))returnfalse;"));
        Assert.That(statements[1], Is.EqualTo("ModSyncOffer.MarkShown();"));
    }

    [Test]
    public void TheMergedBox_HasThreeButtons_AndEscapeDoesNothing()
    {
        var box = ShowMerged().DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "Dialog_MessageBox");
        var args = box.ArgumentList!.Arguments.Select(a => Squash(a.Expression.ToString())).ToList();
        Assert.That(args[0], Is.EqualTo("GetModsTexts.MergedOffer(plannedWithId)"));
        Assert.That(args[1], Is.EqualTo("GetModsTexts.MergedDownloadAndFreeze"));
        Assert.That(args[3], Is.EqualTo("GetModsTexts.MergedNotNow"));
        Assert.That(args[5], Is.EqualTo("GetModsTexts.MergedTitle"));

        var init = box.Initializer!.Expressions.Select(e => Squash(e.ToString())).ToList();
        Assert.That(init, Has.Member("buttonCText=GetModsTexts.MergedFreezeOnly"));
        Assert.That(init.Single(e => e.StartsWith("buttonCAction=")), Does.Contain("MergedChoice.FreezeOnly"));
        // Escape and Enter do nothing, as in the two boxes this one replaces: the box closes through its buttons only.
        Assert.That(init, Has.None.StartWith("cancelAction=").And.None.StartWith("acceptAction=")
            .And.None.StartWith("closeOnCancel=").And.None.StartWith("closeOnAccept="));
        Assert.That(args, Has.Count.EqualTo(6));
        Assert.That(Squash(ShowMerged().ToString()), Does.Not.Contain("cancelAction").And.Not.Contain("acceptAction"));
        Assert.That(args[2], Does.Contain("MergedChoice.DownloadAndFreeze"));
        Assert.That(args[4], Does.Contain("MergedChoice.NotNow"));
    }

    [Test]
    public void EachButton_GoesThroughTheTestedOutcome()
    {
        var act = ShowMerged().DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Single(f => f.Identifier.Text == "Act");
        var body = Squash(act.Body!.ToString());
        Assert.That(body, Does.Contain("varoutcome=CleanJoinChoice.OutcomeOf(choice);")
            .And.Contain("if(outcome.Download){GetModsWindow.RequestDownloads(plannedItems);")
            .And.Contain("if(outcome.Freeze)Find.WindowStack.Add(newModSyncWindow(remote,connector,joinAsIs));" +
                         "elsejoinAsIs();"));
    }

    [Test]
    public void ModSyncOffer_MarkShown_SetsTheFlag() =>
        Assert.That(Squash(ClientSource.Method(SyncWindow, "ModSyncOffer", "MarkShown").ToString()),
            Is.EqualTo("publicstaticvoidMarkShown()=>shown=true;"));

    [Test]
    public void TheMergedBox_HoldsNoStringLiteral() =>
        Assert.That(ClientSource.Root(Offer).DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(l => l.Token.Value is string), Is.Empty);
}
