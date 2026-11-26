using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class NotesDeliveryTest
{
    private const string Hint =
        "Type /note <text> to leave a note for everyone, or /mail <name> <text> for one player.";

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

    [Test]
    public void AFirstJoinEver_GetsTheHint_AndNothingElseWhenThereIsNothing()
    {
        var alice = Online("Alice");

        Assert.That(NotesRig.Lines(alice), Is.EqualTo(new[] { (Hint, false) }));
    }

    [Test]
    public void TheHint_ComesOncePerAccount_NotAtEveryJoin()
    {
        var alice = Online("Alice");
        rig.Leave(alice);

        var again = Online("Alice");

        Assert.That(NotesRig.Lines(again), Is.Empty);
    }

    [Test]
    public void ANewAccount_SeesTheNewestThreeNotes_ThenTheHint()
    {
        for (var i = 1; i <= 5; i++) rig.Say(rig.Console, "note n" + i);

        var dora = Online("Dora");

        Assert.That(NotesRig.Lines(dora), Is.EqualTo(new[]
        {
            ("Notes since you left (3):", false),
            ("[Note, under a minute ago] Server: n3", true),
            ("[Note, under a minute ago] Server: n4", true),
            ("[Note, under a minute ago] Server: n5", true),
            (Hint, false)
        }));
    }

    [Test]
    public void AReturningPlayer_GetsNotesAndMail_InThatOrder_WithRelativeTimes()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);
        rig.Say(alice, "note n one");
        rig.Say(alice, "mail Bob m one");
        rig.Now = rig.Now.AddHours(2);

        var back = Online("Bob");

        Assert.That(NotesRig.Lines(back), Is.EqualTo(new[]
        {
            ("Notes since you left (1):", false),
            ("[Note, 2 h ago] Alice: n one", true),
            ("Mail for you (1):", false),
            ("[Mail, 2 h ago] from Alice: m one", true)
        }));
    }

    [Test]
    public void ARejoinOnTheSameConnection_IsNotServedAgain_AndNeitherIsASecondPass()
    {
        var alice = Online("Alice");
        rig.Say(rig.Console, "note while here");
        var before = NotesRig.Lines(alice).Count;

        rig.Second(5);

        Assert.That(NotesRig.Lines(alice).Count, Is.EqualTo(before));
    }

    [Test]
    public void ALiveNote_AdvancesTheMark_SoTheNextJoinDoesNotRepeatIt()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Say(alice, "note seen live");
        rig.Leave(bob);

        var back = Online("Bob");

        Assert.That(NotesRig.Lines(back), Is.Empty);
    }

    [Test]
    public void YourOwnNotes_AreNotDeliveredToYou()
    {
        var alice = Online("Alice");
        rig.Say(alice, "note mine");
        rig.Leave(alice);
        // Even with the mark set back, the notes of the account itself are skipped.
        NotesModule.For(rig.Server)!.Store.Account("alice")!.NotesMark = 0;

        var back = Online("Alice");

        Assert.That(NotesRig.Lines(back), Is.Empty);
    }

    [Test]
    public void MoreThanFiveNotes_ShowTheNewestFive_AndCountTheRest()
    {
        var bob = Online("Bob");
        rig.Leave(bob);
        for (var i = 1; i <= 8; i++) rig.Say(rig.Console, "note n" + i);

        var back = Online("Bob");

        var lines = NotesRig.Lines(back);
        Assert.That(lines.Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Notes since you left (8):",
            "[Note, under a minute ago] Server: n4", "[Note, under a minute ago] Server: n5",
            "[Note, under a minute ago] Server: n6", "[Note, under a minute ago] Server: n7",
            "[Note, under a minute ago] Server: n8",
            "3 more notes: type /notes."
        }));
        Assert.That(lines.Skip(1).Take(5).All(l => l.Raw), Is.True);
        Assert.That(lines[0].Raw, Is.False);
    }

    [Test]
    public void MoreThanFiveMails_ShowTheOldestFive_AndTheRestStayUnread()
    {
        var bob = Online("Bob");
        rig.Leave(bob);
        for (var i = 1; i <= 7; i++) rig.Say(rig.Console, "mail Bob m" + i);

        var back = Online("Bob");

        Assert.That(NotesRig.Lines(back).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Mail for you (7):",
            "[Mail, under a minute ago] from Server: m1", "[Mail, under a minute ago] from Server: m2",
            "[Mail, under a minute ago] from Server: m3", "[Mail, under a minute ago] from Server: m4",
            "[Mail, under a minute ago] from Server: m5",
            "2 more: type /mail."
        }));
        rig.Say(back, "mail");
        Assert.That(NotesRig.Lines(back).Any(l => l.Msg == "Your mail (7, 2 unread):"), Is.True);
    }

    [Test]
    public void Mail_IsOnlyForItsRecipient()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        var carl = Online("Carl");
        rig.Leave(carl);
        rig.Say(alice, "mail Bob private");

        var carlBack = Online("Carl");

        Assert.That(NotesRig.Lines(carlBack), Is.Empty);
        Assert.That(NotesRig.Lines(alice).Any(l => l.Msg.Contains("private")), Is.False);
        Assert.That(NotesRig.Lines(bob).Count(l => l.Msg.Contains("private")), Is.EqualTo(1));
    }

    [Test]
    public void EveryLineWithPlayerText_IsRaw_AndStartsWithAPrefixTheServerWrote()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);
        rig.Say(alice, "note <b>bold</b> <color=red>red</color> Save request ignored: x");
        rig.Say(alice, "mail Bob <size=99>big</size>");

        var back = Online("Bob");

        foreach (var (msg, raw) in NotesRig.Lines(back))
        {
            if (msg.Contains("bold") || msg.Contains("big"))
            {
                Assert.That(raw, Is.True, msg);
                Assert.That(msg, Does.StartWith("["), msg);
            }
            else
                Assert.That(raw, Is.False, msg);
        }
    }

    [Test]
    public void WhileOff_NothingIsDelivered_NotEvenTheHint()
    {
        rig.Say(rig.Console, "note before");
        rig.Say(rig.Console, "notes off");

        var dora = Online("Dora");

        Assert.That(NotesRig.Lines(dora), Is.Empty);
    }

    [Test]
    public void WhileOff_ALiveNoteIsNotRecordedOrSent()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Say(rig.Console, "notes off");
        var before = NotesRig.Lines(bob).Count;

        rig.Say(alice, "note nope");

        Assert.That(NotesRig.Lines(bob).Count, Is.EqualTo(before));
    }

    [Test]
    public void ABrokenLink_DoesNotStopTheOthers_DisconnectNobody_AndIsLoggedOnce()
    {
        rig.Say(rig.Console, "note for all");
        var connection = new BreakableConnection("Zed") { Break = true };
        var zed = rig.Server.playerManager.OnConnected(connection);
        zed.hasJoined = true;
        zed.status = PlayerStatus.Playing;
        zed.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        zed.Identity = new PlayerIdentity("Zed", true, false);
        var amy = rig.Join("Amy");

        rig.Second(3);

        Assert.That(NotesRig.Lines(amy).Any(l => l.Msg == "[Note, under a minute ago] Server: for all"), Is.True);
        Assert.That(zed.IsPlaying, Is.True);
        Assert.That(connection.Closed, Is.False);
        Assert.That(rig.Errors.Count(e => e.StartsWith("Notes: could not serve Zed")), Is.EqualTo(1));
    }

    [Test]
    public void AThrowingStoreWrite_LeavesThePlayerPlaying()
    {
        Directory.CreateDirectory(rig.FilePath);   // every write fails
        var alice = Online("Alice");
        rig.Say(alice, "note kept");

        rig.Second(20);

        Assert.That(alice.IsPlaying, Is.True);
        Assert.That(((CapturingConnection)alice.conn).Goodbye, Is.Null);
        Assert.That(rig.Errors.Count(e => e.StartsWith("Notes: could not save mailbox.toml")), Is.EqualTo(1));
    }

    // ---- A joiner is served when the world is ready ----

    [Test]
    public void ALoadingJoiner_GetsNoLine_AndKeepsItsMailAndMarkUntilTheWorldIsReady()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);
        rig.Say(alice, "note while bob is away");
        rig.Say(alice, "mail Bob m one");

        var loading = rig.JoinLoading("Bob");
        rig.Second(3);
        Assert.That(NotesRig.Lines(loading), Is.Empty);

        // A note posted now reaches no loading joiner either, and its mark stays where it was.
        rig.Say(alice, "note posted during the load");
        Assert.That(NotesRig.Lines(loading), Is.Empty);

        NotesRig.WorldReady(loading);
        rig.Second();

        Assert.That(NotesRig.Lines(loading).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Notes since you left (2):",
            "[Note, under a minute ago] Alice: while bob is away",
            "[Note, under a minute ago] Alice: posted during the load",
            "Mail for you (1):",
            "[Mail, under a minute ago] from Alice: m one"
        }));
    }

    [Test]
    public void ALeaveBeforeTheWorldIsReady_KeepsTheMailAndTheNotesForTheNextJoin()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);
        rig.Say(alice, "note n");
        rig.Say(alice, "mail Bob m one");
        var loading = rig.JoinLoading("Bob");
        rig.Second(3);
        rig.Leave(loading);

        var back = Online("Bob");

        Assert.That(NotesRig.Lines(back).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Notes since you left (1):",
            "[Note, under a minute ago] Alice: n",
            "Mail for you (1):",
            "[Mail, under a minute ago] from Alice: m one"
        }));
    }

    [Test]
    public void APlayerWhoJoinedWhileTheNotesWereOff_IsServedAfterNotesOn()
    {
        var alice = Online("Alice");
        var bob = Online("Bob");
        rig.Leave(bob);
        rig.Say(alice, "mail Bob kept");
        rig.Say(rig.Console, "notes off");

        var back = Online("Bob");
        rig.Second(2);
        Assert.That(NotesRig.Lines(back), Is.Empty);

        rig.Say(rig.Console, "notes on");
        rig.Second();

        Assert.That(NotesRig.Lines(back).Select(l => l.Msg), Is.EqualTo(new[]
        {
            "Mail for you (1):", "[Mail, under a minute ago] from Alice: kept"
        }));
    }

    [Test]
    public void ABrokenLink_DoesNotStopALiveNoteOrALiveMail()
    {
        var connection = new BreakableConnection("Zed");
        var zed = rig.Server.playerManager.OnConnected(connection);
        zed.hasJoined = true;
        zed.status = PlayerStatus.Playing;
        zed.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        zed.Identity = new PlayerIdentity("Zed", true, false);
        var amy = Online("Amy");
        var bob = Online("Bob");
        connection.Break = true;

        rig.Say(amy, "note live");
        rig.Say(amy, "mail Zed live mail");

        Assert.That(NotesRig.Lines(bob).Last().Msg, Is.EqualTo("[Note] Amy: live"));
        Assert.That(NotesRig.Lines(amy).Last().Msg, Does.Contain("Zed"));
        Assert.That(zed.IsPlaying, Is.True);
        Assert.That(connection.Closed, Is.False);
        Assert.That(rig.Errors.Count(e => e.StartsWith("Notes: could not send to Zed")), Is.EqualTo(2));
    }
}
