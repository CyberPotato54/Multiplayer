using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class BoardRulesTest
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private static BoardLine Line(int id, string key, DateTime? created = null, DateTime? filled = null) =>
        new() { Id = id, Kind = BoardKind.Need, Key = key, Name = key, Text = "steel", CreatedUtc = created ?? Now, FilledUtc = filled };

    [Test]
    public void AnOpenLine_ExpiresAfterFourteenDays_AtTheEdge()
    {
        var line = Line(1, "ben", Now);
        Assert.That(BoardRules.Expired(line, Now.AddDays(14).AddSeconds(-1)), Is.False);
        Assert.That(BoardRules.Expired(line, Now.AddDays(14)), Is.True);
    }

    [Test]
    public void AFilledLine_ExpiresAfterOneDay_NotAfterFourteen()
    {
        var line = Line(1, "ben", Now, Now.AddDays(2));
        Assert.That(BoardRules.Expired(line, Now.AddDays(2).AddHours(24).AddSeconds(-1)), Is.False);
        Assert.That(BoardRules.Expired(line, Now.AddDays(2).AddHours(24)), Is.True);
    }

    [Test]
    public void TheText_IsAtMostSixtyCharacters_AndNotEmpty()
    {
        var none = new List<BoardLine>();
        Assert.That(BoardRules.CanAdd(none, "ben", new string('x', 60)), Is.EqualTo(BoardAddResult.Ok));
        Assert.That(BoardRules.CanAdd(none, "ben", new string('x', 61)), Is.EqualTo(BoardAddResult.TooLong));
        Assert.That(BoardRules.CanAdd(none, "ben", ""), Is.EqualTo(BoardAddResult.Empty));
        Assert.That(BoardRules.CanAdd(none, "ben", "   "), Is.EqualTo(BoardAddResult.Empty));
    }

    [Test]
    public void ThreeOpenLinesPerAccount_AFilledOneDoesNotCount()
    {
        var lines = new List<BoardLine> { Line(1, "ben"), Line(2, "ben"), Line(3, "ben", filled: Now), Line(4, "cid") };
        Assert.That(BoardRules.CanAdd(lines, "ben", "x"), Is.EqualTo(BoardAddResult.Ok));
        lines.Add(Line(5, "ben"));
        Assert.That(BoardRules.CanAdd(lines, "ben", "x"), Is.EqualTo(BoardAddResult.TooManyOwn));
        Assert.That(BoardRules.CanAdd(lines, "cid", "x"), Is.EqualTo(BoardAddResult.Ok));
    }

    [Test]
    public void FortyLinesOnTheBoard_ThenFull()
    {
        var lines = Enumerable.Range(0, 40).Select(i => Line(i + 1, "a" + i)).ToList();
        Assert.That(BoardRules.CanAdd(lines, "newcomer", "x"), Is.EqualTo(BoardAddResult.Full));
        lines.RemoveAt(0);
        Assert.That(BoardRules.CanAdd(lines, "newcomer", "x"), Is.EqualTo(BoardAddResult.Ok));
    }

    [Test]
    public void ThePosterAndAnAdminMayRemove_OnlyThePosterMayFill()
    {
        var line = Line(1, "ben");
        Assert.That(BoardRules.CanRemove(line, "ben", false), Is.True);
        Assert.That(BoardRules.CanRemove(line, "cid", false), Is.False);
        Assert.That(BoardRules.CanRemove(line, "cid", true), Is.True);
        Assert.That(BoardRules.CanFill(line, "ben"), Is.True);
        Assert.That(BoardRules.CanFill(line, "cid"), Is.False);
        line.FilledUtc = Now;
        Assert.That(BoardRules.CanFill(line, "ben"), Is.False);
    }

    [Test]
    public void TheJoinCount_IsOpenLinesOfOthers_Only()
    {
        var lines = new List<BoardLine>
        {
            Line(1, "ben"), Line(2, "cid"), Line(3, "dee"), Line(4, "eve", filled: Now), Line(5, "fay", Now.AddDays(-20))
        };
        Assert.That(BoardRules.OpenOfOthers(lines, "ben", Now), Is.EqualTo(2), "cid and dee; not mine, not filled, not expired");
        Assert.That(BoardRules.OpenOfOthers(lines, "zed", Now), Is.EqualTo(3));
        Assert.That(BoardRules.OpenOfOthers(new List<BoardLine>(), "ben", Now), Is.EqualTo(0));
    }

    [Test]
    public void TheTexts_AreTheExactSentences()
    {
        Assert.That(BoardTexts.ListLine(1, "ben's colony", BoardKind.Need, "300 steel", "2 days ago", false),
            Is.EqualTo("[Board] 1: ben's colony needs: 300 steel (2 days ago)"));
        Assert.That(BoardTexts.ListLine(2, "cid's colony", BoardKind.Spare, "2 bionic arms", "1 h ago", false),
            Is.EqualTo("[Board] 2: cid's colony can spare: 2 bionic arms (1 h ago)"));
        Assert.That(BoardTexts.ListLine(3, "ben's colony", BoardKind.Need, "300 steel", "3 h ago", true),
            Is.EqualTo("[Board] 3: ben's colony filled: 300 steel (filled, 3 h ago)"));
        Assert.That(BoardTexts.JoinLine(4), Is.EqualTo("[Board] 4 lines on the board. /board shows them."));
        Assert.That(BoardTexts.JoinLine(1), Is.EqualTo("[Board] 1 line on the board. /board shows them."));
        Assert.That(BoardTexts.PostedEvent("ben's colony", BoardKind.Need, "300 steel"), Is.EqualTo("ben's colony needs: 300 steel."));
        Assert.That(BoardTexts.SectionTitle + BoardTexts.NeedButton + BoardTexts.SpareButton + BoardTexts.RemoveButton +
                    BoardTexts.FilledButton + BoardTexts.Empty, Is.EqualTo("BoardNeedCan spareRemoveFilledNothing is posted."));
    }

    [Test]
    public void TheLines_AreBuiltFromThePrefixConstant()
    {
        Assert.That(BoardTexts.ListLine(1, "x", BoardKind.Need, "y", "z", false), Does.StartWith(ChatPrefixes.Board));
        Assert.That(BoardTexts.JoinLine(2), Does.StartWith(ChatPrefixes.Board));
    }

    [TestCase("need", "ben's colony", "300 steel", "ben's colony needs: 300 steel")]
    [TestCase("spare", "cid's colony", "2 arms", "cid's colony can spare: 2 arms")]
    [TestCase("filled", "ben's colony", "300 steel", "ben's colony filled: 300 steel")]
    public void TheRowText_UsesTheWordsOfTheTextClass(string kind, string colony, string text, string expected) =>
        Assert.That(BoardTexts.RowText(colony, kind, text), Is.EqualTo(expected));
}
