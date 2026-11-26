using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The strip above the time buttons (Task 23). Tests cannot see the client, so these read its source with Roslyn: the
// patch that draws the card, the identifiers it may not use, the guard of the message drain, the message call, the
// admin line's chat hook and the sidebar footer.
[TestFixture]
public class VisitLinkPanelWiringTest
{
    private const string PanelFile = "AsyncTime/VisitLinkPanel.cs";
    private const string ChatFile = "Networking/State/ClientPlayingState.cs";
    private const string SidebarFile = "Factions/FactionSidebar.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static ClassDeclarationSyntax PanelClass() =>
        ClientSource.Root(PanelFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "VisitLinkPanel");

    [Test]
    public void Postfix_TargetsDoTimespeedControls_AndLowersCurBaseY()
    {
        var cls = PanelClass();
        var attribute = cls.AttributeLists.SelectMany(a => a.Attributes).Single(a => a.Name.ToString() == "HarmonyPatch");
        var args = attribute.ArgumentList!.Arguments.Select(Squash).ToList();
        args.Should().Equal("typeof(GlobalControlsUtility)", "nameof(GlobalControlsUtility.DoTimespeedControls)");

        var postfix = ClientSource.Method(PanelFile, "VisitLinkPanel", "Postfix");
        postfix.ParameterList.Parameters.Select(p => (Squash(p.Type!), p.Identifier.Text, p.Modifiers.ToString()))
            .Should().Contain(("float", "curBaseY", "ref"));
        postfix.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Should().Contain(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && Squash(a.Left) == "curBaseY");
        ClientSource.Calls(postfix).Should().Contain("DrainNotices");
    }

    [Test]
    public void Panel_ReadsNoLocalFactionButTheRealOne_AndNoRandom()
    {
        var names = PanelClass().DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text)
            .ToHashSet();
        names.Should().Contain("RealPlayerFaction");
        names.Should().NotContain(new[] { "OfPlayer", "Rand", "ThingMaker", "LetterStack", "GenSpawn" });
    }

    [Test]
    public void Drain_IsGuardedAgainstCommandsAndTicks()
    {
        var drain = ClientSource.Method(PanelFile, "VisitLinkPanel", "DrainNotices");
        var message = drain.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => Squash(i.Expression) == "Messages.Message");
        var guard = drain.DescendantNodes().OfType<IfStatementSyntax>().First(i =>
            Squash(i.Condition).Contains("Multiplayer.ExecutingCmds") &&
            Squash(i.Condition).Contains("Multiplayer.Ticking"));
        guard.Span.End.Should().BeLessThan(message.SpanStart);
        guard.Statement.ToString().Should().Contain("return");
        Squash(guard.Condition).Should().Contain("||");
    }

    [Test]
    public void Messages_AreNonHistorical_SilentInput()
    {
        var drain = ClientSource.Method(PanelFile, "VisitLinkPanel", "DrainNotices");
        var message = drain.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => Squash(i.Expression) == "Messages.Message");
        var args = message.ArgumentList.Arguments.Select(Squash).ToList();
        args.Should().Contain("MessageTypeDefOf.SilentInput");
        args.Should().Contain("historical:false");
        ClientSource.Calls(drain).Should().Contain("VisitLinkNotices.Drain");
    }

    [Test]
    public void HandleChat_NotesTheAdminLine()
    {
        var handler = ClientSource.Method(ChatFile, "ClientPlayingState", "HandleChat");
        var call = handler.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => Squash(i.Expression) == "VisitLinkPanel.NoteServerChat");
        Squash(call.ArgumentList).Should().Be("(packet.msg)");
    }

    [Test]
    public void NoteServerChat_SetsTheFlagFromIsAdminLine()
    {
        var note = ClientSource.Method(PanelFile, "VisitLinkPanel", "NoteServerChat");
        ClientSource.Calls(note).Should().Contain("JoinGreeting.IsAdminLine");
    }

    [Test]
    public void SidebarFooter_AndTheStrip_SwitchThroughTheGameComp()
    {
        var sidebar = ClientSource.Method(SidebarFile, "FactionSidebar", "DoFactionSidebarContents");
        ClientSource.Calls(sidebar).Should().Contain("VisitLinkPanel.DoSidebarFooter");

        var panel = PanelClass();
        var switches = panel.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression) == "Multiplayer.GameComp.SetVisitLink").ToList();
        switches.Should().NotBeEmpty();
        switches.Should().OnlyContain(i => Squash(i.ArgumentList) == "(!Multiplayer.GameComp.visitLink)");
    }

    // The original moves leftX and narrows width to 150 before the postfix runs, so leftX + width is the right edge.
    [Test]
    public void Postfix_PlacesTheCardsAtTheColumnsRightEdge()
    {
        var postfix = ClientSource.Method(PanelFile, "VisitLinkPanel", "Postfix");
        var rects = postfix.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(o => Squash(o.Type) == "Rect").Select(Squash).ToList();
        rects.Should().BeEquivalentTo(
            "newRect(leftX+width-CardWidth,curBaseY-CardHeight,CardWidth,CardHeight)",
            "newRect(leftX+width-CardWidth,curBaseY-AdminCardHeight,CardWidth,AdminCardHeight)");
        Squash(postfix).Should().NotContain("Mathf.Max(0f,width");
    }

    [Test]
    public void Postfix_GivesAnAdminWithoutAStripTheSwitchOnCard()
    {
        var postfix = ClientSource.Method(PanelFile, "VisitLinkPanel", "Postfix");
        var text = Squash(postfix);
        text.Should().Contain("IsAdmin&&Multiplayer.GameComp");
        text.Should().Contain("visitLink:false");
        ClientSource.Calls(postfix).Should().Contain("DrawAdminCard");
        var draw = ClientSource.Method(PanelFile, "VisitLinkPanel", "DrawAdminCard");
        Squash(draw).Should().Contain("VisitLinkTexts.AdminSwitchLine(false)");
        ClientSource.Calls(draw).Should().Contain("DoAdminSwitch");
    }

    [Test]
    public void AdminSwitch_HighlightsAndAsksTwiceBeforeSwitchingOff()
    {
        var sw = ClientSource.Method(PanelFile, "VisitLinkPanel", "DoAdminSwitch");
        ClientSource.Calls(sw).Should().Contain("Widgets.DrawHighlightIfMouseover");
        var text = Squash(sw);
        text.Should().Contain("Multiplayer.GameComp.visitLink&&!armedOff");
        text.Should().Contain("armedOff=true");
    }

    [Test]
    public void Postfix_CatchesAndCountsFaults()
    {
        var postfix = ClientSource.Method(PanelFile, "VisitLinkPanel", "Postfix");
        postfix.DescendantNodes().OfType<CatchClauseSyntax>().Should().NotBeEmpty();
        Squash(postfix).Should().Contain("Stats.Faults++");
    }
}
