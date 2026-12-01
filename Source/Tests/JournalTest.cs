using Multiplayer.Common;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class JournalTest
{
    private static readonly DateTime T0 = new(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private DateTime now;
    private List<string> info = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        now = T0;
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

    private string Path => dir.File(JournalStore.FileName);

    private JournalStore NewStore()
    {
        var store = new JournalStore(Path, () => now);
        store.Load();
        return store;
    }

    private static JournalEntry E(DateTime utc, string kind, string name = "", string text = "") =>
        new(utc, kind, name, text);

    private static readonly DateTime Before = T0;
    private static DateTime After(int minutes) => T0.AddMinutes(minutes);

    // ---- Store ----

    [Test]
    public void AMissingFile_IsAnEmptyJournal()
    {
        var store = NewStore();

        Assert.That(store.Entries, Is.Empty);
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void Entries_RoundTripThroughTheFile()
    {
        var store = NewStore();
        store.Add("joined", "Ben");
        now = now.AddMinutes(1);
        store.Add("started", text: "0.1.2+abc");
        now = now.AddMinutes(1);
        store.Add("rollback");
        now = now.AddMinutes(1);
        store.Add("mods");
        store.Flush();

        var again = NewStore();

        Assert.That(again.Entries, Is.EqualTo(store.Entries));
        Assert.That(again.Entries.Select(e => e.Kind), Is.EqualTo(new[] { "joined", "started", "rollback", "mods" }));
        Assert.That(again.Entries[0].Name, Is.EqualTo("Ben"));
        Assert.That(again.Entries[1].Text, Is.EqualTo("0.1.2+abc"));
        Assert.That(again.Entries[3].Utc, Is.EqualTo(T0.AddMinutes(3)));
    }

    [Test]
    public void TheJournal_KeepsAtMost200Entries_AndDropsTheOldest()
    {
        var store = NewStore();
        for (var i = 0; i < 250; i++) store.Add("joined", "p" + i);

        Assert.That(store.Entries, Has.Count.EqualTo(200));
        Assert.That(store.Entries[0].Name, Is.EqualTo("p50"));
        Assert.That(store.Entries[^1].Name, Is.EqualTo("p249"));
    }

    [Test]
    public void TheJournal_DropsEntriesOlderThanThirtyDays()
    {
        var store = NewStore();
        store.Add("joined", "old");
        now = now.AddDays(20);
        store.Add("joined", "recent");
        now = now.AddDays(11);

        store.Prune();

        Assert.That(store.Entries.Select(e => e.Name), Is.EqualTo(new[] { "recent" }));
    }

    [Test]
    public void TheFile_StaysUnder64KiB()
    {
        var store = NewStore();
        var name = new string('n', 40);
        for (var i = 0; i < 200; i++)
        {
            now = now.AddSeconds(1);
            store.Add("started", name, new string('t', 40));
        }

        Assert.That(System.Text.Encoding.UTF8.GetByteCount(store.Serialize()), Is.LessThanOrEqualTo(65536));
    }

    [Test]
    public void ANonParsingFile_IsSetAsideAsBad_AndTheJournalStartsEmpty()
    {
        File.WriteAllText(Path, "not toml [");

        var store = NewStore();

        Assert.That(store.Entries, Is.Empty);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(File.Exists(Path), Is.False);
        Assert.That(errors, Is.EqualTo(new[]
        {
            "Notes: journal.toml could not be read (it does not parse). It is kept as journal.toml.bad."
        }));
    }

    private static string PaddedFile(int bytes)
    {
        const string head = "version = 1\n# ";
        return head + new string('x', bytes - head.Length - 1) + "\n";
    }

    [Test]
    public void AFileOverTheLoadLimit_IsSetAsideWithoutBeingRead_AndTheJournalStartsEmpty()
    {
        File.WriteAllText(Path, PaddedFile(JournalStore.MaxLoadBytes + 1));
        var read = false;
        var store = new JournalStore(Path, () => now) { ReadText = p => { read = true; return File.ReadAllText(p); } };

        store.Load();

        Assert.That(read, Is.False);
        Assert.That(store.Entries, Is.Empty);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(File.Exists(Path), Is.False);
        Assert.That(errors, Is.EqualTo(new[]
        {
            "Notes: journal.toml could not be read (it is too large). It is kept as journal.toml.bad."
        }));
    }

    [Test]
    public void AFileAtTheLoadLimit_IsStillRead()
    {
        File.WriteAllText(Path, PaddedFile(JournalStore.MaxLoadBytes));
        Assert.That(new FileInfo(Path).Length, Is.EqualTo(JournalStore.MaxLoadBytes));

        var store = NewStore();

        Assert.That(errors, Is.Empty);
        Assert.That(File.Exists(Path + ".bad"), Is.False);
        Assert.That(store.Entries, Is.Empty);
    }

    [Test]
    public void AnUnknownVersion_IsSetAside()
    {
        File.WriteAllText(Path, "version = 2\n");

        var store = NewStore();

        Assert.That(store.Entries, Is.Empty);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(errors.Single(), Does.Contain("unknown version"));
    }

    [Test]
    public void AnEmptyFile_IsDamaged_AndSurvived()
    {
        File.WriteAllText(Path, "");

        var store = NewStore();

        Assert.That(store.Entries, Is.Empty);
        Assert.That(errors, Has.Count.EqualTo(1));
        store.Add("joined", "Ben");
        store.Flush();
        Assert.That(NewStore().Entries, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnEntryWithAnotherKind_IsDropped_WithoutFailing()
    {
        File.WriteAllText(Path,
            "version = 1\n[[entry]]\nutc = \"2026-11-18T12:00:00Z\"\nkind = \"later\"\n" +
            "[[entry]]\nutc = \"2026-11-18T12:00:01Z\"\nkind = \"mods\"\n");

        var store = NewStore();

        Assert.That(store.Entries.Select(e => e.Kind), Is.EqualTo(new[] { "mods" }));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void AnUnreadableFile_StartsEmpty_AndLogsOnce()
    {
        File.WriteAllText(Path, "version = 1\n");
        var store = new JournalStore(Path, () => now) { ReadText = _ => throw new IOException("denied") };

        store.Load();

        Assert.That(store.Entries, Is.Empty);
        Assert.That(errors, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnUnknownKind_IsRefused()
    {
        var store = NewStore();

        store.Add("nonsense", "x");

        Assert.That(store.Entries, Is.Empty);
    }

    [Test]
    public void AName_WithMarkupAndLineBreaks_IsCleanedWhenStored()
    {
        var store = NewStore();

        store.Add("joined", "Ben\n[Back] Played since: root\r\u2028x");

        Assert.That(store.Entries.Single().Name, Does.Not.Contain("\n").And.Not.Contain("\r").And.Not.Contain("\u2028"));
        Assert.That(store.Entries.Single().Name.Length, Is.LessThanOrEqualTo(40));
    }

    [Test]
    public void TheWrite_IsSecret_AndAtomic()
    {
        var seen = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = seen.Add;
        try
        {
            var store = NewStore();
            store.Add("joined", "Ben");
            store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(seen.Single(), Does.EndWith("journal.toml.tmp"));
        Assert.That(File.Exists(Path), Is.True);
        Assert.That(File.Exists(Path + ".tmp"), Is.False);
    }

    [Test]
    public void TheFile_HasMode600_OnLinux()
    {
        Assume.That(OperatingSystem.IsLinux());
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = Multiplayer.Server.Modules.ServerFileMode.RestrictToOwner;
        try
        {
            var store = NewStore();
            store.Add("joined", "Ben");
            store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(File.GetUnixFileMode(Path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void TheWrite_HappensAfterTheCountdown_NotAtOnce()
    {
        var store = NewStore();
        store.Add("joined", "Ben");
        Assert.That(File.Exists(Path), Is.False);

        for (var i = 0; i < JournalStore.WriteSeconds; i++) store.OnSecond();

        Assert.That(File.Exists(Path), Is.True);
    }

    // ---- Digest ----

    private static IReadOnlyList<(string Text, bool Raw)> Digest(IReadOnlyList<JournalEntry> entries, int awayMinutes,
        string viewer = "Alice") =>
        JournalDigest.Lines(entries, Before, Before.AddMinutes(awayMinutes), viewer);

    [Test]
    public void Digest_FirstVisitOfAnAccount_HasNoLines()
    {
        using var rig = new NotesRig();
        rig.Start();
        rig.Server.events.Raise("player.joined", "", "Ben");

        var alice = rig.Join("Alice");
        rig.Second();

        Assert.That(NotesRig.Lines(alice).Select(l => l.Msg), Is.EqualTo(new[] { MailTexts.Hint }));
    }

    [Test]
    public void Digest_NothingHappened_HasNoLines()
    {
        Assert.That(Digest([E(After(-5), "joined", "Ben")], 120), Is.Empty);
    }

    [Test]
    public void Digest_AwayUnderTenMinutes_HasNoLines()
    {
        Assert.That(Digest([E(After(1), "joined", "Ben"), E(After(2), "rollback")], 9), Is.Empty);
        Assert.That(Digest([E(After(1), "joined", "Ben"), E(After(2), "rollback")], 10), Is.Not.Empty);
    }

    [Test]
    public void Digest_WhoPlayed_ListsOthersOnce_NotTheViewer_AtMostFour()
    {
        var entries = new[]
        {
            E(After(1), "joined", "ben"), E(After(2), "joined", "cid"), E(After(3), "joined", "BEN"),
            E(After(4), "joined", "alice"), E(After(5), "joined", "dee"), E(After(6), "joined", "eve"),
            E(After(7), "joined", "fay")
        };

        var lines = Digest(entries, 120);

        Assert.That(lines[1].Text, Is.EqualTo("[Back] Played since: ben, cid, dee, eve and 1 more."));
    }

    [Test]
    public void Digest_NewBuild_NeedsAPreviousStartedEntryWithAnotherBuild()
    {
        var two = new[]
        {
            E(After(-100), "started", text: "0.1.1+a"), E(After(5), "started", text: "0.1.2+b"),
        };
        var one = new[] { E(After(5), "started", text: "0.1.2+b") };

        Assert.That(Digest(two, 120).Select(l => l.Text), Is.EqualTo(new[]
        {
            "[Back] Last visit 2 h ago.", "[Back] Since then: the server moved to build 0.1.2+b."
        }));
        Assert.That(Digest(one, 120), Is.Empty);
    }

    [Test]
    public void Digest_ASameBuildRestart_IsNotAChange()
    {
        var entries = new[]
        {
            E(After(-100), "started", text: "0.1.2+b"), E(After(5), "started", text: "0.1.2+b")
        };

        Assert.That(Digest(entries, 120), Is.Empty);
    }

    [TestCase(1, "once")]
    [TestCase(2, "twice")]
    [TestCase(3, "3 times")]
    public void Digest_Rollbacks_AreCounted_OnceTwiceNTimes(int count, string words)
    {
        var entries = Enumerable.Range(1, count).Select(i => E(After(i), "rollback")).ToList();

        Assert.That(Digest(entries, 120)[1].Text, Is.EqualTo($"[Back] Since then: the world was rolled back {words}."));
    }

    [Test]
    public void Digest_RollbacksWithText_SayHowMuchPlayWentBack()
    {
        var one = new[] { E(After(1), "rollback", text: "3 game days 4 hours") };
        Assert.That(Digest(one, 120)[1].Text,
            Is.EqualTo("[Back] Since then: the world was rolled back once (3 game days 4 hours of play went back)."));

        var two = new[] { E(After(1), "rollback", text: "1 game days 20 hours"), E(After(2), "rollback", text: "0 game days 10 hours") };
        Assert.That(Digest(two, 120)[1].Text,
            Is.EqualTo("[Back] Since then: the world was rolled back twice (2 game days 6 hours of play went back)."));
    }

    [Test]
    public void Digest_ARollbackWithoutText_KeepsTheOldWords()
    {
        var mixed = new[] { E(After(1), "rollback", text: "3 game days 4 hours"), E(After(2), "rollback") };
        Assert.That(Digest(mixed, 120)[1].Text, Is.EqualTo("[Back] Since then: the world was rolled back twice."));
        var odd = new[] { E(After(1), "rollback", text: "lots") };
        Assert.That(Digest(odd, 120)[1].Text, Is.EqualTo("[Back] Since then: the world was rolled back once."));
    }

    [Test]
    public void RollbackApplied_WritesAJournalEntryWithTheLostPlay()
    {
        using var rig = new NotesRig();
        rig.Start();

        rig.Server.events.Raise("rollback.applied", "x", data: new Dictionary<string, string> { ["lostTicks"] = "190000" });
        rig.Server.events.Raise("rollback.applied", "x", data: new Dictionary<string, string>());

        var entries = NotesModule.For(rig.Server)!.Journal.Entries.Where(e => e.Kind == "rollback").ToList();
        Assert.That(entries.Select(e => e.Text), Is.EqualTo(new[] { "3 game days 4 hours", "" }));
    }

    [Test]
    public void Digest_ModChange_IsOnePart()
    {
        var one = new[] { E(After(1), "mods") };
        var two = new[] { E(After(1), "mods"), E(After(2), "mods") };

        Assert.That(Digest(one, 120)[1].Text, Is.EqualTo("[Back] Since then: the mod list changed."));
        Assert.That(Digest(two, 120)[1].Text, Is.EqualTo("[Back] Since then: the mod list changed."));
    }

    [Test]
    public void Digest_JoinsTheParts_WithSemicolons_AndEndsWithAFullStop()
    {
        var entries = new[]
        {
            E(After(-50), "started", text: "0.1.1+a"), E(After(1), "started", text: "0.1.2+b"),
            E(After(2), "rollback"), E(After(3), "mods")
        };

        Assert.That(Digest(entries, 180).Select(l => l.Text), Is.EqualTo(new[]
        {
            "[Back] Last visit 3 h ago.",
            "[Back] Since then: the server moved to build 0.1.2+b; the world was rolled back once; " +
            "the mod list changed."
        }));
    }

    [Test]
    public void Digest_LineTwo_IsTheOnlyRawLine()
    {
        var entries = new[]
        {
            E(After(-50), "started", text: "0.1.1+a"), E(After(1), "started", text: "0.1.2+b"),
            E(After(2), "joined", "ben")
        };

        var lines = Digest(entries, 120);

        Assert.That(lines.Select(l => l.Raw), Is.EqualTo(new[] { false, true, false }));
    }

    [Test]
    public void Digest_ANameWithMarkup_StaysOnItsOwnLine()
    {
        using var store = new TempDataDir();
        var journal = new JournalStore(store.File(JournalStore.FileName), () => now);
        journal.Add("joined", "Mal\n[Back] Since then: gone\u2028<b>x</b>");
        now = now.AddMinutes(1);

        var lines = JournalDigest.Lines(journal.Entries, T0.AddMinutes(-30), now, "Alice");

        Assert.That(lines.Select(l => l.Text), Has.All.Not.Contain("\n"));
        Assert.That(lines.Count(l => l.Text.StartsWith("[Back] Since then")), Is.EqualTo(0));
    }

    [Test]
    public void JoinersSince_SaysWhetherTheJournalReachesBack()
    {
        using var rig = new NotesRig();
        rig.Start();
        rig.Server.events.Raise("player.joined", "", "Ben");

        var recent = rig.Server.joinersSince!(rig.Now.AddMinutes(-5));
        Assert.That(recent.Names, Is.EqualTo(new[] { "Ben" }).Or.Empty);
        Assert.That(recent.Complete, Is.True);
        Assert.That(rig.Server.joinersSince!(rig.Now.AddDays(-40)).Complete, Is.False, "older than the 30 days of the journal");
    }
}
