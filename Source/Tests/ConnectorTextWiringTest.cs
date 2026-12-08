namespace Tests;

[TestFixture]
public class ConnectorTextWiringTest
{
    private const string Registry = "Util/ConnectorRegistry.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheLiteNetConnector_ParsesAndWritesThroughLnlAddress()
    {
        var parse = Squash(ClientSource.Method(Registry, "LiteNetConnector", "TryParse").ToString());
        Assert.That(parse, Does.Contain("LnlAddress.TryParse("));

        var write = Squash(ClientSource.Method(Registry, "LiteNetConnector", "GetConnectionString").ToString());
        Assert.That(write, Does.Contain("LnlAddress.Format("));
    }

    // An IPv6 invite reaches the pending join file through the connector's own text, which is bracketed.
    [Test]
    public void TheInviteJoin_WritesThePendingTextFromTheConnector()
    {
        var join = Squash(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "JoinInvite").ToString());
        Assert.That(join, Does.Contain("varconnector=ConnectorRegistry.LiteNet(invite.Address,invite.Port);"));
        Assert.That(join, Does.Contain("UpdateNow.ActionFor(connector.GetConnectionString(),invite.Build)"));
    }

    [Test]
    public void TheLiteNetConnector_NoLongerSplitsOnColons()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Registry)));
        Assert.That(text, Does.Not.Contain("Split(':'"));
    }

    // The Direct tab's typed text takes the same port rule as a saved join text (1 to 65535) for a host name.
    [Test]
    public void TheDirectTab_ReadsAHostNameWithTheJoinTextRules()
    {
        var direct = Squash(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "DirectConnect").ToString());
        Assert.That(direct, Does.Contain("LnlAddress.TryParse(addr,"));
        Assert.That(direct, Does.Not.Contain("MaxPort"));
    }

    // An empty field, or only a colon, is refused as 0.1.2 did, not read as the default host.
    [Test]
    public void TheDirectTab_RefusesAnEmptyHost()
    {
        var direct = Squash(ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "DirectConnect").ToString());
        Assert.That(direct, Does.Contain("addr.Trim(':').Length==0"));
        Assert.That(direct.IndexOf("addr.Trim(':').Length==0"), Is.LessThan(direct.IndexOf("Endpoints.TryParse")));
    }

    [Test]
    public void TheRejoinShiftClick_PassesTheConnectorsOwnText()
    {
        var click = Squash(ClientSource.Method("UI/RejoinMenu.cs", "RejoinMenu", "Click").ToString());
        Assert.That(click, Does.Contain("RequestWindowFor(connector.GetConnectionString(),"));
    }

    [Test]
    public void TheLetterLabelAndBadge_ClampTheirOwnTicksLeftAtZero()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/ChoiceLetterBadge.cs")));
        Assert.That(text, Does.Contain("Math.Max(0,__instance.disappearAtTick-LetterClock.Ticks(__instance))"));
        Assert.That(text, Does.Contain("Math.Max(0,timed.disappearAtTick-LetterClock.Ticks(timed))"));
    }
}
