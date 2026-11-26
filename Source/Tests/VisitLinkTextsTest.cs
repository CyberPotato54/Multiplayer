using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkTextsTest
{
    [Test]
    public void Title_OneColony_AndMore()
    {
        VisitLinkTexts.Title(new[] { "Ben" }).Should().Be("Linked with Ben's colony");
        VisitLinkTexts.Title(new[] { "Ben", "Cy", "Di" }).Should().Be("Linked with Ben's colony and 2 more");
    }

    [Test]
    public void Detail_Exact() =>
        VisitLinkTexts.Detail("Ana", 3, 14).Should().Be("One speed and one pause. Visitors: Ana (3). About 14 min left.");

    [Test]
    public void Detail_UnknownCount_HidesTheCount() =>
        VisitLinkTexts.Detail("Ana", -1, 14).Should().Be("One speed and one pause. Visitors: Ana. About 14 min left.");

    [Test]
    public void Detail_ZeroVisitors_ShowsTheZero() =>
        VisitLinkTexts.Detail("Ana", 0, 5).Should().Be("One speed and one pause. Visitors: Ana (0). About 5 min left.");

    [Test]
    public void CardDetail_ShortForm_AndFirstSentence()
    {
        VisitLinkTexts.CardDetail("Ana", 3, 14).Should().Be("Ana (3). About 14 min left.");
        VisitLinkTexts.CardDetail("Ana", -1, 14).Should().Be("Ana. About 14 min left.");
        VisitLinkTexts.FirstSentence("Link paused: Ben is offline. Your pawns wait.").Should().Be("Link paused: Ben is offline.");
        VisitLinkTexts.FirstSentence("Link paused: Ana is offline.").Should().Be("Link paused: Ana is offline.");
    }

    [Test]
    public void EndMessage_HostFactionUnknown_LeavesTheNameOut()
    {
        VisitLinkTexts.EndMessage("", VisitLinkRules.ReasonMapGone, "faction -1", "Visa", true)
            .Should().Be("The link ended: the host map is gone.");
        VisitLinkTexts.EndMessage("", VisitLinkRules.ReasonMapGone, "x", "Visa", false)
            .Should().Be("The link ended: the host map is gone. Both maps keep their speed.");
    }

    [Test]
    public void MinutesLeft_RoundsUp_NeverBelowZero()
    {
        VisitLinkTexts.MinutesLeft(71999, 72000).Should().Be(1);
        VisitLinkTexts.MinutesLeft(0, 72000).Should().Be(20);
        VisitLinkTexts.MinutesLeft(80000, 72000).Should().Be(0);
    }

    [Test]
    public void Warn_AtTheWarnTicks()
    {
        VisitLinkTexts.Warn(72000 - 7200, 72000, 7200).Should().BeTrue();
        VisitLinkTexts.Warn(72000 - 7201, 72000, 7200).Should().BeFalse();
    }

    [Test]
    public void StartMessage_RunningAndPaused()
    {
        VisitLinkTexts.StartMessage("Ben", "Ana", false).Should().Contain("20 minutes").And.Contain("Ben");
        VisitLinkTexts.StartMessage("Ben", "Ana", true)
            .Should().Be("Both colonies are paused. Press play to continue together.");
    }

    [TestCase("visitors left", "the visitors left")]
    [TestCase("time limit", "20 minute limit")]
    [TestCase("ended by host", "Hosta ended it")]
    [TestCase("ended by visitor", "Visa ended it")]
    [TestCase("colonies at war", "at war")]
    [TestCase("switched off", "switched off")]
    [TestCase("map gone", "map is gone")]
    public void EndMessage_PerReason(string reason, string part)
    {
        var text = VisitLinkTexts.EndMessage("Ben", reason, "Hosta", "Visa", false);
        text.Should().Contain(part).And.Contain("Ben").And.EndWith("Both maps keep their speed.");
        VisitLinkTexts.EndMessage("Ben", reason, "Hosta", "Visa", true).Should().NotContain("keep their speed");
    }

    [Test]
    public void LinkAgainLine_Exact() =>
        VisitLinkTexts.LinkAgainLine("Ana").Should().Be("Ana's colonists are on your map. Your colonies are not linked.");

    [Test]
    public void SuspendedLine_HostOfflineAndVisitorOffline()
    {
        VisitLinkTexts.SuspendedLine(true, "Ben", "Ana")
            .Should().Be("Link paused: Ben is offline. Your pawns on Ben's map wait until Ben returns.");
        VisitLinkTexts.SuspendedLine(false, "Ben", "Ana").Should().Be("Link paused: Ana is offline.");
    }

    [Test]
    public void AdminSwitchLine_OnAndOff()
    {
        VisitLinkTexts.AdminSwitchLine(true).Should().Be("Visit links: on. Click to switch them off for this world.");
        VisitLinkTexts.AdminSwitchLine(false).Should().Be("Visit links: off. Click to switch them on for this world.");
    }

    [Test]
    public void ShownTo_OnlyAnEndColony()
    {
        VisitLinkTexts.ShownTo(10, 10, 20).Should().BeTrue();
        VisitLinkTexts.ShownTo(20, 10, 20).Should().BeTrue();
        VisitLinkTexts.ShownTo(30, 10, 20).Should().BeFalse();
        VisitLinkTexts.ShownTo(-1, 10, 20).Should().BeFalse();
    }

    [Test]
    public void NoStringHasAnEmDash()
    {
        var all = new List<string>
        {
            VisitLinkTexts.Title(new[] { "A" }), VisitLinkTexts.Title(new[] { "A", "B" }),
            VisitLinkTexts.Detail("A", 1, 2), VisitLinkTexts.Detail("A", -1, 2), VisitLinkTexts.CardDetail("A", 1, 2),
            VisitLinkTexts.EndMessage("", VisitLinkRules.ReasonMapGone, "H", "V", false),
            VisitLinkTexts.StartMessage("A", "B", false), VisitLinkTexts.StartMessage("A", "B", true),
            VisitLinkTexts.LinkAgainLine("A"), VisitLinkTexts.SuspendedLine(true, "A", "B"),
            VisitLinkTexts.SuspendedLine(false, "A", "B"), VisitLinkTexts.AdminSwitchLine(true),
            VisitLinkTexts.AdminSwitchLine(false), VisitLinkTexts.EndMessage("A", "other reason", "H", "V", false),
        };
        foreach (var reason in new[]
                 {
                     VisitLinkRules.ReasonVisitorsLeft, VisitLinkRules.ReasonTimeLimit, VisitLinkRules.ReasonEndedByHost,
                     VisitLinkRules.ReasonEndedByVisitor, VisitLinkRules.ReasonWar, VisitLinkRules.ReasonMapGone,
                     VisitLinkRules.ReasonSwitchedOff,
                 })
        {
            all.Add(VisitLinkTexts.EndMessage("A", reason, "H", "V", false));
            all.Add(VisitLinkTexts.EndMessage("A", reason, "H", "V", true));
        }

        all.Should().NotContain(s => s.Contains('\u2014'));
    }
}
