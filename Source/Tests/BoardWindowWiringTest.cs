using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the Board section is wired.
// BoardRulesTest and BoardCommandsTest run the rules and the server side.
[TestFixture]
public class BoardWindowWiringTest
{
    private const string Section = "Factions/FactionsWindow.Board.cs";
    private const string Window = "Factions/FactionsWindow.cs";

    private static string Text() => File.ReadAllText(ClientSource.File(Section));

    [Test]
    public void TheWindow_CallsTheSectionOnce_AfterTheExchangeSection()
    {
        var body = ClientSource.Method(Window, "FactionsWindow", "DoWindowContents");
        var calls = ClientSource.Calls(body);
        Assert.That(calls.Count(c => c == "DoBoardSection"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("DoBoardSection"), Is.EqualTo(calls.IndexOf("DoExchangeSection") + 1));
    }

    [Test]
    public void TheSection_DrawsOnlyInAMultifactionGameOnAStandaloneServer()
    {
        var body = ClientSource.Method(Section, "FactionsWindow", "DoBoardSection").ToString();
        Assert.That(body, Does.Contain("multifaction != true"));
        Assert.That(body, Does.Contain("ConnectedToStandaloneServer != true"));
        Assert.That(body.IndexOf("ConnectedToStandaloneServer", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("PageCache.Request", StringComparison.Ordinal)));
    }

    [Test]
    public void TheSection_ReadsThePageCache_AndAsksThroughIt()
    {
        var body = ClientSource.Method(Section, "FactionsWindow", "DoBoardSection").ToString();
        Assert.That(body, Does.Contain("PageCache.Request(PageKind.Board)"));
        Assert.That(body, Does.Contain("PageCache.Get(PageKind.Board)"));
        Assert.That(Text(), Does.Not.Contain("ClientPageRequestPacket"), "the cache keeps the 5 s rule");
    }

    [Test]
    public void TheEditor_SendsNeedOrSpare_ThroughTheChatPacket_InOneMethod()
    {
        var text = Text();
        var sends = ClientSource.Root(Section).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Multiplayer.Client.Send").ToList();
        Assert.That(sends, Has.Count.EqualTo(1));
        Assert.That(sends[0].ArgumentList.Arguments.ToString(), Does.StartWith("ClientChatPacket.Create("));
        Assert.That(text, Does.Contain("PostBoardLine(\"/need \")"));
        Assert.That(text, Does.Contain("PostBoardLine(\"/spare \")"));
        Assert.That(text, Does.Contain("\"/board remove #\" + row.f0"));
        Assert.That(text, Does.Contain("\"/board done #\" + row.f0"));
        Assert.That(ClientSource.Method(Section, "FactionsWindow", "SendBoardLine").ToString(),
            Does.Contain("State: ConnectionStateEnum.ClientPlaying"));
    }

    [Test]
    public void TheTexts_ComeFromBoardTexts_WithNoNewTranslateKey()
    {
        var text = Text();
        foreach (var name in new[] { "SectionTitle", "NeedButton", "SpareButton", "RemoveButton", "FilledButton", "Empty" })
            Assert.That(text, Does.Contain("BoardTexts." + name));
        Assert.That(text, Does.Not.Contain("Translate("));
        Assert.That(text, Does.Not.Contain("\"Board\""));
        Assert.That(text, Does.Not.Contain("Nothing is posted"));
    }

    [Test]
    public void TheTextField_IsCappedAtTheBoardLimit()
    {
        Assert.That(Text(), Does.Contain("BoardRules.MaxText"));
    }

    [Test]
    public void TheSectionFile_IsInterfaceOnly() => InterfaceOnly.AssertClean(Section);

    [Test]
    public void TheRowText_IsBuiltOncePerPage_FromTheTextClass_NotEveryFrame()
    {
        var text = Text();
        Assert.That(text, Does.Contain("BoardTexts.RowText("));
        Assert.That(text, Does.Not.Contain("\"can spare\""));
        Assert.That(text, Does.Not.Contain("\"needs\""));
        var section = ClientSource.Method(Section, "FactionsWindow", "DoBoardSection").ToString();
        Assert.That(section, Does.Contain("ReferenceEquals(rows, boardRowsSeen)"));
        var row = ClientSource.Method(Section, "FactionsWindow", "DoBoardRow").ToString();
        Assert.That(row, Does.Not.Contain("+ \" \" +"), "no string building in the frame");
    }
}
