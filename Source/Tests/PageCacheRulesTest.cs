using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class PageCacheRulesTest
{
    private double now;
    private PageCacheRules rules = null!;

    [SetUp]
    public void SetUp()
    {
        now = 100;
        rules = new PageCacheRules(() => now);
    }

    private static PageRow[] Rows(params string[] first) => first.Select(f => new PageRow(f)).ToArray();

    [Test]
    public void TheFirstRequestOfAKind_MayGoOut()
    {
        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.True);
    }

    [Test]
    public void ASecondRequestWithin5Seconds_IsHeldBack()
    {
        rules.TryBeginRequest(PageKind.Board);

        now += 4.9;

        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.False);
    }

    [Test]
    public void ARequestAfter5Seconds_MayGoOutAndStartsANewWindow()
    {
        rules.TryBeginRequest(PageKind.Board);

        now += PageCacheRules.MinRequestSeconds;
        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.True);

        now += 1;
        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.False, "the window runs from the request that went out");
    }

    [Test]
    public void AHeldBackRequest_DoesNotExtendTheWindow()
    {
        rules.TryBeginRequest(PageKind.Board);

        now += 3;
        rules.TryBeginRequest(PageKind.Board);
        now += 2;

        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.True);
    }

    [Test]
    public void TheKinds_AreLimitedSeparately()
    {
        rules.TryBeginRequest(PageKind.Board);

        Assert.That(rules.TryBeginRequest(PageKind.Chronicle), Is.True);
        Assert.That(rules.TryBeginRequest(PageKind.Summary), Is.True);
        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.False);
    }

    [Test]
    public void AClockThatGoesBack_DoesNotBlockTheKindForever()
    {
        rules.TryBeginRequest(PageKind.Board);

        now = 1;

        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.True);
    }

    [Test]
    public void NoPageHasArrived_GetIsNull()
    {
        Assert.That(rules.Get(PageKind.Board), Is.Null);
    }

    [Test]
    public void AStoredPage_IsKeptWithTheTimeItArrived()
    {
        rules.Store((byte)PageKind.Board, Rows("a", "b"));

        now += 30;
        var page = rules.Get(PageKind.Board)!;

        Assert.That(page.Kind, Is.EqualTo(PageKind.Board));
        Assert.That(page.Rows.Select(r => r.f0), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(page.ReceivedAt, Is.EqualTo(100));
        Assert.That(page.Age(now), Is.EqualTo(30));
        Assert.That(rules.Get(PageKind.Chronicle), Is.Null);
    }

    [Test]
    public void ANewPage_ReplacesTheLastOfItsKindOnly()
    {
        rules.Store((byte)PageKind.Board, Rows("old"));
        rules.Store((byte)PageKind.Chronicle, Rows("chronicle"));

        now += 10;
        rules.Store((byte)PageKind.Board, Rows("new"));

        Assert.That(rules.Get(PageKind.Board)!.Rows.Single().f0, Is.EqualTo("new"));
        Assert.That(rules.Get(PageKind.Board)!.ReceivedAt, Is.EqualTo(110));
        Assert.That(rules.Get(PageKind.Chronicle)!.Rows.Single().f0, Is.EqualTo("chronicle"));
        Assert.That(rules.Get(PageKind.Chronicle)!.ReceivedAt, Is.EqualTo(100));
    }

    [Test]
    public void AnEmptyOrMissingPage_IsStoredAsEmpty()
    {
        rules.Store((byte)PageKind.Summary, []);
        rules.Store((byte)PageKind.Board, null);

        Assert.That(rules.Get(PageKind.Summary)!.Rows, Is.Empty);
        Assert.That(rules.Get(PageKind.Board)!.Rows, Is.Empty);
    }

    [Test]
    public void TheStoredRows_AreACopy()
    {
        var rows = Rows("a");
        rules.Store((byte)PageKind.Board, rows);

        rows[0] = new PageRow("changed");

        Assert.That(rules.Get(PageKind.Board)!.Rows.Single().f0, Is.EqualTo("a"));
    }

    [TestCase((byte)0)]
    [TestCase((byte)4)]
    [TestCase((byte)255)]
    public void APageOfAnUnknownKind_IsIgnored(byte kind)
    {
        rules.Store(kind, Rows("x"));

        Assert.That(Enum.GetValues<PageKind>().Select(k => rules.Get(k)), Has.All.Null);
    }

    [Test]
    public void Clear_DropsEveryPageAndEveryRequestTime()
    {
        rules.TryBeginRequest(PageKind.Board);
        rules.Store((byte)PageKind.Board, Rows("a"));
        rules.Store((byte)PageKind.Summary, Rows("b"));

        rules.Clear();

        Assert.That(rules.Get(PageKind.Board), Is.Null);
        Assert.That(rules.Get(PageKind.Summary), Is.Null);
        Assert.That(rules.TryBeginRequest(PageKind.Board), Is.True, "a new session may ask at once");
    }

    [Test]
    public void Age_NeverGoesBelowZero()
    {
        rules.Store((byte)PageKind.Board, Rows("a"));

        Assert.That(rules.Get(PageKind.Board)!.Age(now - 50), Is.EqualTo(0));
    }
}
