using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class SpeedReasonTest
{
    private static readonly SpeedPlayer[] NoPlayers = new SpeedPlayer[0];

    private static SpeedFacts With(bool session = false, bool held = false, bool forced = false, string? linked = null,
        float serverTime = 0f, int behind = 0, SpeedPlayer[]? players = null) =>
        new(session, held, forced, linked, serverTime, behind, players ?? NoPlayers);

    [Test]
    public void NothingLimits_GivesNull() => Assert.That(SpeedReason.Of(SpeedFacts.None), Is.Null);

    [Test]
    public void EachReason_HasItsText()
    {
        Assert.That(SpeedReason.Of(With(session: true)),
            Is.EqualTo("Paused by a window that is open (a trade, a caravan or a dialog)."));
        Assert.That(SpeedReason.Of(With(held: true)),
            Is.EqualTo("Paused: nobody plays this colony and the server holds it."));
        Assert.That(SpeedReason.Of(With(forced: true)),
            Is.EqualTo("Capped to normal for a short time after a big event."));
        Assert.That(SpeedReason.Of(With(linked: "Benburg")),
            Is.EqualTo("Capped by a linked colony: Benburg's map runs slower."));
        Assert.That(SpeedReason.Of(With(behind: 40)),
            Is.EqualTo("Your game is 40 ticks behind the server. It catches up by itself."));
        Assert.That(SpeedReason.Of(With(serverTime: 33.334f, players: new[] { new SpeedPlayer(2, "ben", 90, 20f, false) })),
            Is.EqualTo("The server runs at 50% speed because ben is 90 ticks behind."));
    }

    [Test]
    public void TheOrder_FirstThatAppliesWins()
    {
        Assert.That(SpeedReason.Of(With(held: true, behind: 80)), Does.StartWith("Paused: nobody plays"));
        Assert.That(SpeedReason.Of(With(session: true, held: true)), Does.StartWith("Paused by a window"));
        Assert.That(SpeedReason.Of(With(held: true, forced: true, linked: "x")), Does.StartWith("Paused: nobody"));
        Assert.That(SpeedReason.Of(With(forced: true, linked: "x")), Does.StartWith("Capped to normal"));
        Assert.That(SpeedReason.Of(With(linked: "x", serverTime: 40f,
            players: new[] { new SpeedPlayer(1, "ann", 50, 1f, true) })), Does.StartWith("Capped by a linked"));
        Assert.That(SpeedReason.Of(With(serverTime: 40f, behind: 60,
            players: new[] { new SpeedPlayer(1, "ann", 60, 1f, true) })), Does.StartWith("The server runs at"));
    }

    [Test]
    public void TheSlowestPlayer_IsPickedByBehindThenFrameTimeThenId()
    {
        var a = new SpeedPlayer(5, "ann", 10, 5f, false);
        var b = new SpeedPlayer(2, "ben", 30, 1f, false);
        var c = new SpeedPlayer(3, "cid", 30, 9f, false);
        var d = new SpeedPlayer(1, "dee", 30, 9f, false);
        Assert.That(SpeedReason.Slowest(new[] { a, b }), Is.SameAs(b));
        Assert.That(SpeedReason.Slowest(new[] { a, b, c }), Is.SameAs(c));
        Assert.That(SpeedReason.Slowest(new[] { c, d, a }), Is.SameAs(d));
        Assert.That(SpeedReason.Slowest(NoPlayers), Is.Null);
    }

    [Test]
    public void TheViewerAsTheSlowest_UsesYourGame()
    {
        var text = SpeedReason.Of(With(serverTime: 33.334f, players: new[]
        {
            new SpeedPlayer(1, "ann", 70, 3f, true), new SpeedPlayer(2, "ben", 5, 9f, false)
        }));
        Assert.That(text, Is.EqualTo("The server runs at 50% speed because your game is 70 ticks behind."));
    }

    [Test]
    public void WhenNobodyIsBehind_TheLargestFrameTimeIsNamed()
    {
        var text = SpeedReason.Of(With(serverTime: 33.334f, players: new[]
        {
            new SpeedPlayer(1, "ann", 0, 3f, true), new SpeedPlayer(2, "ben", 0, 9f, false)
        }));
        Assert.That(text, Is.EqualTo("The server runs at 50% speed because ben's game is the slowest."));
    }

    [TestCase(33.334f, 50)]
    [TestCase(1000f, 2)]
    [TestCase(1000000f, 1)]
    [TestCase(17.5f, 95)]
    [TestCase(17.51f, 95)]
    public void ThePercent_IsRoundedAndClamped(float serverTime, int percent) =>
        Assert.That(SpeedReason.Percent(serverTime), Is.EqualTo(percent));

    [Test]
    public void NothingIsSaid_WhenTheServerIsWithin5PercentOfStandard()
    {
        var players = new[] { new SpeedPlayer(2, "ben", 90, 20f, false) };
        Assert.That(SpeedReason.Of(With(serverTime: 16.667f, players: players)), Is.Null);
        Assert.That(SpeedReason.Of(With(serverTime: 17.4f, players: players)), Is.Null);
        Assert.That(SpeedReason.Of(With(serverTime: 17.6f, players: players)), Does.StartWith("The server runs at 95%"));
    }

    [Test]
    public void TheViewerBehind_NeedsMoreThan15()
    {
        Assert.That(SpeedReason.Of(With(behind: 15)), Is.Null);
        Assert.That(SpeedReason.Of(With(behind: 16)), Does.StartWith("Your game is 16 ticks behind"));
    }
}
