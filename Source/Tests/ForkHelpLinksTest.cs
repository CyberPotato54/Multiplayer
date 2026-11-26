namespace Tests;

/// <summary>
/// Final sweep L-2: the in-game help sent the fork's players to the upstream team's Discord. The chat line after
/// hosting and the server browser now point at the fork's Workshop page, and the one remaining upstream link is a
/// labelled credit.
/// </summary>
[TestFixture]
public class ForkHelpLinksTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static string ClientRoot() => Path.GetDirectoryName(ClientSource.File("Multiplayer.cs"))!;

    [Test]
    public void NoClientFile_NamesTheUpstreamDiscord()
    {
        var hits = Directory.EnumerateFiles(ClientRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("discord.gg") || text.Contains("DiscordLink") || text.Contains("MpDiscordButton");
            })
            .Select(f => Path.GetRelativePath(ClientRoot(), f))
            .ToList();
        Assert.That(hits, Is.Empty);
    }

    [Test]
    public void TheChatAfterHosting_PointsAtTheWorkshopPage()
    {
        var prepare = Squash(ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "PrepareGame").ToString());
        Assert.That(prepare, Does.Contain("Multiplayer.session.AddMsg(Multiplayer.ReportProblemsText,false);"));
        Assert.That(prepare, Does.Not.Contain("ChatMsg_Url"));

        var text = ConstantText("Multiplayer.cs", "ReportProblemsText");
        Assert.That(text, Does.Contain("Steam Workshop page").And.Not.Contain("Discord").And.Not.Contain("http"));
    }

    [Test]
    public void TheServerBrowser_HasOneLabelledCreditLink_AndTheReportLine()
    {
        var draw = Squash(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "DrawInfoButtons").ToString());
        Assert.That(draw, Does.Not.Contain("DiscordIcon"));
        Assert.That(System.Text.RegularExpressions.Regex.Matches(draw, @"Application\.OpenURL\(").Count, Is.EqualTo(1));
        Assert.That(draw, Does.Contain("Button(MultiplayerStatic.WebsiteIcon,OriginalProjectLabel,"));
        Assert.That(draw, Does.Contain("\"Reportproblemsonthemod'sSteamWorkshoppage.\""));

        Assert.That(ConstantText("Windows/ServerBrowser.cs", "OriginalProjectLabel"), Does.Contain("credit"));
        Assert.That(ConstantText("Windows/ServerBrowser.cs", "OriginalProjectTip"),
            Does.Contain("fork").And.Contain("Steam Workshop page"));
    }

    // About.xml's url names the fork's public repository (A272); its description keeps the upstream GitHub page as
    // credit.
    [Test]
    public void AboutXmlsUrl_IsTheForksRepository_AndTheUpstreamCreditStays()
    {
        var about = File.ReadAllText(Path.Combine(ClientRoot(), "..", "..", "About", "About.xml"));
        Assert.That(about, Does.Contain("<url>https://github.com/CyberPotato54/Multiplayer</url>"));
        Assert.That(about, Does.Contain("Upstream: https://github.com/rwmt/Multiplayer"));
        Assert.That(about, Does.Not.Contain("discord"));
    }

    private static string ConstantText(string file, string name)
    {
        var declarator = ClientSource.Root(file).DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax>()
            .Single(v => v.Identifier.Text == name);
        return declarator.Initializer!.Value.ToString();
    }
}
