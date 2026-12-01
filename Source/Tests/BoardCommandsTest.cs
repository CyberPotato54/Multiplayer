using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class BoardCommandsTest
{
    private NotesRig rig = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    private SocialService Service => SocialModule.For(rig.Server)!;
    private BoardStore Board => Service.Board!;

    private ServerPlayer Online(string name, bool admin = false)
    {
        var player = rig.Join(name, admin);
        rig.Second();
        return player;
    }

    private static string Last(ServerPlayer player) => NotesRig.LastText(player);

    private static List<string> Raw(ServerPlayer player) =>
        NotesRig.Lines(player).Where(l => l.Raw).Select(l => l.Msg).ToList();

    private void RestartModules()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        rig.Restart();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    [Test]
    public void ANeedAndASpare_ArePosted_AndListedNumbered_WithTheAge()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "need 300 steel");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.Posted));
        rig.Second(2 * 3600);
        rig.Say(cid, "spare 2 bionic arms");

        rig.Say(ben, "board");

        var lines = Raw(ben).Where(l => l.StartsWith("[Board] ")).ToList();
        Assert.That(lines, Is.EqualTo(new[]
        {
            "[Board] 1: ben (no colony yet) needs: 300 steel (2 h ago)",
            "[Board] 2: cid (no colony yet) can spare: 2 bionic arms (under a minute ago)"
        }));
    }

    [Test]
    public void AnEmptyBoard_SaysSo()
    {
        var ben = Online("ben");
        rig.Say(ben, "board");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.Empty));
    }

    [Test]
    public void TheLabel_IsTheColonyOfThePoster_WhenTheyHaveOne()
    {
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        rig.Server.factionMemory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        rig.Server.factionMemory.AddMember("ben", "ben", 17, "test");
        var ben = Online("ben");
        rig.Say(ben, "need steel");
        rig.Say(ben, "board");
        Assert.That(Raw(ben).Last(), Does.StartWith("[Board] 1: ben's colony needs: steel"));
    }

    [TestCase("need", "Usage: /need <text>, at most 60 characters.")]
    [TestCase("spare", "Usage: /spare <text>, at most 60 characters.")]
    public void NoText_ShowsTheUsage(string verb, string expected)
    {
        var ben = Online("ben");
        rig.Say(ben, verb);
        Assert.That(Last(ben), Is.EqualTo(expected));
        Assert.That(Board.Lines, Is.Empty);
    }

    [Test]
    public void TheText_IsAtMostSixty_CleanedAndWithoutMarkup()
    {
        var ben = Online("ben");
        rig.Say(ben, "need " + new string('x', 61));
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.TooLong));
        rig.Say(ben, "need <size=99>steel</size>");
        Assert.That(Board.Lines.Single().Text, Is.EqualTo("‹size=99›steel‹/size›"));
    }

    [Test]
    public void ThreePerAccount_FortyOnTheBoard()
    {
        var ben = Online("ben");
        for (var i = 0; i < 3; i++) rig.Say(ben, "need item" + i);
        rig.Say(ben, "need one more");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.TooManyOwn));

        for (var i = 0; i < 13; i++) Board.Add(BoardKind.Spare, "f" + i, "f" + i, "x", rig.Now);
        for (var i = 13; i < 37; i++) Board.Add(BoardKind.Spare, "f" + i, "f" + i, "x", rig.Now);
        var cid = Online("cid");
        rig.Say(cid, "need late");
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.Full));
    }

    [Test]
    public void ThePostRate_SharesTheSixPerTenMinutesWindowOfNotes()
    {
        var ben = Online("ben");
        for (var i = 0; i < 4; i++) rig.Say(ben, "note n" + i);
        rig.Say(ben, "need a");
        rig.Say(ben, "spare b");
        rig.Say(ben, "need c");
        Assert.That(Last(ben), Is.EqualTo(MailTexts.RateLimited), "the sixth post of any kind is the last");
    }

    [Test]
    public void ThePosterAndAnAdmin_CanRemove_OthersCannot()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var root = Online("root", admin: true);
        rig.Say(ben, "need a");
        rig.Say(ben, "need b");

        rig.Say(cid, "board remove 1");
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.NotYours));
        rig.Say(ben, "board remove 1");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.Removed));
        rig.Say(root, "board remove 1");
        Assert.That(Last(root), Is.EqualTo(BoardTexts.Removed));
        Assert.That(Board.Lines, Is.Empty);
        rig.Say(ben, "board remove 1");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.NoSuchLine));
    }

    [Test]
    public void Done_MarksFilled_ForThePosterOnly_AndTheLineGoesAfterADay()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "need steel");

        rig.Say(cid, "board done 1");
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.OnlyPoster));
        rig.Say(ben, "board done 1");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.MarkedFilled));
        rig.Say(ben, "board done 1");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.AlreadyFilled));

        rig.Say(cid, "board");
        Assert.That(Raw(cid).Last(), Does.Contain("filled: steel (filled, "));

        rig.Now = rig.Now.AddHours(24);
        rig.Second();
        rig.Say(cid, "board");
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.Empty));
    }

    [Test]
    public void AnOpenLine_GoesAfterFourteenDays()
    {
        var ben = Online("ben");
        rig.Say(ben, "need steel");
        rig.Now = rig.Now.AddDays(14);
        rig.Second();
        rig.Say(ben, "board");
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.Empty));
    }

    [Test]
    public void TheJoinLine_CountsOnlyOthersOpenLines_AndOnlyWhenThereAreAny()
    {
        var ben = Online("ben");
        rig.Say(ben, "need steel");
        rig.Say(ben, "spare wood");
        var alone = Online("ben2");
        Assert.That(Raw(alone).Any(l => l.StartsWith("[Board] ")), Is.True);
        Assert.That(Raw(alone).Single(l => l.StartsWith("[Board] ")), Is.EqualTo("[Board] 2 lines on the board. /board shows them."));

        Service.SendJoinLines(ben);
        Assert.That(Raw(ben).Any(l => l.Contains("lines on the board")), Is.False, "my own lines are not news to me");
    }

    [Test]
    public void TheBoardPostedEvent_IsRaised_NotAsACommandRunEvent()
    {
        var ben = Online("ben", admin: true);
        rig.Say(ben, "need 300 steel");

        var e = rig.Events.Events.Single(x => x.Kind == "board.posted");
        Assert.That(e.Text, Is.EqualTo("ben (no colony yet) needs: 300 steel."));
        Assert.That(e.Data["kind"], Is.EqualTo("need"));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void ThePage_HasTheRowsOfTheDesign_AndMarksTheViewersOwnLines()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "need 300 steel");
        rig.Say(cid, "spare wood");
        rig.Say(cid, "board done 2");

        var rows = Service.BoardInfo!.Rows(ben);

        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That((rows[0].f1, rows[0].f3, rows[0].f5), Is.EqualTo(("need", "300 steel", "1")));
        Assert.That((rows[1].f1, rows[1].f3, rows[1].f5), Is.EqualTo(("filled", "wood", "0")));
        Assert.That(rows[0].f2, Is.EqualTo("ben (no colony yet)"));
        Assert.That(long.Parse(rows[0].f4), Is.GreaterThanOrEqualTo(0));
        Assert.That(rows[0].f0, Is.Not.Empty);
    }

    [Test]
    public void ThePageProvider_IsRegistered_ForTheBoardKind()
    {
        Assert.That(PageModule.For(rig.Server)!.Has(PageKind.Board), Is.True);
    }

    [Test]
    public void TheLines_SurviveARestart_WithTheirState()
    {
        var ben = Online("ben");
        rig.Say(ben, "need steel");
        rig.Say(ben, "spare wood");
        rig.Say(ben, "board done 2");

        RestartModules();

        Assert.That(Board.Lines.Select(l => (l.Kind, l.Text, l.IsFilled)),
            Is.EqualTo(new[] { (BoardKind.Need, "steel", false), (BoardKind.Spare, "wood", true) }));
        var again = Online("ben");
        rig.Say(again, "need more");
        Assert.That(Board.Lines.Select(l => l.Id).Distinct().Count(), Is.EqualTo(3), "ids keep counting");
    }

    [Test]
    public void TheFile_DropsTheOldestLinesFirst_WhenItIsOverTheCap()
    {
        for (var i = 0; i < 500; i++)
            Board.Add(BoardKind.Need, "k" + i, "k" + i, new string((char)('a' + i % 26), 60), rig.Now);
        Board.Add(BoardKind.Need, "last", "last", "newest", rig.Now);
        Service.File!.Store.MarkDirty();
        Service.File.Store.Flush();

        Assert.That(new FileInfo(rig.Dir.File(SocialFile.FileName)).Length, Is.LessThanOrEqualTo(SocialFile.MaxFileBytes));
        Assert.That(Board.Lines[^1].Text, Is.EqualTo("newest"));
        Assert.That(Board.Lines.Count, Is.LessThan(501), "the oldest went first");
        Assert.That(Board.Lines[0].Key, Is.Not.EqualTo("k0"));
    }

    [Test]
    public void TheConsole_CannotPost_ButCanList()
    {
        rig.Say(rig.Console, "need steel");
        Assert.That(Board.Lines, Is.Empty);
        rig.Say(rig.Console, "board");
        Assert.That(rig.Console.Messages.Last(), Is.EqualTo(BoardTexts.Empty));
    }

    [Test]
    public void NoLiteralBoardPrefix_IsInTheServerSocialFolder()
    {
        var common = Path.GetDirectoryName(ClientSource.CommonFile("Social/BoardRules.cs"))!;
        var server = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(common))!, "Server", "Social");
        foreach (var file in Directory.GetFiles(server, "*.cs"))
            Assert.That(File.ReadAllText(file), Does.Not.Contain("\"[Board] "), file);
    }

    // ---- the post's own id ----

    [Test]
    public void RemoveAndDone_ByPostId_ActOnThatPost_WhateverItsPlaceIsNow()
    {
        var ben = Online("ben");
        rig.Say(ben, "need a");
        rig.Say(ben, "need b");
        rig.Say(ben, "need c");
        var idOfB = Board.Lines[1].Id;

        // The window showed [a, b, c]; a is removed before the click on b, so b is now at place 1.
        rig.Say(ben, "board remove #" + Board.Lines[0].Id);
        rig.Say(ben, "board done #" + idOfB);

        Assert.That(Board.Lines.Select(l => (l.Text, l.IsFilled)), Is.EqualTo(new[] { ("b", true), ("c", false) }));
    }

    [Test]
    public void AStaleId_ThatIsGone_ActsOnNothing_WhereAStalePlaceWouldHitAnotherPost()
    {
        var ben = Online("ben");
        rig.Say(ben, "need a");
        rig.Say(ben, "need b");
        var idOfA = Board.Lines[0].Id;
        rig.Say(ben, "board remove 1");   // a goes; b is now at place 1

        rig.Say(ben, "board remove #" + idOfA);

        Assert.That(Last(ben), Is.EqualTo(BoardTexts.NoSuchLine));
        Assert.That(Board.Lines.Select(l => l.Text), Is.EqualTo(new[] { "b" }), "b was not touched");
    }

    [Test]
    public void AnAdmin_RemovingByAStaleId_CannotHitAStrangersPost()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        var root = Online("root", admin: true);
        rig.Say(ben, "need mine");
        var staleId = Board.Lines[0].Id;
        rig.Say(ben, "board remove #" + staleId);
        rig.Say(cid, "need strangers");

        rig.Say(root, "board remove #" + staleId);

        Assert.That(Last(root), Is.EqualTo(BoardTexts.NoSuchLine));
        Assert.That(Board.Lines.Select(l => l.Text), Is.EqualTo(new[] { "strangers" }));
    }

    [TestCase("#")]
    [TestCase("#x")]
    [TestCase("#0")]
    [TestCase("#-1")]
    [TestCase("##1")]
    [TestCase("#99999999999")]
    public void ABadId_IsNoSuchLine(string arg)
    {
        var ben = Online("ben");
        rig.Say(ben, "need a");
        rig.Say(ben, "board remove " + arg);
        Assert.That(Last(ben), Is.EqualTo(BoardTexts.NoSuchLine));
        Assert.That(Board.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void OnlyThePosterMarksFilled_ById_AndOthersCannotRemove_ById()
    {
        var ben = Online("ben");
        var cid = Online("cid");
        rig.Say(ben, "need a");
        var id = Board.Lines[0].Id;

        rig.Say(cid, "board done #" + id);
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.OnlyPoster));
        rig.Say(cid, "board remove #" + id);
        Assert.That(Last(cid), Is.EqualTo(BoardTexts.NotYours));
        Assert.That(Board.Lines.Single().IsFilled, Is.False);
    }
}
