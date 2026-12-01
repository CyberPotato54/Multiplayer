using Multiplayer.Common;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class SeenCommandTest
{
    private NotesRig rig = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    /// <summary>A join as the game does it: the event, then the delivery pass that serves the player.</summary>
    private ServerPlayer Online(string name, bool admin = false)
    {
        var player = rig.Join(name, admin);
        rig.Server.events.Raise("player.joined", $"{name} joined.", name);
        rig.Second();
        return player;
    }

    private static IReadOnlyList<(string Msg, bool Raw)> Said(NotesRig rig, ServerPlayer player, string line)
    {
        var before = NotesRig.Lines(player).Count;
        rig.Say(player, line);
        return NotesRig.Lines(player).Skip(before).ToList();
    }

    private JournalStore Journal => NotesModule.For(rig.Server)!.Journal;

    [Test]
    public void Seen_ListsOnlineFirst_ThenByLastSeen()
    {
        var ben = Online("Ben");
        rig.Leave(ben);
        rig.Second(60);
        var cid = Online("Cid");
        rig.Leave(cid);
        rig.Second(60);
        var alice = Online("Alice");

        var lines = Said(rig, alice, "seen");

        Assert.That(lines.Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Seen (3 accounts):",
            "- Alice: online now",
            "- Cid: 1 min ago (2026-11-18 12:01 UTC)",
            "- Ben: 2 min ago (2026-11-18 12:00 UTC)"
        }));
    }

    [Test]
    public void Seen_Row_ForAnOfflineAccount_HasRelativeAndAbsoluteTime()
    {
        var ben = Online("Ben");
        rig.Leave(ben);
        rig.Now = rig.Now.AddDays(3);
        var alice = Online("Alice");

        var lines = Said(rig, alice, "seen");

        Assert.That(lines[2].Msg, Is.EqualTo("- Ben: 3 days ago (2026-11-18 12:00 UTC)"));
    }

    [Test]
    public void Seen_ShowsAtMostTwentyRows_AndSaysHowManyMore()
    {
        for (var i = 1; i <= 24; i++)
        {
            var p = Online("P" + i.ToString("00"));
            rig.Leave(p);
        }

        var viewer = Online("Zed");
        var lines = Said(rig, viewer, "seen");

        Assert.That(lines[0].Msg, Is.EqualTo("Seen (25 accounts):"));
        Assert.That(lines, Has.Count.EqualTo(22));
        Assert.That(lines[1].Msg, Is.EqualTo("- Zed: online now"));
        Assert.That(lines[^1].Msg, Is.EqualTo("5 more not shown."));
    }

    [Test]
    public void Seen_WithNotesOff_SaysOff()
    {
        var dylan = Online("Dylan", admin: true);
        rig.Say(dylan, "notes off");

        rig.Say(dylan, "seen");

        Assert.That(NotesRig.LastText(dylan), Is.EqualTo(MailTexts.Off));
    }

    [Test]
    public void Seen_WithNoAccounts_SaysNobodyJoined()
    {
        rig.Say(rig.Console, "seen");

        Assert.That(rig.Console.Messages, Is.EqualTo(new[] { "Nobody has joined yet." }));
    }

    [Test]
    public void Seen_IsForEveryone_AndRaisesNoRunEvent()
    {
        var alice = Online("Alice");

        var lines = Said(rig, alice, "seen");

        Assert.That(lines, Is.Not.Empty);
        Assert.That(lines[0].Msg, Is.EqualTo("Seen (1 account):"));
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void Seen_NamesGoOutRaw()
    {
        var ben = Online("Ben");
        rig.Leave(ben);
        var alice = Online("Alice");

        var lines = Said(rig, alice, "seen");

        Assert.That(lines.Select(l => l.Raw), Is.EqualTo(new[] { false, true, true }));
    }

    [Test]
    public void Seen_ANameWithALineBreak_CannotForgeARow()
    {
        var mal = Online("Mal\n- Boss: online now\u2028x");
        rig.Leave(mal);
        var alice = Online("Alice");

        var lines = Said(rig, alice, "seen");

        Assert.That(lines, Has.Count.EqualTo(3));
        Assert.That(lines.Select(l => l.Msg), Has.All.Not.Contain("\n").And.Not.Contain("\u2028"));
    }

    [Test]
    public void ALeave_SetsTheLastSeenToTheLeaveTime()
    {
        var ben = Online("Ben");
        var joinTime = rig.Now;
        rig.Now = rig.Now.AddHours(3);

        rig.Leave(ben);

        Assert.That(rig.Server.playerManager.Players.Contains(ben), Is.False);
        var seen = NotesModule.For(rig.Server)!.Store.Accounts.Single().LastSeenUtc;
        Assert.That(seen, Is.EqualTo(joinTime.AddHours(3)));
        Assert.That(seen, Is.Not.EqualTo(joinTime));
    }

    [Test]
    public void AReturningPlayer_GetsTheWelcomeLines_AfterTheNotesAndMail()
    {
        rig.Server.events.Raise("server.started", "", data: new Dictionary<string, string> { ["build"] = "0.1.1+a" });
        var alice = Online("Alice");
        rig.Leave(alice);
        rig.Second();
        var bob = Online("Bob");
        rig.Say(bob, "note hi all");
        rig.Say(bob, "mail Alice yo");
        var posted = rig.Now;
        rig.Leave(bob);
        rig.Second();

        rig.Restart();
        rig.Server.events.Raise("server.started", "", data: new Dictionary<string, string> { ["build"] = "0.1.2+b" });
        rig.Server.events.Raise("rollback.applied", "");
        rig.Now = posted.AddDays(2);
        var back = Online("Alice");

        Assert.That(NotesRig.Lines(back), Is.EqualTo(new[]
        {
            ("Notes since you left (1):", false),
            ("[Note, 2 days ago] Bob: hi all", true),
            ("Mail for you (1):", false),
            ("[Mail, 2 days ago] from Bob: yo", true),
            ("[Back] Last visit 2 days ago.", false),
            ("[Back] Played since: Bob.", true),
            ("[Back] Since then: the server moved to build 0.1.2+b; the world was rolled back once.", false)
        }));
    }

    [Test]
    public void AReturningPlayer_WithNothingNew_GetsNoWelcomeLines()
    {
        var alice = Online("Alice");
        rig.Leave(alice);
        rig.Now = rig.Now.AddDays(2);

        var back = Online("Alice");

        Assert.That(NotesRig.Lines(back), Is.Empty);
    }

    [Test]
    public void AReconnectWithinTenMinutes_GetsNoWelcomeLines()
    {
        var alice = Online("Alice");
        rig.Leave(alice);
        Online("Ben");
        rig.Server.events.Raise("rollback.applied", "");
        rig.Now = rig.Now.AddMinutes(5);

        var back = Online("Alice");

        Assert.That(NotesRig.Lines(back), Is.Empty);
    }

    [Test]
    public void ANewAccount_GetsNoWelcomeLines_EvenWithJournalEntries()
    {
        Online("Ben");
        rig.Server.events.Raise("rollback.applied", "");
        rig.Now = rig.Now.AddDays(1);

        var dora = Online("Dora");

        Assert.That(NotesRig.Lines(dora).Select(l => l.Msg), Is.EqualTo(new[] { MailTexts.Hint }));
    }

    [Test]
    public void ARollbackRequest_IsNotRecorded_OnlyAnAppliedRollbackIs()
    {
        rig.Server.events.Raise("rollback.requested", "");
        Assert.That(Journal.Entries, Is.Empty);

        rig.Server.events.Raise("rollback.applied", "");

        Assert.That(Journal.Entries.Select(e => e.Kind), Is.EqualTo(new[] { "rollback" }));
    }

    [Test]
    public void ABuildWithMarkup_IsCleanedWhenStored_AndCannotChangeTheLine()
    {
        var alice = Online("Alice");
        rig.Leave(alice);
        rig.Server.events.Raise("server.started", "", data: new Dictionary<string, string> { ["build"] = "0.1.1+a" });
        rig.Second();
        rig.Server.events.Raise("server.started", "",
            data: new Dictionary<string, string> { ["build"] = "<b>{1}</b>\n[Back] x" });
        rig.Now = rig.Now.AddHours(1);

        var back = Online("Alice");

        var line = NotesRig.Lines(back).Select(l => l.Msg).Single(m => m.StartsWith("[Back] Since then"));
        Assert.That(line, Is.EqualTo("[Back] Since then: the server moved to build b1/b[Back] x."));
        Assert.That(Journal.Entries.Select(e => e.Text), Has.None.Matches<string>(t => t.IndexOfAny(['<', '>', '{', '}', '\n']) >= 0));
    }

    [Test]
    public void ADigestThatThrows_StillGivesTheHint_AndTheJoinCompletes()
    {
        NotesModule.For(rig.Server)!.Digest = (_, _, _, _) => throw new InvalidOperationException("boom");
        var alice = Online("Alice");
        Assert.That(NotesRig.Lines(alice).Select(l => l.Msg), Is.EqualTo(new[] { MailTexts.Hint }));
        rig.Leave(alice);
        rig.Server.events.Raise("rollback.applied", "");
        rig.Now = rig.Now.AddHours(1);
        rig.Errors.Clear();

        var back = Online("Alice");

        Assert.That(NotesRig.Lines(back), Is.Empty);
        Assert.That(rig.Errors, Is.EqualTo(new[] { "Notes: could not build the welcome lines: InvalidOperationException." }));
        Assert.That(rig.Server.playerManager.Players.Contains(back), Is.True);
    }

    [Test]
    public void SeenHeader_IsSingularForOneAccount()
    {
        Assert.That(MailTexts.SeenHeader(1), Is.EqualTo("Seen (1 account):"));
        Assert.That(MailTexts.SeenHeader(2), Is.EqualTo("Seen (2 accounts):"));
    }

    [Test]
    public void TheJournal_SurvivesARestart()
    {
        Online("Alice");
        rig.Server.events.Raise("mods.pinned", "");

        rig.Restart();

        Assert.That(Journal.Entries.Select(e => e.Kind), Is.EqualTo(new[] { "joined", "mods" }));
        Assert.That(Journal.Entries[0].Name, Is.EqualTo("Alice"));
        Assert.That(File.Exists(rig.Dir.File(JournalStore.FileName)), Is.True);
    }

    [Test]
    public void TheJournal_IsStillRecorded_WhileNotesAreOff()
    {
        var dylan = Online("Dylan", admin: true);
        rig.Say(dylan, "notes off");

        rig.Server.events.Raise("player.joined", "", "Ben");
        rig.Server.events.Raise("rollback.applied", "");

        Assert.That(Journal.Entries.Select(e => e.Kind), Is.EqualTo(new[] { "joined", "joined", "rollback" }));
    }

    [Test]
    public void ADamagedJournal_DoesNotStopTheServerOrAJoin()
    {
        File.WriteAllText(rig.Dir.File(JournalStore.FileName), "not toml [");

        rig.Restart();
        var alice = Online("Alice");

        Assert.That(rig.Errors, Has.Count.EqualTo(1));
        Assert.That(NotesRig.Lines(alice).Select(l => l.Msg), Is.EqualTo(new[] { MailTexts.Hint }));
        Assert.That(File.Exists(rig.Dir.File(JournalStore.FileName + ".bad")), Is.True);
    }

    [Test]
    public void AV011DataFolder_HasNoJournal_AndJoinsAsBefore()
    {
        Assert.That(File.Exists(rig.Dir.File(JournalStore.FileName)), Is.False);

        var alice = Online("Alice");

        Assert.That(NotesRig.Lines(alice).Select(l => l.Msg), Is.EqualTo(new[] { MailTexts.Hint }));
        Assert.That(rig.Errors, Is.Empty);
    }
}
