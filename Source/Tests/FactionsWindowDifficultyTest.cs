using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The difficulty line of the Factions window and the admin controls (interface). The line is built by a pure formatter of
/// <see cref="ColonyDifficultyTexts"/> from label strings; the window file only draws.
/// </summary>
[TestFixture]
public class FactionsWindowDifficultyTest
{
    private const string Part = "Factions/FactionsWindow.Difficulty.cs";
    private const string Window = "Factions/FactionsWindow.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Text(string file) => File.ReadAllText(ClientSource.File(file));

    [Test]
    public void ThePartIsInterfaceOnly() => InterfaceOnly.AssertClean(Part);

    [Test]
    public void TheLineIsDrawnOnlyForARealColonyAndTheSpectatorGetsNoLine()
    {
        var method = Squash(ClientSource.Method(Part, "FactionsWindow", "DoDifficultyLine").ToString());
        method.Should().Contain("PlayerFactions.IsReal(faction)");
        method.Should().Contain("ColonyDifficultyTexts.LineFor(");
        method.Should().Contain("ColonyDifficultyTexts.LineTipFor(");
    }

    [Test]
    public void TheOwnColonyGetsTheButtonGreyedWithTheReasonAsItsTooltip()
    {
        var method = Squash(ClientSource.Method(Part, "FactionsWindow", "DoDifficultyLine").ToString());
        method.Should().Contain("faction==Multiplayer.RealPlayerFaction");
        method.Should().Contain("ColonyDifficulty.ViewerVerdict(faction,false)");
        method.Should().Contain("active:verdict.Allowed");
        method.Should().Contain("TooltipHandler.TipRegion(").And.Contain("verdict.Reason");
        method.Should().Contain("ColonyDifficultyWindow.Open(faction)");
        method.Should().Contain("ColonyDifficultyTexts.OpenButton");
    }

    [Test]
    public void TheAdminControlsAreBehindTheAdminTest()
    {
        var text = Squash(Text(Part));
        text.Should().Contain("VisitLinkPanel.IsAdmin");
        text.Should().Contain("ColonyDifficultyTexts.AdminOpenButton").And.Contain("ColonyDifficultyWindow.Open(faction,admin:true)");
        text.Should().Contain("ColonyDifficultyTexts.WorldDefaultButton").And.Contain("ColonyDifficultyTexts.LockCheckbox")
            .And.Contain("ColonyDifficultyTexts.LockTip").And.Contain("SetColonyDifficultyMode(");

        // Each admin control sits in a method that starts by returning unless the viewer is an admin.
        foreach (var name in new[] { "DoAdminColonyButton", "DoWorldDefaultControls" })
        {
            var body = ClientSource.Method(Part, "FactionsWindow", name).Body!;
            Squash(body.Statements[0].ToString()).Should().Be("if(!VisitLinkPanel.IsAdmin)return;");
        }
    }

    [Test]
    public void TheControlsAreLaidOutByThePureRuleAndNoFixedWidthIsDrawnAnymore()
    {
        var text = Squash(Text(Part));
        text.Should().Contain("DifficultyRowLayout.ForColony(").And.Contain("DifficultyRowLayout.ForWorldDefault(");
        text.Should().NotContain("Layouter.Rect(150f").And.NotContain("Layouter.Rect(130f")
            .And.NotContain("Layouter.Rect(180f").And.NotContain("Layouter.Rect(220f");
        // The one place that turns a box into a rect.
        Squash(ClientSource.Method(Part, "FactionsWindow", "DrawBoxes").ToString()).Should()
            .Contain("Layouter.Rect(boxes[i].Width,boxes[i].Height)");
    }

    [Test]
    public void TheRowHeightOfTheFactionsWindowAddsTheDifficultyLinesAndControls()
    {
        var text = Squash(Text(Window));
        text.Should().Contain("DifficultyExtraHeight(factions[i])").And.Contain("DifficultyExtraHeight(factions[i+1])");
        var extra = Squash(ClientSource.Method(Part, "FactionsWindow", "DifficultyExtraHeight").ToString());
        extra.Should().Contain("DifficultyRowLayout.HeightOf(").And.Contain("Text.CalcHeight(");
    }

    [Test]
    public void TheWorldDefaultControlsAreDrawnInTheSpectatorsRow()
    {
        var method = Squash(ClientSource.Method(Part, "FactionsWindow", "DoDifficultyLine").ToString());
        method.Should().Contain("faction==Multiplayer.WorldComp.spectatorFaction");
        method.Should().Contain("DoWorldDefaultControls(faction)");
    }

    [Test]
    public void TheFactionsWindowGainsExactlyOneCallAfterTheHeader()
    {
        var text = Text(Window);
        System.Text.RegularExpressions.Regex.Matches(text, @"DoDifficultyLine\(").Count.Should().Be(1);

        var root = ClientSource.Root(Window);
        var draw = root.DescendantNodes().OfType<LocalFunctionStatementSyntax>().Single(f => f.Identifier.Text == "DrawFactionInLastRect");
        var statements = draw.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        var call = statements.FindIndex(s => s == "DoDifficultyLine(faction);");
        call.Should().BeGreaterThan(0);
        statements[call - 1].Should().Be("Layouter.EndHorizontal();");
        statements[call + 1].Should().StartWith("foreach(varpinMultiplayer.session.players)");
    }

    [Test]
    public void TheAdminTestIsInternalSoTheWindowCanUseIt()
    {
        var text = Text("AsyncTime/VisitLinkPanel.cs");
        text.Should().Contain("internal static bool IsAdmin").And.NotContain("private static bool IsAdmin");
    }

    [Test]
    public void TheFormatterBuildsTheLineFromLabels()
    {
        ColonyDifficultyTexts.LineFor("Cassandra Classic", false, "Rough", 1.5f).Should().Be("Storyteller: Cassandra Classic. Difficulty: Rough.");
        ColonyDifficultyTexts.LineFor("Randy Random", true, "Custom", 1.5f).Should().Be("Storyteller: Randy Random. Difficulty: Custom, threat 150%.");
        ColonyDifficultyTexts.LineFor(null, false, null, 1f).Should().Be("Storyteller: . Difficulty: .");
        ColonyDifficultyTexts.LineFor("Phoebe\nChill", false, "Peaceful", 1f).Should().NotContain("\n");
    }
}
