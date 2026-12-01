using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Social;

namespace Tests;

/// <summary>
/// Every text a player types and another player reads goes through the shared cleaner (GiftNoteRule.CleanName, by way of
/// PlayerText): on the server before it is stored or relayed, and again where it is drawn. The probe text is a RimWorld colour
/// tag with a zero-width character hiding its start, an angle bracket tag and a plain tag.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PlayerTextTest
{
    // "(" ZWSP "*Color=red)": the zero-width character must not hide the tag start from the cleaner.
    private const string Hostile = "(​*Color=red)hi <b>x</b> (*Color=red)";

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
    private string FilePath => rig.Dir.File(SocialFile.FileName);

    private ServerPlayer Online(string name)
    {
        var player = rig.Join(name);
        rig.Second();
        return player;
    }

    private void RestartModules()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        rig.Restart();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    private static void AssertPlain(string text, string where)
    {
        Assert.That(text, Does.Not.Contain("(*").And.Not.Contain("(/"), where + ": a RimWorld tag start");
        Assert.That(text.Contains('<') || text.Contains('>'), Is.False, where + ": an angle bracket");
        Assert.That(text.Any(c => c is >= '​' and <= '‏' or '﻿' or >= '‪' and <= '‮' or >= '⁦' and <= '⁩'),
            Is.False, where + ": a zero-width or bidi character");
        Assert.That(text.Any(char.IsControl), Is.False, where + ": a control character");
    }

    /// <summary>The raw lines of the features, not the server's own help texts (they hold angle brackets of their own).</summary>
    private static List<string> Lines(ServerPlayer player) =>
        NotesRig.Lines(player).Where(l => l.Raw).Select(l => l.Msg).ToList();

    // ---- the cleaner ----

    [Test]
    public void TheCleaner_DefangsTheTagWithAZeroWidthCharacterInIt_AndIsIdempotent()
    {
        var once = PlayerText.Clean(Hostile, 200);
        AssertPlain(once, "clean");
        Assert.That(PlayerText.Clean(once, 200), Is.EqualTo(once));
        Assert.That(PlayerText.Show(once), Is.EqualTo(once));
        Assert.That(once, Does.Contain("hi").And.Contain("x"));
    }

    [Test]
    public void TheCap_CutsAfterCleaning_NeverInsideAPair()
    {
        var text = new string('a', 59) + "\U0001F600\U0001F600";
        var cut = PlayerText.Clean(text, 60);
        Assert.That(cut.Length, Is.LessThanOrEqualTo(60));
        Assert.That(cut.Length == 0 || !char.IsHighSurrogate(cut[^1]), Is.True);
        Assert.That(PlayerText.Clean(null, 10), Is.EqualTo(""));
    }

    // ---- the board ----

    [Test]
    public void ABoardLine_IsCleanedBeforeItIsStored_AndEveryWayItIsShown()
    {
        var ben = Online("ben");
        var cid = Online("cid");

        rig.Say(ben, "need " + Hostile);

        var line = Service.Board!.Lines.Single();
        AssertPlain(line.Text, "stored");
        rig.Say(cid, "board");
        AssertPlain(string.Join(" | ", Lines(cid)), "list line");
        AssertPlain(rig.Events.Events.Single(e => e.Kind == "board.posted").Text, "event");
        var row = Service.BoardInfo!.Rows(cid).Single();
        AssertPlain(row.f3, "page row");
        AssertPlain(BoardTexts.RowText("ben's colony", "need", Hostile), "window row");
    }

    [Test]
    public void ABoardInAHandEditedFile_IsCleanedOnLoad()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        File.WriteAllText(FilePath, "version = 1\n[[board]]\nid = 1\nkind = 1\nkey = \"ben\"\nname = \"(\\u200B*Color=red)ben\"\n" +
                                    "text = \"(\\u200B*Color=red)steel <b>x</b>\"\ncreated = \"2026-11-18T12:00:00Z\"\n");

        RestartModules();

        var line = Service.Board!.Lines.Single();
        AssertPlain(line.Text, "text on load");
        AssertPlain(line.Name, "name on load");
        Assert.That(line.Text, Does.Contain("steel"));
    }

    // ---- play dates ----

    [Test]
    public void APlayDateNote_IsCleanedBeforeItIsStored_AndEveryWayItIsShown()
    {
        var ben = Online("ben");
        var cid = Online("cid");

        rig.Say(ben, "plan in 2h " + Hostile);

        var plan = Service.Plans!.Open.Single();
        AssertPlain(plan.Note, "stored");
        AssertPlain(rig.Events.Events.Single(e => e.Kind == "plan.created").Text, "event");
        rig.Say(cid, "plan");
        AssertPlain(string.Join(" | ", Lines(cid)), "list line");
        Service.SendPlans(cid);
        AssertPlain(string.Join(" | ", Lines(cid)), "join line");
        AssertPlain(PlanTexts.HourReminder(plan.Note, new[] { "ben" }), "reminder");
    }

    [Test]
    public void APlanTextThatWasNeverCleaned_IsStillPlainWhereItIsDrawn()
    {
        var start = rig.Now.AddHours(2);
        AssertPlain(PlanTexts.JoinLine(rig.Now, start, Hostile, new[] { Hostile }, true), "join");
        AssertPlain(PlanTexts.ListLine(1, rig.Now, start, Hostile, new[] { Hostile }), "list");
        AssertPlain(PlanTexts.StartReminder(Hostile, new[] { Hostile }), "start");
        AssertPlain(PlanTexts.CreatedEvent(Hostile, start, Hostile), "created event");
    }

    [Test]
    public void APlanInAHandEditedFile_IsCleanedOnLoad()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        File.WriteAllText(FilePath, "version = 1\n[[plan]]\nid = 1\nstart = \"2026-11-19T12:00:00Z\"\ncreated = \"2026-11-18T12:00:00Z\"\n" +
                                    "note = \"(\\u200B*Color=red)night <b>x</b>\"\ncreator = \"ben\"\ncreatorName = \"(\\u200B*Color=red)ben\"\n" +
                                    "hour = false\nstarted = false\n");

        RestartModules();

        var plan = Service.Plans!.Open.Single();
        AssertPlain(plan.Note, "note on load");
        AssertPlain(plan.CreatorName, "name on load");
    }

    // ---- knocks ----

    [Test]
    public void AKnockText_IsCleaned_InTheChatLine_TheEventAndTheMail()
    {
        var ben = Online("ben");
        var cid = Online("cid");

        rig.Say(ben, "knock cid " + Hostile);

        AssertPlain(Lines(cid).Last(), "chat line");
        AssertPlain(rig.Events.Events.Single(e => e.Kind == "knock.sent").Text, "event");

        rig.Leave(cid);
        rig.Second();
        rig.Say(ben, "knock cid " + Hostile);
        rig.Second(KnockCommand.PerTargetSeconds);
        rig.Say(ben, "knock cid " + Hostile);
        var mail = NotesModule.For(rig.Server)!.Store.Mails.Select(m => m.Text);
        foreach (var text in mail) AssertPlain(text, "mail");
        Assert.That(mail.Any(), Is.True);
    }

    [Test]
    public void AKnockLineThatWasNeverCleaned_IsStillPlainWhereItIsDrawn()
    {
        AssertPlain(SocialTexts.KnockLine(Hostile, Hostile), "knock line");
        AssertPlain(SocialTexts.KnockEvent(Hostile, Hostile, Hostile), "knock event");
    }

    // ---- distress ----

    [Test]
    public void ADistressLabel_IsPlainWhereItIsDrawn()
    {
        AssertPlain(SocialTexts.DistressLine(Hostile, ColonyReportKind.Raid), "line");
        AssertPlain(SocialTexts.DistressManual(Hostile), "manual line");
        AssertPlain(SocialTexts.DistressEvent(Hostile, ColonyReportKind.Siege), "event");
        AssertPlain(SocialTexts.DistressManualEvent(Hostile), "manual event");
    }

    // ---- the chronicle ----

    [Test]
    public void AChronicleLabel_IsPlainInEveryRenderedLine()
    {
        var week = new ChronicleWeek { EndUtc = rig.Now, Players = 1, Rollbacks = 1 };
        week.Threats[1] = new[] { 2, 0, 0, 0, 0, 0 };
        week.Fallen[1] = 1;
        foreach (var line in ChronicleRules.Render(week, _ => Hostile)) AssertPlain(line, "rendered line");
    }

    [Test]
    public void AChronicleInAHandEditedFile_IsCleanedOnLoad_AndOnThePage()
    {
        SocialModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        File.WriteAllText(FilePath, "version = 1\n[chronicle]\nfired = \"2026-11-15T18:00:00Z\"\n" +
                                    "last = [\"[Chronicle] Under attack: (\\u200B*Color=red)ben <b>x</b> 3 times.\\n[Chronicle] Fallen: (*Color=red)\"]\n");

        RestartModules();

        foreach (var chronicle in Service.Chronicle!.Chronicles) AssertPlain(chronicle.Replace("\n", " "), "chronicle on load");
        Assert.That(Service.Chronicle.Chronicles.Single().Split('\n'), Has.Length.EqualTo(2), "the line break is kept");
        foreach (var row in Service.Chronicle.Rows(Online("ben"))) AssertPlain(row.f0, "page row");
    }
}
