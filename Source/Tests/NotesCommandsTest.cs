using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class NotesCommandsTest
{
    private const string Discord = "[webhook]\nurl = \"https://example.com/hook\"\nformat = \"discord\"";

    private NotesRig rig = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    private ServerPlayer Online(string name, bool admin = false)
    {
        var player = rig.Join(name, admin);
        rig.Second();
        return player;
    }

    // ---- /note ----

    [Test]
    public void Note_WithoutText_Fails()
    {
        var alice = Online("Alice");

        rig.Say(alice, "note");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Type some text after /note."));
        Assert.That(rig.Server.PlayingPlayers.Count(), Is.EqualTo(1));
    }

    [Test]
    public void Note_FromTheConsole_PostsAsServer_AndFailsOnNoText()
    {
        rig.Say(rig.Console, "note hello all");
        rig.Say(rig.Console, "note");

        Assert.That(rig.Console.Messages, Is.EqualTo(new[]
        {
            "Note left. The others see it when they next join.", "Type some text after /note."
        }));
        Assert.That(rig.Console.Failures, Is.EqualTo(new[] { "Type some text after /note." }));
    }

    [Test]
    public void Note_GoesAtOnceToTheOtherPlayers_AsARawLine_WithAServerPrefix()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");

        rig.Say(alice, "note the ruins to the east are mine");

        Assert.That(NotesRig.Lines(bob).Last(), Is.EqualTo(("[Note] Alice: the ruins to the east are mine", true)));
        Assert.That(NotesRig.Lines(alice).Last(),
            Is.EqualTo(("Note left. The others see it when they next join.", false)));
        Assert.That(NotesRig.Lines(alice).Any(l => l.Msg.Contains("[Note]")), Is.False);
    }

    [Test]
    public void Note_QuotesAreDroppedByTheTokenizer_AndTheTextIsRejoinedWithSingleSpaces()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");

        rig.Say(alice, "note say   \"hi\"   to   it's");

        Assert.That(NotesRig.LastText(bob), Is.EqualTo("[Note] Alice: say hi to it's"));
    }

    [Test]
    public void Note_TextThatIsEmptyAfterCleaning_IsRefused()
    {
        var alice = Online("Alice");

        rig.Say(alice, "note ‮\u0007");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Type some text after /note."));
    }

    [Test]
    public void Note_RaisesNotePosted_WithTheNoteText_AndLogsIt()
    {
        var alice = Online("Alice");

        rig.Say(alice, "note hello");

        var e = rig.Events.Events.Single(x => x.Kind == "note.posted");
        Assert.That(e.Text, Is.EqualTo("Alice left a note: hello"));
        Assert.That(e.Player, Is.EqualTo("Alice"));
    }

    [Test]
    public void Note_FromTheConsole_RaisesNotePostedWithNoPlayer()
    {
        rig.Say(rig.Console, "note hi");

        var e = rig.Events.Events.Single(x => x.Kind == "note.posted");
        Assert.That(e.Text, Is.EqualTo("Server left a note: hi"));
        Assert.That(e.Player, Is.Null);
    }

    [Test]
    public void Note_ReplyNamesDiscord_WhenTheWebhookTakesNotePosted()
    {
        rig.Dispose();
        rig = new NotesRig(Discord);
        rig.Start();
        var alice = Online("Alice");

        rig.Say(alice, "note hello");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo(
            "Note left. The others see it when they next join. It is also posted to the group's Discord."));
    }

    [Test]
    public void Note_ReplyStaysPlain_WhenTheEventListLeavesNotesOut()
    {
        rig.Dispose();
        rig = new NotesRig(Discord + "\nevents = [\"server.*\"]");
        rig.Start();
        var alice = Online("Alice");

        rig.Say(alice, "note hello");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Note left. The others see it when they next join."));
    }

    [Test]
    public void Note_ReplyStaysPlain_WhenThereIsNoWebhook()
    {
        var alice = Online("Alice");

        rig.Say(alice, "note hello");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Note left. The others see it when they next join."));
    }

    [Test]
    public void Note_AuthorsEleventhNote_SaysTheOldestWasRemoved()
    {
        var alice = Online("Alice");
        for (var i = 0; i < 10; i++)
        {
            rig.Say(alice, "note n" + i);
            if (i % 5 == 4) rig.Second(601);
        }

        rig.Say(alice, "note n10");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo(
            "Note left. The others see it when they next join. Your oldest note was removed to make room."));
    }

    // ---- /notes ----

    [Test]
    public void Notes_WithNone_SaysSo()
    {
        var alice = Online("Alice");

        rig.Say(alice, "notes");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("There are no notes."));
    }

    [Test]
    public void Notes_ListsTheNewestTen_OldestFirst_AsRawLines()
    {
        var alice = Online("Alice");
        // The console and Alice alternate, so that no author reaches the cap of ten notes.
        for (var i = 1; i <= 12; i++) rig.Say(i % 2 == 1 ? rig.Console : alice, "note n" + i);
        rig.Now = rig.Now.AddHours(3);
        var bob = Online("Bob");

        rig.Say(bob, "notes");

        var lines = NotesRig.Lines(bob).TakeLast(11).ToList();
        Assert.That(lines[0], Is.EqualTo(("Notes (10 of 12):", false)));
        Assert.That(lines[1], Is.EqualTo(("#3, 3 h ago, Server: n3", true)));
        Assert.That(lines[10], Is.EqualTo(("#12, 3 h ago, Alice: n12", true)));
    }

    [Test]
    public void Notes_HeaderCountsAllWhenFewerThanTen()
    {
        var alice = Online("Alice");
        rig.Say(rig.Console, "note one");
        rig.Say(rig.Console, "note two");

        rig.Say(alice, "notes");

        Assert.That(NotesRig.Lines(alice).TakeLast(3).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Notes (2):", "#1, under a minute ago, Server: one", "#2, under a minute ago, Server: two"
        }));
    }

    [Test]
    public void NotesRemove_ByTheAuthor_ByAnAdmin_AndTheConsole()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        var dylan = Online("Dylan", admin: true);
        rig.Say(alice, "note one");
        rig.Say(alice, "note two");
        rig.Say(alice, "note three");

        rig.Say(bob, "notes remove 1");
        Assert.That(NotesRig.LastText(bob), Is.EqualTo("Only the author or an admin can remove note 1."));

        rig.Say(alice, "notes remove 1");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Note 1 removed."));

        rig.Say(dylan, "notes remove 2");
        Assert.That(NotesRig.LastText(dylan), Is.EqualTo("Note 2 removed."));

        rig.Say(rig.Console, "notes remove 3");
        Assert.That(rig.Console.Messages.Last(), Is.EqualTo("Note 3 removed."));

        rig.Say(alice, "notes remove 3");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("There is no note 3."));
    }

    [TestCase("notes remove")]
    [TestCase("notes remove x")]
    [TestCase("notes remove 1 2")]
    [TestCase("notes sideways")]
    [TestCase("notes clear now")]
    public void Notes_WithBadArguments_ShowsTheUsage(string line)
    {
        var alice = Online("Alice", admin: true);

        rig.Say(alice, line);

        Assert.That(NotesRig.LastText(alice),
            Is.EqualTo("Usage: /notes | /notes remove <n> | /notes clear | /notes on | /notes off"));
    }

    [Test]
    public void NotesClear_NeedsAnAdmin_AndCountsTheNotes()
    {
        var alice = Online("Alice");
        var dylan = Online("Dylan", admin: true);
        rig.Say(rig.Console, "note a");
        rig.Say(rig.Console, "note b");
        rig.Say(rig.Console, "note c");

        rig.Say(alice, "notes clear");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Only an admin can do that."));

        rig.Say(dylan, "notes clear");
        Assert.That(NotesRig.LastText(dylan), Is.EqualTo("All 3 notes removed."));
        rig.Say(dylan, "notes clear");
        Assert.That(NotesRig.LastText(dylan), Is.EqualTo("There are no notes to remove."));
    }

    [Test]
    public void NotesOff_NeedsAnAdmin_StopsEverything_AndNotesOnTurnsItBack()
    {
        var alice = Online("Alice");
        var dylan = Online("Dylan", admin: true);

        rig.Say(alice, "notes off");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Only an admin can do that."));

        rig.Say(dylan, "notes off");
        Assert.That(NotesRig.LastText(dylan), Is.EqualTo(
            "Notes and mail are off. Nothing is delivered until an admin types /notes on."));

        const string off = "Notes and mail are off on this server.";
        foreach (var line in new[] { "note x", "notes", "mail", "mail Alice x", "notes remove 1", "notes clear" })
        {
            rig.Say(alice, line);
            Assert.That(NotesRig.LastText(alice), Is.EqualTo(off), line);
        }

        rig.Say(alice, "notes on");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Only an admin can do that."));

        rig.Say(dylan, "notes on");
        Assert.That(NotesRig.LastText(dylan), Is.EqualTo("Notes and mail are on."));
        rig.Say(alice, "note back again");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Note left. The others see it when they next join."));
    }

    [Test]
    public void TheSwitch_SurvivesARestart_AndNothingIsRecordedWhileOff()
    {
        rig.Say(rig.Console, "note before");
        // The file is current after this stop, so the switch is the only change before the restart.
        NotesModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        rig.Say(rig.Console, "notes off");
        rig.Say(rig.Console, "note while off");

        rig.Restart();
        var alice = Online("Alice");
        rig.Say(alice, "note after restart");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Notes and mail are off on this server."));
        rig.Say(rig.Console, "notes on");
        rig.Say(alice, "notes");
        Assert.That(NotesRig.Lines(alice).TakeLast(2).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Notes (1):", "#1, under a minute ago, Server: before"
        }));
    }

    // ---- /mail ----

    [Test]
    public void Mail_WithoutNameOrText_ShowsTheUsage()
    {
        var alice = Online("Alice");

        rig.Say(alice, "mail Bob");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Type a name and some text: /mail <name> <text>."));
    }

    [Test]
    public void Mail_ToAnUnknownName_IsRefused()
    {
        var alice = Online("Alice");

        rig.Say(alice, "mail Zed hello");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("No player named Zed on this server."));
    }

    [Test]
    public void Mail_ToAnAccountServedBefore_IsKept_AndNamesTheShownName()
    {
        var bob = Online("Bob");
        rig.Leave(bob);
        var alice = Online("Alice");

        rig.Say(alice, "mail bob hello bob");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Mail kept for Bob. Bob reads it at the next join."));
        Assert.That(rig.Events.Events.Single(e => e.Kind == "mail.sent").Text, Is.EqualTo("Alice left mail for Bob."));
    }

    [Test]
    public void Mail_ToAnOnlinePlayer_GoesAtOnce_AsARawLine_AndIsMarkedRead()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");

        rig.Say(alice, "mail Bob the steel is in the shed");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Mail sent to Bob, who is online now."));
        Assert.That(NotesRig.Lines(bob).Last(), Is.EqualTo(("[Mail] from Alice: the steel is in the shed", true)));
        Assert.That(NotesRig.Lines(alice).Any(l => l.Msg.Contains("the steel")), Is.False);
        rig.Say(bob, "mail");
        Assert.That(NotesRig.Lines(bob).Any(l => l.Msg == "Your mail (1, 0 unread):"), Is.True);
    }

    [Test]
    public void Mail_ToYourself_IsAllowed()
    {
        var alice = Online("Alice");

        rig.Say(alice, "mail Alice remember the seeds");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Mail sent to Alice, who is online now."));
        Assert.That(NotesRig.Lines(alice).Any(l => l.Msg == "[Mail] from Alice: remember the seeds"), Is.True);
    }

    [Test]
    public void Mail_Past30Unread_IsRefused_UntilTheRecipientReadsSome()
    {
        var bob = Online("Bob");
        rig.Leave(bob);
        for (var i = 0; i < 30; i++) rig.Say(rig.Console, "mail Bob m" + i);

        rig.Say(rig.Console, "mail Bob one more");

        Assert.That(rig.Console.Messages.Last(),
            Is.EqualTo("Bob has 30 unread mails. Try again after Bob has read them."));
        Assert.That(rig.Console.Failures, Has.Count.EqualTo(1));
    }

    [Test]
    public void MailAndNotes_AreLimitedToSixPostsInTenMinutes_ForAPlayer_NotTheConsole()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        for (var i = 0; i < 3; i++) rig.Say(alice, "note n" + i);
        for (var i = 0; i < 3; i++) rig.Say(alice, "mail Bob m" + i);

        rig.Say(alice, "note one too many");
        Assert.That(NotesRig.LastText(alice),
            Is.EqualTo("You left 6 notes and mails in the last 10 minutes. Try again in a few minutes."));

        rig.Say(alice, "mail Bob one too many");
        Assert.That(NotesRig.LastText(alice),
            Is.EqualTo("You left 6 notes and mails in the last 10 minutes. Try again in a few minutes."));

        rig.Say(bob, "note bob is fine");
        Assert.That(NotesRig.LastText(bob), Does.StartWith("Note left."));

        for (var i = 0; i < 8; i++) rig.Say(rig.Console, "note console " + i);
        Assert.That(rig.Console.Failures, Is.Empty);

        rig.Second(601);
        rig.Say(alice, "note a new window");
        Assert.That(NotesRig.LastText(alice), Does.StartWith("Note left."));
    }

    [Test]
    public void MailList_ShowsUnreadFirst_MarksThemRead_AndSaysWhenEmpty()
    {
        var bob = Online("Bob");
        rig.Say(bob, "mail");
        Assert.That(NotesRig.LastText(bob),
            Is.EqualTo("You have no mail. The server owner can read stored mail."));
        rig.Leave(bob);
        rig.Say(rig.Console, "mail Bob first");
        rig.Say(rig.Console, "mail Bob second");
        var bob2 = Online("Bob");
        rig.Say(rig.Console, "mail Bob third");
        rig.Leave(bob2);
        rig.Say(rig.Console, "mail Bob fourth");
        var bob3 = rig.Join("Bob");
        rig.Say(bob3, "mail");

        var lines = NotesRig.Lines(bob3).ToList();
        var header = lines.FindIndex(l => l.Msg.StartsWith("Your mail"));
        Assert.That(header, Is.GreaterThanOrEqualTo(0));
        Assert.That(lines[header].Msg, Is.EqualTo("Your mail (4, 1 unread):"));
        Assert.That(lines[header + 1].Msg, Is.EqualTo("[Mail, under a minute ago] from Server: fourth"));
        Assert.That(lines[header + 1].Raw, Is.True);
        Assert.That(lines[header + 2].Msg, Is.EqualTo("[Mail, under a minute ago] from Server: third"));

        rig.Say(bob3, "mail");
        Assert.That(NotesRig.Lines(bob3).Any(l => l.Msg == "Your mail (4, 0 unread):"), Is.True);
    }

    [Test]
    public void Mail_FromTheConsole_AppearsFromServer()
    {
        var bob = Online("Bob");

        rig.Say(rig.Console, "mail Bob restart at five");

        Assert.That(NotesRig.Lines(bob).Last(), Is.EqualTo(("[Mail] from Server: restart at five", true)));
    }

    [Test]
    public void Mail_ListedFromTheConsole_IsRefused()
    {
        rig.Say(rig.Console, "mail");

        Assert.That(rig.Console.Messages.Last(), Is.EqualTo("The console has no mailbox. Use /mail <name> <text>."));
    }

    [Test]
    public void MailText_NeverReachesTheLogTheEventsOrTheStatus()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);

        rig.Say(alice, "mail Bob SECRETMAILTEXT");
        rig.Say(alice, "mail Alice SECRETMAILTEXT");

        Assert.That(rig.Info.Concat(rig.Errors), Has.None.Contain("SECRETMAILTEXT"));
        Assert.That(rig.Events.Events.Select(e => e.Text), Has.None.Contain("SECRETMAILTEXT"));
        Assert.That(rig.Events.Events.SelectMany(e => e.Data.Values), Has.None.Contain("SECRETMAILTEXT"));
        Assert.That(rig.Events.Events.Count(e => e.Kind == "mail.sent"), Is.EqualTo(2));
    }

    // ---- accounts ----

    [Test]
    public void Mail_WithAccountsOn_GoesToListedUnbannedAccounts_EvenBeforeTheyJoined()
    {
        rig.Dispose();
        rig = new NotesRig("[identity]\naccounts = true");
        rig.Start();
        File.WriteAllText(Path.Combine(rig.Dir.Path, "players.toml"), AccountFile.Serialize(
        [
            new Account("alice", "Alice", Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
            new Account("mallory", "Mallory", Banned: true, BanReason: "griefing", Created: "2026-11-01"),
        ]));
        var registry = new AccountRegistry(rig.Server, rig.Dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        rig.Server.accounts = registry;
        var alice = Online("Alice");

        rig.Say(alice, "mail bob welcome");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("Mail kept for Bob. Bob reads it at the next join."));

        rig.Say(alice, "mail mallory welcome");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("No player named mallory on this server."));

        rig.Say(alice, "mail zed welcome");
        Assert.That(NotesRig.LastText(alice), Is.EqualTo("No player named zed on this server."));
    }

    // ---- who is told ----

    [Test]
    public void AnAdminsNote_RaisesNoCommandRunEvent_ButClearAndTheSwitchDo()
    {
        var dylan = Online("Dylan", admin: true);

        rig.Say(dylan, "note hello");
        rig.Say(dylan, "notes");
        rig.Say(dylan, "mail Dylan hi");
        rig.Say(dylan, "mail");
        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));

        rig.Say(dylan, "notes clear");
        rig.Say(dylan, "notes off");
        Assert.That(rig.Events.Kinds.Count(k => k == "command.run"), Is.EqualTo(2));
    }

    [Test]
    public void AHostedServer_RegistersNoCommand()
    {
        var hosted = TestServers.Hosted("host");

        NotesModule.AfterLoad(new ServerHost(hosted, rig.Dir.Path, []));

        foreach (var name in new[] { "note", "notes", "mail" })
            Assert.That(hosted.chatCmdManager.TryGetCommandInfo(name, out _), Is.False, name);
    }

    [Test]
    public void ACommandAlreadyTaken_IsLeftInPlace_AndLogged()
    {
        rig.Dispose();
        rig = new NotesRig();
        rig.Server = TestServers.Standalone(rig.Dir.Path);
        rig.Server.UtcNow = () => rig.Now;
        rig.Server.RegisterChatCommand(new[] { "mail" }, new TakenCommand());

        NotesModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(rig.Errors,
            Has.Some.Contain("Command mail is already registered; the notes module left it in place."));
        Assert.That(rig.Server.chatCmdManager.TryGetCommandInfo("note", out _), Is.True);
    }

    private sealed class TakenCommand : Multiplayer.Common.ChatCommands.ChatCommand
    {
        public override void Execute(Multiplayer.Common.ChatCommands.ChatCommandContext context) { }
    }

    [Test]
    public void Stopped_WritesTheFinalState_ToTheDataDirectoryRoot()
    {
        rig.Say(rig.Console, "note keep this");
        Assert.That(File.Exists(rig.FilePath), Is.False);

        NotesModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(File.Exists(rig.FilePath), Is.True);
        Assert.That(File.ReadAllText(rig.FilePath), Does.Contain("keep this"));
        Assert.That(Directory.Exists(Path.Combine(rig.Dir.Path, "Saved")), Is.False);
    }

    [Test]
    public void ARollbackAndASeed_LeaveMailboxToml_Alone()
    {
        rig.Say(rig.Console, "note keep this");
        NotesModule.Stopped(new ServerHost(rig.Server, rig.Dir.Path, []));
        var before = File.ReadAllBytes(rig.FilePath);

        var zipPath = Path.Combine(rig.Dir.Path, "seed.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("world/000_save").Open());
            writer.Write("world");
        }

        new StandalonePersistence(rig.Dir.Path).SeedFromSaveZip(zipPath);
        var history = Generations.History(rig.Server, rig.Dir.Path);
        history.WriteWorldFiles([]);
        history.WriteRestoredFiles([]);

        Assert.That(File.ReadAllBytes(rig.FilePath), Is.EqualTo(before));
    }

    [Test]
    public void ARestart_KeepsTheNotes()
    {
        rig.Say(rig.Console, "note survives");
        rig.Restart();
        var alice = Online("Alice");

        rig.Say(alice, "notes");

        Assert.That(NotesRig.LastText(alice), Is.EqualTo("#1, under a minute ago, Server: survives"));
    }
}
