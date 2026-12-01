using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class PageColonyAwayWiringTest
{
    private const string Page = "Social/PageColonyAway.cs";
    private const string Collector = "UI/AwayCollector.cs";
    private const string Reader = "UI/PresenceReader.cs";
    private const string Window = "Windows/PresenceWindow.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ThePage_ImplementsIColonyAway_AndReadsTheSummaryPageThroughTheCache()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Page)));
        Assert.That(text, Does.Contain("classPageColonyAway:IColonyAway"));
        Assert.That(text, Does.Contain("PageCache.Get(PageKind.Summary)"));
        Assert.That(text, Does.Contain("ColonyAwayRows.Parse(cached.Rows)"));
        Assert.That(text, Does.Contain("ColonyAwayRows.AwayText(page,factionId,elapsed)"));
        Assert.That(text, Does.Contain("cached.Age(Time.realtimeSinceStartup)"));
    }

    [Test]
    public void ThePageSource_NeverParsesChat_AndSendsNoPacketOfItsOwn()
    {
        var text = File.ReadAllText(ClientSource.File(Page));
        Assert.That(text, Does.Not.Contain("/seen"));
        Assert.That(text, Does.Not.Contain("ClientChatPacket"));
        Assert.That(text, Does.Not.Contain("Multiplayer.Client.Send"));
    }

    [Test]
    public void TheReader_UsesThePageAsItsLastVisitSource()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Reader)));
        Assert.That(text, Does.Contain("IColonyAwayAway{get;set;}=newPageColonyAway();"));
        Assert.That(text, Does.Not.Contain("=newNoColonyAway()"));
        Assert.That(text, Does.Contain("Away.AwayText(faction.loadID)"));
    }

    [Test]
    public void TheWindow_AsksForThePageWhenItOpens_AndEvery30Seconds_NeverPerFrame()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Window)));
        Assert.That(text, Does.Contain("constfloatPageSeconds=30f;"));
        Assert.That(Squash(ClientSource.Method(Window, "PresenceWindow", "DoWindowContents").ToString()),
            Does.Contain("if(Time.realtimeSinceStartup>=nextPageAt){nextPageAt=Time.realtimeSinceStartup+PageSeconds;PageCache.Request(PageKind.Summary);}"));
    }

    [Test]
    public void TheCollector_AsksOncePerSession_AfterTheDigest_AndWaitsForThePageBeforeItOpens()
    {
        var tick = Squash(ClientSource.Method(Collector, "AwayCollector", "Tick").ToString());
        Assert.That(tick, Does.Contain("PageColonyAway.RequestOnce()"));
        Assert.That(tick, Does.Contain("since>=20f||now-lastLineAt>=5f"));
        Assert.That(tick, Does.Contain("PageColonyAway.Settled()"));
        Assert.That(Squash(ClientSource.Method(Collector, "AwayCollector", "Begin").ToString()), Does.Contain("PageColonyAway.Reset()"));
        var text = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(text, Does.Contain("Sources=new(){PageColonyAway.AddTo}"));
        // The pending flag of the join is cleared before Tick does any of this.
        Assert.That(tick.IndexOf("ViewRecallClient.Pending", StringComparison.Ordinal),
            Is.LessThan(tick.IndexOf("PageColonyAway.RequestOnce()", StringComparison.Ordinal)));
    }

    [Test]
    public void TheRequest_GoesOnlyThroughThePageCache()
    {
        var request = Squash(ClientSource.Method(Page, "PageColonyAway", "RequestOnce").ToString());
        Assert.That(request, Does.Contain("PageCache.TryRequest(PageKind.Summary)"));
        Assert.That(request, Does.Contain("ReferenceEquals(requestedSession,Multiplayer.session)"));
    }

    [Test]
    public void ThePageSource_AddsCardsWithoutChangingTheWindow()
    {
        var add = Squash(ClientSource.Method(Page, "PageColonyAway", "AddTo").ToString());
        Assert.That(add, Does.Contain("ColonyAwayRows.CardLines("));
        Assert.That(add, Does.Contain("data.Cards"));
        Assert.That(add, Does.Contain("ColonyAwayRows.WorldLines(page.World)"));
        Assert.That(Squash(File.ReadAllText(ClientSource.File("Windows/AwayWindow.cs"))), Does.Not.Contain("PageColonyAway"));
    }

    [Test]
    public void ThePageFile_IsInterfaceOnly() => InterfaceOnly.AssertClean(Page);

    [Test]
    public void TheWorldLines_AreHiddenOnlyByABackLine()
    {
        var add = Squash(ClientSource.Method(Page, "PageColonyAway", "AddTo").ToString());
        Assert.That(add, Does.Contain("ColonyAwayRows.HasBackLine(data.ServerLines)"));
        Assert.That(add, Does.Not.Contain("data.ServerLines.Count==0"));
    }

    [Test]
    public void PageNews_NeverDecidesAloneThatTheWindowOpens()
    {
        var add = Squash(ClientSource.Method(Page, "PageColonyAway", "AddTo").ToString());
        Assert.That(add, Does.Contain("newAwayCard(row.Label,lines,false,row.FactionId)"));
        Assert.That(add, Does.Contain("cardwith{Lines=merged}"));
        Assert.That(add, Does.Contain("data.ExtraServerLines.AddRange("));
        var collector = Squash(File.ReadAllText(ClientSource.File(Collector)));
        Assert.That(collector, Does.Contain("publicboolHasContent=>ServerLines.Count>0||OwnHasNews||Cards.Any(c=>c.Changed);"));
    }

    [Test]
    public void ARefusedRequest_IsNotMarkedAsMade_AndTheWaitStillHasItsBound()
    {
        var request = Squash(ClientSource.Method(Page, "PageColonyAway", "RequestOnce").ToString());
        Assert.That(request, Does.Contain("if(!PageCache.TryRequest(PageKind.Summary))return;"));
        Assert.That(request.IndexOf("requestedSession=Multiplayer.session;", StringComparison.Ordinal),
            Is.GreaterThan(request.IndexOf("TryRequest", StringComparison.Ordinal)));
        var settled = Squash(ClientSource.Method(Page, "PageColonyAway", "Settled").ToString());
        Assert.That(settled, Does.Contain("now-wantedAt>=SettleSeconds"));
        Assert.That(Squash(File.ReadAllText(ClientSource.File("Social/PageCache.cs"))), Does.Contain("publicstaticboolTryRequest(PageKindkind)"));
    }

    [Test]
    public void TheWindow_ShowsTheExtraLinesInTheServerBlock()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Windows/AwayWindow.cs")));
        Assert.That(text, Does.Contain("data.ExtraServerLines"));
        Assert.That(text, Does.Not.Contain("PageColonyAway"));
    }
}

