using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the chronicle window is wired.
// ChronicleRulesTest and ChronicleServiceTest run the rules and the server side.
[TestFixture]
public class ChronicleWindowWiringTest
{
    private const string WindowFile = "Windows/ChronicleWindow.cs";
    private const string Section = "Factions/FactionsWindow.Board.cs";

    private static string Text() => File.ReadAllText(ClientSource.File(WindowFile));

    [Test]
    public void TheWindow_ReadsThePageCache_RequestsOnOpen_AndEveryThirtySeconds()
    {
        var text = Text();
        Assert.That(text, Does.Contain("PageCache.Request(PageKind.Chronicle)"));
        Assert.That(text, Does.Contain("PageCache.Get(PageKind.Chronicle)"));
        Assert.That(text, Does.Contain("RefreshSeconds = 30f"));
        Assert.That(text, Does.Not.Contain("ClientPageRequestPacket"), "the cache keeps the 5 s rule");

        var open = ClientSource.Method(WindowFile, "ChronicleWindow", "PostOpen");
        Assert.That(ClientSource.Calls(open), Does.Contain("Ask"));
        var draw = ClientSource.Method(WindowFile, "ChronicleWindow", "DoWindowContents").ToString();
        Assert.That(draw, Does.Contain("Time.realtimeSinceStartup - lastAsk >= RefreshSeconds"));
        Assert.That(draw, Does.Contain("Ask()"));
    }

    [Test]
    public void TheWindow_DrawsOneWrappedLabelPerRow()
    {
        var draw = ClientSource.Method(WindowFile, "ChronicleWindow", "DoWindowContents").ToString();
        Assert.That(draw, Does.Contain("Text.WordWrap = true"));
        Assert.That(draw, Does.Contain("foreach (var row in rows)"));
        Assert.That(draw, Does.Contain("Widgets.Label(new Rect(0f, y, view.width, h), text)"));
        Assert.That(draw, Does.Contain("PlayerText.Show(row.f0)"), "a null field reads as empty, and the text is cleaned");
        Assert.That(draw, Does.Contain("Text.WordWrap = wrap"), "the setting is put back");
    }

    [Test]
    public void WithNoChronicle_TheEmptyTextIsShown_FromTheTextClass()
    {
        var draw = ClientSource.Method(WindowFile, "ChronicleWindow", "DoWindowContents").ToString();
        Assert.That(draw, Does.Contain("ChronicleTexts.Empty(day, hour)"));
        Assert.That(draw, Does.Contain("\"empty\""));
    }

    [Test]
    public void NoNewTranslateKey_AndTheTitleComesFromTheTexts()
    {
        var text = Text();
        Assert.That(text, Does.Not.Contain("Translate("));
        Assert.That(text, Does.Contain("ChronicleTexts.WindowTitle"));
        Assert.That(text, Does.Not.Contain("No chronicle yet"));
    }

    [Test]
    public void TheFactionsWindow_HasOneChronicleButton_NextToTheBoardSection()
    {
        var section = ClientSource.Method(Section, "FactionsWindow", "DoBoardSection").ToString();
        Assert.That(section, Does.Contain("ChronicleTexts.ChronicleButton"));
        Assert.That(section, Does.Contain("ToggleChronicleWindow()"));
        var toggle = ClientSource.Method(Section, "FactionsWindow", "ToggleChronicleWindow").ToString();
        Assert.That(toggle, Does.Contain("new ChronicleWindow()"));
        Assert.That(toggle, Does.Contain(".Close()"));
    }

    [Test]
    public void TheWindowFile_IsInterfaceOnly() => InterfaceOnly.AssertClean(WindowFile);

    [Test]
    public void TheBoardSectionFile_StaysInterfaceOnly() => InterfaceOnly.AssertClean(Section);
}
