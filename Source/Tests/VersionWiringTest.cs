using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin where the windows show the
// server's build and the player's own (L8).
[TestFixture]
public class VersionWiringTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    // One statement in DoWindowContents, before the tabs and outside every tab branch, so Lan, Direct, Steam and Host
    // all show the line. It reads MpVersion.Version, never a literal.
    [Test]
    public void TheServerList_ShowsYourVersion_UnderEveryTab()
    {
        var method = ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "DoWindowContents");
        var statements = method.Body!.Statements.Select(x => Squash(x.ToString())).ToList();

        var line = statements.FindIndex(s => s.Contains("VersionTexts.YourVersion("));
        var tabs = statements.FindIndex(s => s.StartsWith("TabDrawer.DrawTabs("));
        Assert.That(line, Is.GreaterThanOrEqualTo(0), "the line is drawn in DoWindowContents itself");
        Assert.That(tabs, Is.GreaterThan(line));
        Assert.That(statements[line], Does.Contain(Squash("Widgets.Label(versionRect, VersionTexts.YourVersion(MpVersion.Version));")));
        Assert.That(statements, Does.Contain(Squash("inRect.yMax -= VersionRowHeight;")));

        foreach (var tab in new[] { "DrawLan", "DrawDirect", "DrawSteam", "DrawHost" })
            Assert.That(ClientSource.Calls(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", tab)),
                Does.Not.Contain("VersionTexts.YourVersion"), tab);

        var text = Squash(File.ReadAllText(ClientSource.File("Windows/ServerBrowser.cs")));
        Assert.That(text, Does.Contain(Squash("public override Vector2 InitialSize => new(800f, 500f + VersionRowHeight);")));
    }

    // The session keeps the line once the join data arrives. It is built from the raw text, which VersionTexts
    // cleans, and from MpVersion.Version. It is set before Complete runs, so the window shows it from that frame on.
    [Test]
    public void TheJoin_KeepsBothBuilds_OnTheSession_AsSoonAsTheJoinDataArrives()
    {
        Assert.That(File.ReadAllText(ClientSource.File("Session/MultiplayerSession.cs")), Does.Contain("public string buildsLine;"));

        var handler = ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleJoinData");
        var statements = handler.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        var set = statements.IndexOf(Squash(
            "Multiplayer.session.buildsLine = VersionTexts.ServerAndYou(remoteInfo.remoteMpVersion, MpVersion.Version);"));
        var schedule = statements.IndexOf(Squash("OnMainThread.Schedule(Complete, 0.3f);"));
        Assert.That(set, Is.GreaterThanOrEqualTo(0));
        Assert.That(schedule, Is.GreaterThan(set));
    }

    // Every connecting window (Connecting, Rejoining, Steam) and every state of it (Connected, Waiting for game data,
    // Downloading) ends its label with the line once the session has it.
    [Test]
    public void TheConnectingWindow_EndsItsLabelWithBothBuilds()
    {
        var method = ClientSource.Method("Windows/ConnectingWindow.cs", "BaseConnectingWindow", "DoWindowContents");
        var statements = method.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        var sw = method.Body.Statements.IndexOf(method.Body.Statements.OfType<SwitchStatementSyntax>().Single());
        var append = statements.IndexOf(Squash("if (Multiplayer.session?.buildsLine is { } builds) label += \"\\n\" + builds;"));
        var draw = statements.IndexOf(Squash("Widgets.Label(textRect, label);"));
        Assert.That(append, Is.EqualTo(sw + 1));
        Assert.That(draw, Is.GreaterThan(append));
    }
}
