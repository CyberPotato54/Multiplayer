using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ChoiceLetterBadgeTextTest
{
    [TestCase(null, "no time limit")]
    [TestCase(0, "ending now")]
    [TestCase(-5, "ending now")]
    [TestCase(1, "under 1 h")]
    [TestCase(1250, "under 1 h")]
    [TestCase(1251, "1 h")]
    [TestCase(2499, "1 h")]
    [TestCase(2500, "1 h")]
    [TestCase(3749, "1 h")]
    [TestCase(3750, "2 h")]
    [TestCase(5000, "2 h")]
    [TestCase(57000, "23 h")]
    [TestCase(59999, "1 d")]
    [TestCase(60000, "1 d")]
    [TestCase(75000, "1 d 6 h")]
    [TestCase(150000, "2 d 12 h")]
    public void TimeLeft_ReadsInHoursAndDays(int? ticks, string expected) =>
        Assert.That(ChoiceLetterBadgeText.TimeLeft(ticks), Is.EqualTo(expected));

    // The game's label writes Mathf.RoundToInt(ticksLeft / 2500f): halves go to the even hour.
    [TestCase(6250, 2)]
    [TestCase(8750, 4)]
    [TestCase(1250, 0)]
    [TestCase(3750, 2)]
    [TestCase(7499, 3)]
    public void LabelHours_RoundLikeTheGamesLetterLabel(int ticks, int hours) =>
        Assert.That(ChoiceLetterBadgeText.LabelHours(ticks), Is.EqualTo(hours));

    [Test]
    public void Short_CountsTheLetters() => Assert.That(ChoiceLetterBadgeText.Short(3), Is.EqualTo("3 open"));

    [Test]
    public void ShortestTicks_SkipsLettersWithNoLimit()
    {
        var rows = new[] { new ChoiceLetterRow("a", null), new ChoiceLetterRow("b", 9000), new ChoiceLetterRow("c", 4000) };
        Assert.That(ChoiceLetterBadgeText.ShortestTicks(rows), Is.EqualTo(4000));
        Assert.That(ChoiceLetterBadgeText.ShortestTicks(new[] { new ChoiceLetterRow("a", null) }), Is.Null);
        Assert.That(ChoiceLetterBadgeText.ShortestTicks(System.Array.Empty<ChoiceLetterRow>()), Is.Null);
    }

    [TestCase(null, false)]
    [TestCase(15000, true)]
    [TestCase(15001, false)]
    [TestCase(0, true)]
    public void IsUrgent_AtSixHoursOrLess(int? ticks, bool expected) =>
        Assert.That(ChoiceLetterBadgeText.IsUrgent(ticks), Is.EqualTo(expected));

    [Test]
    public void SoonestFirst_PutsNoLimitLast_AndBreaksTiesByLabel()
    {
        var rows = new[]
        {
            new ChoiceLetterRow("z", null), new ChoiceLetterRow("b", 3000),
            new ChoiceLetterRow("a", 3000), new ChoiceLetterRow("c", 100)
        };
        Assert.That(ChoiceLetterBadgeText.SoonestFirst(rows).Select(r => r.Label), Is.EqualTo(new[] { "c", "a", "b", "z" }));
    }

    [Test]
    public void Tooltip_ListsEachLetterWithItsTime()
    {
        var rows = new[] { new ChoiceLetterRow("Ransom demand", 5000), new ChoiceLetterRow("Growth moment", 75000) };
        Assert.That(ChoiceLetterBadgeText.Tooltip(rows), Is.EqualTo(
            "Open choices in your colony:\nRansom demand: 2 h\nGrowth moment: 1 d 6 h"));
    }

    [Test]
    public void Tooltip_CutsAfterEightLetters()
    {
        var rows = Enumerable.Range(0, 11).Select(i => new ChoiceLetterRow("L" + i.ToString("00"), 1000 + i)).ToList();
        var lines = ChoiceLetterBadgeText.Tooltip(rows).Split('\n');
        Assert.That(lines, Has.Length.EqualTo(10));
        Assert.That(lines[^1], Is.EqualTo("and 3 more"));
    }

    [Test]
    public void Tooltip_IsEmptyWithoutLetters() =>
        Assert.That(ChoiceLetterBadgeText.Tooltip(System.Array.Empty<ChoiceLetterRow>()), Is.EqualTo(""));

    // Place: the badge box from the last colonist group's frame.
    private const float Line = 18f;

    [Test]
    public void Place_NegativeFrameY_KeepsTheTopOnScreen()
    {
        var (_, y, _, _) = ChoiceLetterBadgeText.Place(300f, -30f, 1920f, Line, 2);
        Assert.That(y, Is.EqualTo(ChoiceLetterBadgeText.ScreenMargin));
    }

    [Test]
    public void Place_FrameYAboveTheMargin_IsRaisedToTheMargin()
    {
        var (_, y, _, _) = ChoiceLetterBadgeText.Place(300f, 0f, 1920f, Line, 2);
        Assert.That(y, Is.EqualTo(ChoiceLetterBadgeText.ScreenMargin));
    }

    [Test]
    public void Place_NormalFrameY_StaysLevelWithTheBar()
    {
        var (x, y, w, _) = ChoiceLetterBadgeText.Place(300f, 40f, 1920f, Line, 2);
        Assert.That(y, Is.EqualTo(40f));
        Assert.That(x, Is.EqualTo(300f + ChoiceLetterBadgeText.Gap));
        Assert.That(w, Is.EqualTo(ChoiceLetterBadgeText.BoxWidth));
    }

    [Test]
    public void Place_NearTheRightEdge_StaysInsideTheScreen()
    {
        var (x, _, w, _) = ChoiceLetterBadgeText.Place(1900f, 40f, 1920f, Line, 2);
        Assert.That(x + w, Is.LessThanOrEqualTo(1920f - ChoiceLetterBadgeText.ScreenMargin));
        Assert.That(x, Is.GreaterThanOrEqualTo(0f));
    }

    [Test]
    public void Place_OneLineIsShorterThanTwo_AndBothFitTheirText()
    {
        var (_, _, _, h1) = ChoiceLetterBadgeText.Place(300f, 40f, 1920f, Line, 1);
        var (_, _, _, h2) = ChoiceLetterBadgeText.Place(300f, 40f, 1920f, Line, 2);
        Assert.That(h1, Is.GreaterThanOrEqualTo(Line));
        Assert.That(h2, Is.GreaterThanOrEqualTo(2 * Line));
        Assert.That(h2 - h1, Is.EqualTo(Line));
    }

    [Test]
    public void Place_TwoLinesAreTallerThanTheOldBox() =>
        Assert.That(ChoiceLetterBadgeText.Place(300f, 40f, 1920f, Line, 2).h, Is.GreaterThan(26f));
}
