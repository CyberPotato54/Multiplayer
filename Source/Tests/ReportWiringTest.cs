using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how Make a report is wired;
// ProblemReportTest covers the texts.
[TestFixture]
public class ReportWiringTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheDesyncedWindow_HasASixthButtonThatMakesTheReport()
    {
        var text = Squash(ClientSource.Root("Windows/DesyncedWindow.cs").ToString());
        Assert.That(text, Does.Contain(Squash("const int NumButtons = 6;")));

        var draw = Squash(ClientSource.Method("Windows/DesyncedWindow.cs", "DesyncedWindow", "DoWindowContents").ToString());
        Assert.That(draw, Does.Contain("ReportTexts.Button"));
        Assert.That(draw, Does.Contain(Squash("infoWritten ? null :")));
        Assert.That(draw, Does.Contain(",!infoWritten"));
        Assert.That(draw, Does.Contain("ReportFile.Make("));
        Assert.That(draw, Does.Contain("ReportKind.Desync"));
        AssertMakeCall("Windows/DesyncedWindow.cs", "DesyncedWindow", "DoWindowContents", "Multiplayer.session?.connector?.GetConnectionString()");
        Assert.That(draw, Does.Contain("ConnectionText.HostOf("));
        Assert.That(draw, Does.Contain("desyncInfo.local.startTick"));
    }

    // Make takes the facts, true (the newest desync zip of this run) and the connect string for the port redaction.
    private static void AssertMakeCall(string file, string type, string method, string connect)
    {
        var calls = ClientSource.Method(file, type, method).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "ReportFile.Make").ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        var args = calls[0].ArgumentList.Arguments;
        Assert.That(args, Has.Count.EqualTo(3));
        Assert.That(Squash(args[1].ToString()), Is.EqualTo("true"));
        Assert.That(Squash(args[2].ToString()), Is.EqualTo(connect));
    }

    [Test]
    public void TheDisconnectedWindow_PassesTheSessionsConnectString()
    {
        AssertMakeCall("Windows/DisconnectedWindow.cs", "DisconnectedWindow", "DrawButtons", "reportConnect");
        var body = Squash(ClientSource.Method("Session/MultiplayerSession.cs", "MultiplayerSession", "Disconnected").ToString());
        Assert.That(body, Does.Contain("reportConnect=connector?.GetConnectionString()"));
    }

    [Test]
    public void TheReportFile_UsesTheCommonRules()
    {
        var text = File.ReadAllText(ClientSource.File("Util/ReportFile.cs"));
        foreach (var call in new[] { "ProblemReport.RedactPorts(", "ProblemReport.NewestSince(", "ProblemReport.UniqueFileName(", "ProblemReport.RedactDesyncZip(" })
            Assert.That(text, Does.Contain(call), call);
    }

    [Test]
    public void TheDesyncedWindow_NamesTheReportInTheAutomaticResyncLines()
    {
        var body = Squash(ClientSource.Method("Windows/DesyncedWindow.cs", "DesyncedWindow", "AutoResyncText").ToString());
        Assert.That(body, Does.Contain("ReportTexts.QuickRepeatLine"));
        Assert.That(body, Does.Contain("ReportTexts.CapLine"));
    }

    [Test]
    public void TheDisconnectedWindow_HasAReportButtonDrawnBeforeTheEarlyReturn()
    {
        var draw = Squash(ClientSource.Method("Windows/DisconnectedWindow.cs", "DisconnectedWindow", "DrawButtons").ToString());
        var report = draw.IndexOf("ReportTexts.Button", StringComparison.Ordinal);
        Assert.That(report, Is.GreaterThanOrEqualTo(0));
        Assert.That(draw.IndexOf("ReportFile.Make(", StringComparison.Ordinal), Is.GreaterThan(report));
        Assert.That(report, Is.LessThan(draw.IndexOf(Squash("if (info.specialButtonTranslated == null) return;"),
            StringComparison.Ordinal)));
    }

    [Test]
    public void TheSession_BuildsTheFactsWhileItStillExists()
    {
        var body = Squash(ClientSource.Method("Session/MultiplayerSession.cs", "MultiplayerSession", "Disconnected").ToString());
        Assert.That(body, Does.Contain("ReportFactsOf(info)"));
        var facts = Squash(ClientSource.Method("Session/MultiplayerSession.cs", "MultiplayerSession", "ReportFactsOf").ToString());
        Assert.That(facts, Does.Contain("ReportKind.Disconnect"));
        Assert.That(body, Does.Contain(Squash("pinWait = PinWaitRetrier.Offer(info, this)")));
        Assert.That(facts, Does.Contain("info.keyedText"));
        Assert.That(facts, Does.Contain("serverBuild??info.serverBuild"));
    }

    [Test]
    public void TheJoinData_SetsTheSessionsServerBuild()
    {
        var body = Squash(ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleJoinData").ToString());
        Assert.That(body, Does.Contain("Multiplayer.session.serverBuild="));
    }

    [Test]
    public void TheProtocolRefusal_SetsTheInfosServerBuild()
    {
        var from = ClientSource.Root("Session/SessionDisconnectInfo.cs").DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "From" && m.ParameterList.Parameters.Count == 2);
        Assert.That(Squash(from.ToString()), Does.Contain("disconnectInfo.serverBuild="));
    }

    [Test]
    public void TheReportFile_PutsNoSavedLoginOrSettingsFileInTheZip()
    {
        var text = File.ReadAllText(ClientSource.File("Util/ReportFile.cs"));
        foreach (var banned in new[] { "SavedLoginStore", "MpSavedLogins", "SavedLogins", "Mod_Multiplayer" })
            Assert.That(text, Does.Not.Contain(banned), banned);
        Assert.That(text, Does.Contain("LogGenerator.PrepareLogData()"));
        Assert.That(text, Does.Contain("MetadataGenerator.Generate()"));
    }
}
