using Multiplayer.Common;
using Multiplayer.Server.Notes;

namespace Tests;

[TestFixture]
public class MailboxStoreTest
{
    private TempDataDir dir = null!;
    private DateTime now;
    private List<string> info = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        dir.Dispose();
    }

    private MailboxStore NewStore()
    {
        var store = new MailboxStore(dir.File(MailboxStore.FileName), () => now);
        store.Load();
        return store;
    }

    private MailboxStore Reopen(MailboxStore store)
    {
        store.Flush();
        return NewStore();
    }

    [Test]
    public void AMissingFile_IsAnEmptyStore_AndEnabled()
    {
        var store = NewStore();

        Assert.That(store.Notes, Is.Empty);
        Assert.That(store.Mails, Is.Empty);
        Assert.That(store.Enabled, Is.True);
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void AddNote_KeepsTheCleanedText_AndGivesGrowingIds()
    {
        var store = NewStore();

        var a = store.AddNote("alice", "Alice", "hello\u0007 there‮", out _)!;
        var b = store.AddNote("bob", "Bob", "second", out _)!;

        Assert.That(a.Text, Is.EqualTo("hello there"));
        Assert.That(b.Id, Is.GreaterThan(a.Id));
        Assert.That(a.Utc, Is.EqualTo(now));
        Assert.That(store.Notes.Select(n => n.Id), Is.EqualTo(new[] { a.Id, b.Id }));
    }

    [Test]
    public void AddNote_CutsAt200Characters()
    {
        var store = NewStore();

        var note = store.AddNote("alice", "Alice", new string('x', 500), out _)!;

        Assert.That(note.Text, Has.Length.EqualTo(MailboxStore.MaxNoteLength));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("\u0007‮")]
    public void AddNote_RefusesTextThatIsEmptyAfterCleaning(string text)
    {
        var store = NewStore();

        Assert.That(store.AddNote("alice", "Alice", text, out _), Is.Null);
        Assert.That(store.Notes, Is.Empty);
    }

    [Test]
    public void TheEleventhNoteOfOneAuthor_DropsThatAuthorsOldest()
    {
        var store = NewStore();
        var first = store.AddNote("alice", "Alice", "n0", out var dropped0)!;
        Assert.That(dropped0, Is.False);
        for (var i = 1; i < MailboxStore.MaxNotesPerAuthor; i++) store.AddNote("alice", "Alice", "n" + i, out _);
        store.AddNote("bob", "Bob", "bobs", out _);

        var eleventh = store.AddNote("alice", "Alice", "n10", out var dropped)!;

        Assert.That(dropped, Is.True);
        Assert.That(store.FindNote(first.Id), Is.Null);
        Assert.That(store.Notes.Count(n => n.AuthorKey == "alice"), Is.EqualTo(MailboxStore.MaxNotesPerAuthor));
        Assert.That(store.Notes.Last().Id, Is.EqualTo(eleventh.Id));
        Assert.That(store.Notes.Count(n => n.AuthorKey == "bob"), Is.EqualTo(1));
    }

    [Test]
    public void FiftyNotesInAll_TheOldestGoesFirst()
    {
        var store = NewStore();
        var firstId = 0L;
        for (var i = 0; i < MailboxStore.MaxNotes + 3; i++)
        {
            var n = store.AddNote("author" + i, "Author" + i, "text " + i, out _)!;
            if (i == 0) firstId = n.Id;
        }

        Assert.That(store.Notes, Has.Count.EqualTo(MailboxStore.MaxNotes));
        Assert.That(store.FindNote(firstId), Is.Null);
        Assert.That(store.Notes.Last().Text, Is.EqualTo("text " + (MailboxStore.MaxNotes + 2)));
    }

    [Test]
    public void NotesExpireAfter30Days()
    {
        var store = NewStore();
        store.AddNote("alice", "Alice", "old", out _);
        now = now.AddDays(MailboxStore.NoteDays).AddMinutes(1);

        var fresh = store.AddNote("bob", "Bob", "new", out _)!;

        Assert.That(store.Notes.Select(n => n.Id), Is.EqualTo(new[] { fresh.Id }));
    }

    [Test]
    public void RemoveNote_AndClearNotes()
    {
        var store = NewStore();
        var a = store.AddNote("alice", "Alice", "a", out _)!;
        store.AddNote("bob", "Bob", "b", out _);
        store.AddNote("carl", "Carl", "c", out _);

        Assert.That(store.RemoveNote(a.Id), Is.True);
        Assert.That(store.RemoveNote(a.Id), Is.False);
        Assert.That(store.ClearNotes(), Is.EqualTo(2));
        Assert.That(store.Notes, Is.Empty);
    }

    [Test]
    public void AddMail_CountsUnreadPerRecipient_AndMarkReadFreesRoom()
    {
        var store = NewStore();
        MailItem? last = null;
        for (var i = 0; i < MailboxStore.MaxUnreadPerRecipient; i++)
            last = store.AddMail("alice", "Alice", "bob", "m" + i);

        Assert.That(store.UnreadFor("bob"), Is.EqualTo(MailboxStore.MaxUnreadPerRecipient));
        Assert.That(store.UnreadFor("carl"), Is.EqualTo(0));

        store.MarkRead(last!);

        Assert.That(store.UnreadFor("bob"), Is.EqualTo(MailboxStore.MaxUnreadPerRecipient - 1));
        Assert.That(last!.ReadUtc, Is.EqualTo(now));
    }

    [Test]
    public void Mail_200InAll_TheOldestReadMailGoesFirst()
    {
        var store = NewStore();
        var readOne = store.AddMail("alice", "Alice", "ann", "read one")!;
        store.MarkRead(readOne);
        for (var i = 0; i < MailboxStore.MaxMail - 1; i++)
            store.AddMail("alice", "Alice", "to" + (i % 20), "m" + i);

        Assert.That(store.Mails, Has.Count.EqualTo(MailboxStore.MaxMail));

        store.AddMail("alice", "Alice", "ann", "overflow");

        Assert.That(store.Mails, Has.Count.EqualTo(MailboxStore.MaxMail));
        Assert.That(store.Mails.Any(m => m.Id == readOne.Id), Is.False);
        Assert.That(store.Mails.Any(m => m.Text == "overflow"), Is.True);
    }

    [Test]
    public void Mail_ReadIsKept7Days_UnreadIsKept30Days()
    {
        var store = NewStore();
        var read = store.AddMail("alice", "Alice", "bob", "read")!;
        store.MarkRead(read);
        var unread = store.AddMail("alice", "Alice", "bob", "unread")!;

        now = now.AddDays(MailboxStore.ReadMailDays).AddMinutes(1);
        store.AddMail("alice", "Alice", "carl", "poke");
        Assert.That(store.Mails.Any(m => m.Id == read.Id), Is.False);
        Assert.That(store.Mails.Any(m => m.Id == unread.Id), Is.True);

        now = now.AddDays(MailboxStore.UnreadMailDays);
        store.AddMail("alice", "Alice", "carl", "poke again");
        Assert.That(store.Mails.Any(m => m.Id == unread.Id), Is.False);
    }

    [Test]
    public void Touch_CreatesAnAccount_AndTheNewestThreeNotesStayAboveItsMark()
    {
        var store = NewStore();
        var ids = Enumerable.Range(0, 6).Select(i => store.AddNote("a" + i, "A" + i, "n" + i, out _)!.Id).ToList();

        var account = store.Touch("dora", "Dora", out var isNew);

        Assert.That(isNew, Is.True);
        Assert.That(account.NotesMark, Is.EqualTo(ids[2]));
        Assert.That(account.FirstSeenUtc, Is.EqualTo(now));
        Assert.That(store.Touch("dora", "Dora", out var again), Is.SameAs(account));
        Assert.That(again, Is.False);
    }

    [Test]
    public void Touch_WithFewNotes_StartsTheMarkAtZero()
    {
        var store = NewStore();
        store.AddNote("a", "A", "n", out _);

        Assert.That(store.Touch("dora", "Dora", out _).NotesMark, Is.EqualTo(0));
    }

    [Test]
    public void Touch_UpdatesTheShownName_AndLastSeen()
    {
        var store = NewStore();
        store.Touch("dora", "dora", out _);
        now = now.AddHours(1);

        var account = store.Touch("dora", "Dora", out _);

        Assert.That(account.Name, Is.EqualTo("Dora"));
        Assert.That(account.LastSeenUtc, Is.EqualTo(now));
    }

    [Test]
    public void Accounts_AreBoundedAt256_TheOneSeenLongestAgoGoesFirst()
    {
        var store = NewStore();
        for (var i = 0; i < MailboxStore.MaxAccounts; i++)
        {
            store.Touch("k" + i, "K" + i, out _);
            now = now.AddSeconds(1);
        }

        store.Touch("k0", "K0", out _);
        now = now.AddSeconds(1);
        store.Touch("newcomer", "Newcomer", out _);

        Assert.That(store.Accounts, Has.Count.EqualTo(MailboxStore.MaxAccounts));
        Assert.That(store.Account("k0"), Is.Not.Null);
        Assert.That(store.Account("k1"), Is.Null);
        Assert.That(store.Account("newcomer"), Is.Not.Null);
    }

    [Test]
    public void ARoundTrip_KeepsEverything()
    {
        var store = NewStore();
        store.AddNote("alice", "Alice", "a note", out _);
        var mail = store.AddMail("alice", "Alice", "bob", "hello")!;
        store.AddMail("alice", "Alice", "bob", "second");
        store.MarkRead(mail);
        store.Touch("bob", "Bob", out _).NotesMark = 7;
        store.SetEnabled(false);

        var back = Reopen(store);

        Assert.That(back.Enabled, Is.False);
        Assert.That(back.Notes.Select(n => (n.AuthorKey, n.AuthorName, n.Text, n.Utc)),
            Is.EqualTo(new[] { ("alice", "Alice", "a note", now) }));
        Assert.That(back.Mails.Select(m => (m.FromKey, m.ToKey, m.Text, m.Unread)),
            Is.EqualTo(new[] { ("alice", "bob", "hello", false), ("alice", "bob", "second", true) }));
        Assert.That(back.Account("bob")!.NotesMark, Is.EqualTo(7));
        Assert.That(back.LastId, Is.EqualTo(store.LastId));
        Assert.That(back.AddNote("c", "C", "next", out _)!.Id, Is.EqualTo(store.LastId + 1));
    }

    [Test]
    public void FreeText_WithQuotesBackslashesBracketsAndHashes_SurvivesARoundTrip()
    {
        const string text = "say \"hi\" \\n [x] ' \"\"\" # = {a} \\u0041 é中 [[mail]]";
        var store = NewStore();
        store.AddNote("alice", "Alice", text, out _);
        store.AddMail("alice", "Alice", "bob", text);

        var back = Reopen(store);

        Assert.That(back.Notes.Single().Text, Is.EqualTo(text));
        Assert.That(back.Mails.Single().Text, Is.EqualTo(text));
    }

    [Test]
    public void TheFile_IsWrittenThroughAtomicFile_WithoutALeftoverTmp()
    {
        var store = NewStore();
        store.AddNote("alice", "Alice", "a", out _);
        store.Flush();

        Assert.That(File.Exists(dir.File(MailboxStore.FileName)), Is.True);
        Assert.That(File.Exists(dir.File(MailboxStore.FileName) + ".tmp"), Is.False);
    }

    [Test]
    public void APost_IsWrittenWithin5Seconds_NotBefore()
    {
        var store = NewStore();
        store.AddNote("alice", "Alice", "a", out _);

        for (var i = 0; i < MailboxStore.PostWriteSeconds - 1; i++) store.OnSecond();
        Assert.That(File.Exists(dir.File(MailboxStore.FileName)), Is.False);

        store.OnSecond();
        Assert.That(File.Exists(dir.File(MailboxStore.FileName)), Is.True);
    }

    [Test]
    public void AMarkChange_IsWrittenWithin10Seconds()
    {
        var store = NewStore();
        store.Touch("bob", "Bob", out _);
        store.MarkDirty(MailboxStore.MarkWriteSeconds);

        for (var i = 0; i < MailboxStore.MarkWriteSeconds - 1; i++) store.OnSecond();
        Assert.That(File.Exists(dir.File(MailboxStore.FileName)), Is.False);

        store.OnSecond();
        Assert.That(NewStore().Account("bob"), Is.Not.Null);
    }

    [Test]
    public void ACorruptFile_IsSetAsideAsBad_AndTheStoreStartsEmpty()
    {
        File.WriteAllText(dir.File(MailboxStore.FileName), "this is = = not toml [[");

        var store = NewStore();

        Assert.That(store.Notes, Is.Empty);
        Assert.That(File.Exists(dir.File(MailboxStore.FileName + ".bad")), Is.True);
        Assert.That(File.Exists(dir.File(MailboxStore.FileName)), Is.False);
        Assert.That(errors.Single(), Does.StartWith("Notes: mailbox.toml could not be read ("));
        Assert.That(errors.Single(), Does.Contain("It is kept as mailbox.toml.bad."));
    }

    [Test]
    public void AFileWithTheWrongShape_IsSetAsideToo()
    {
        File.WriteAllText(dir.File(MailboxStore.FileName), "version = 1\nnextId = \"x\"\n");

        var store = NewStore();

        Assert.That(store.Notes, Is.Empty);
        Assert.That(File.Exists(dir.File(MailboxStore.FileName + ".bad")), Is.True);
    }

    [Test]
    public void AWriteFailure_KeepsTheChangeInMemory_LogsOnce_AndRetries()
    {
        var store = NewStore();
        var path = dir.File(MailboxStore.FileName);
        Directory.CreateDirectory(path);   // a directory where the file belongs makes every write fail
        store.AddNote("alice", "Alice", "kept", out _);

        for (var i = 0; i < MailboxStore.PostWriteSeconds * 3; i++) store.OnSecond();

        Assert.That(store.WriteFailing, Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.StartWith("Notes: could not save mailbox.toml: "));
        Assert.That(errors[0], Does.Contain("The change is kept in memory and written at the next change or at stop."));
        Assert.That(store.Notes.Single().Text, Is.EqualTo("kept"));

        Directory.Delete(path);
        for (var i = 0; i < MailboxStore.PostWriteSeconds * 2; i++) store.OnSecond();

        Assert.That(store.WriteFailing, Is.False);
        Assert.That(NewStore().Notes.Single().Text, Is.EqualTo("kept"));
    }

    [Test]
    public void TheFile_StaysUnderItsCap_AndPrunesTheOldestFirst()
    {
        var store = new MailboxStore(dir.File(MailboxStore.FileName), () => now, maxFileBytes: 20_000);
        store.Load();
        var wide = new string('中', MailboxStore.MaxNoteLength);
        var first = store.AddNote("author0", "Author0", wide, out _)!;
        var firstMail = store.AddMail("alice", "Alice", "bob", wide)!;
        for (var i = 1; i < 30; i++)
        {
            store.AddNote("author" + i, "Author" + i, wide, out _);
            store.AddMail("alice", "Alice", "to" + i, wide);
        }

        var text = store.Serialize();

        Assert.That(System.Text.Encoding.UTF8.GetByteCount(text), Is.LessThanOrEqualTo(20_000));
        Assert.That(store.FindNote(first.Id), Is.Null);
        Assert.That(store.Mails.Any(m => m.Id == firstMail.Id), Is.False);
        Assert.That(store.Notes.Last().AuthorKey, Is.EqualTo("author29"));
        Assert.That(store.Mails.Last().ToKey, Is.EqualTo("to29"));
        Assert.That(MailboxStore.MaxFileBytes, Is.EqualTo(256 * 1024));
    }

    [Test]
    public void TheFile_IsRestrictedToItsOwner_WhenTheHookIsSet()
    {
        var seen = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = seen.Add;
        try
        {
            var store = NewStore();
            store.AddNote("alice", "Alice", "a", out _);
            store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(seen.Single(), Does.EndWith("mailbox.toml.tmp"));
    }

    [Test]
    public void AFileThatCannotBeRead_IsSetAside_AndTheNextPostDoesNotReplaceIt()
    {
        var first = NewStore();
        first.AddNote("k", "Kim", "keep this", out _);
        first.Flush();
        var original = File.ReadAllText(dir.File(MailboxStore.FileName));

        var store = new MailboxStore(dir.File(MailboxStore.FileName), () => now)
        {
            ReadText = _ => throw new IOException("the disk hiccuped")
        };
        store.Load();
        store.AddNote("k", "Kim", "after", out _);
        store.Flush();

        Assert.That(errors.First(), Does.Contain("could not be read (the file could not be read)"));
        Assert.That(File.ReadAllText(dir.File(MailboxStore.FileName + ".bad")), Is.EqualTo(original));
        Assert.That(File.ReadAllText(dir.File(MailboxStore.FileName)), Does.Not.Contain("keep this"));
    }
}
