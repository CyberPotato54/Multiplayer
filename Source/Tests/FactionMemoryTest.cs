using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class FactionMemoryTest
{
    private const string Example = """
        # Saved/factions.toml: who belongs to which colony. Written by the server. It belongs to this world.
        version = 1

        [factions.12]
        since = 0
        members = ["dylan"]

        [factions.31]
        since = 184220
        members = ["alice", "carol"]
        claimedBy = "alice"

        [homes]
        dylan = 12
        alice = 31
        carol = 31
        """;

    private const int Spectators = 9;

    private TempDataDir dir = null!;
    private string saved = null!;
    private string path = null!;
    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        path = Path.Combine(saved, "factions.toml");
        server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        events = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private FactionMemory Make(FactionMemoryMode mode = FactionMemoryMode.Owned) => new(server, saved, mode);

    private FactionMemory Loaded(string? text, int tick = 184220, FactionMemoryMode mode = FactionMemoryMode.Owned)
    {
        if (text != null) File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        var memory = Make(mode);
        memory.Load(tick);
        return memory;
    }

    private IEnumerable<string> AllLogs => info.Concat(error);

    [Test]
    public void SpecExample_RoundTrips()
    {
        var memory = Loaded(Example);
        Assert.That(memory.FactionIds, Is.EqualTo(new[] { 12, 31 }));
        Assert.That(memory.MembersOf(12), Is.EquivalentTo(new[] { "dylan" }));
        Assert.That(memory.MembersOf(31), Is.EquivalentTo(new[] { "alice", "carol" }));
        Assert.That(memory.ClaimedBy(31), Is.EqualTo("alice"));
        Assert.That(memory.ClaimedBy(12), Is.Null);
        Assert.That(memory.FactionOf("dylan"), Is.EqualTo(12));
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(31));
        Assert.That(memory.FactionOf("carol"), Is.EqualTo(31));
        Assert.That(memory.PlayerCount, Is.EqualTo(3));

        Assert.That(memory.AddMember("bob", "Bob", 12, "console"), Is.True);

        var second = Make();
        second.Load(184220);
        Assert.That(second.MembersOf(12), Is.EquivalentTo(new[] { "dylan", "bob" }));
        Assert.That(second.MembersOf(31), Is.EquivalentTo(new[] { "alice", "carol" }));
        Assert.That(second.ClaimedBy(31), Is.EqualTo("alice"));
        Assert.That(second.FactionOf("carol"), Is.EqualTo(31));
        Assert.That(File.ReadAllText(path), Does.StartWith(
            "# Saved/factions.toml: who belongs to which colony. Written by the server. It belongs to this world.\nversion = 1\n"));
    }

    [Test]
    public void EntryFromTheFuture_IsDroppedWithItsHomes()
    {
        var memory = Loaded(Example, 184219);
        Assert.That(memory.FactionIds, Is.EqualTo(new[] { 12 }));
        Assert.That(memory.FactionOf("alice"), Is.Null);
        Assert.That(memory.FactionOf("carol"), Is.Null);
        Assert.That(memory.FactionOf("dylan"), Is.EqualTo(12));
        Assert.That(info, Does.Contain(
            "Faction memory: dropped faction 31, recorded at tick 184220, after the loaded tick 184219."));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("[factions.31]"));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("alice"));
        Assert.That(memory.ClaimedBy(31), Is.Null);
        Assert.That(File.ReadAllText(path), Does.Not.Contain("claimedBy"));
    }

    [Test]
    public void UnreadableFile_IsSetAsideAndTheMemoryStartsEmpty()
    {
        var memory = Loaded("version = 1\n[factions.12");
        Assert.That(File.Exists(path + ".bad"), Is.True);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(memory.FactionIds, Is.Empty);
        Assert.That(error.Count, Is.EqualTo(1));
        Assert.That(error[0], Does.StartWith("Saved/factions.toml is unreadable at line 2."));
        Assert.That(error[0], Does.Contain("It is kept as factions.toml.bad and the faction memory starts empty."));
    }

    [Test]
    public void UnreadableFile_ReplacesAnOlderBadFile()
    {
        File.WriteAllText(path + ".bad", "old");
        Loaded("version = 2\n");
        Assert.That(File.ReadAllText(path + ".bad"), Does.Contain("version = 2"));
    }

    [Test]
    public void BadMemberKey_IsUnreadableAtItsLine()
    {
        Loaded("version = 1\n[factions.12]\nsince = 0\nmembers = [\"bob-1\"]\n");
        Assert.That(error.Single(), Does.StartWith("Saved/factions.toml is unreadable at line 4."));
    }

    [TestCase("version = 1\n[factions.abc]\nsince = 0\nmembers = []\n", 2)]
    [TestCase("version = 1\n[factions.12]\nsince = \"x\"\nmembers = []\n", 3)]
    [TestCase("version = 1\n[homes]\nbob-1 = 12\n", 3)]
    [TestCase("version = 1\n[homes]\nbob = \"x\"\n", 3)]
    [TestCase("version = \"1\"\n", 1)]
    [TestCase("version = 1\n[factions.012]\nsince = 0\nmembers = []\n", 2)]
    public void OtherBadFiles_AreUnreadableAtTheirLine(string text, int line)
    {
        var memory = Loaded(text);
        Assert.That(error.Single(), Does.StartWith($"Saved/factions.toml is unreadable at line {line}."));
        Assert.That(memory.FactionIds, Is.Empty);
    }

    [Test]
    public void FileOverALimit_IsUnreadable()
    {
        var sb = new StringBuilder("version = 1\n");
        for (var i = 1; i <= 65; i++)
            sb.Append($"[factions.{i}]\nsince = 0\nmembers = [\"user{i:D2}\"]\n");
        Loaded(sb.ToString());
        Assert.That(error.Single(), Does.StartWith("Saved/factions.toml is unreadable at line "));
    }

    [Test]
    public void UnreadableFileByIo_IsKept_AndNothingIsWritten()
    {
        File.WriteAllText(path, Example.ReplaceLineEndings("\n"));
        var memory = Make();
        memory.ReadText = _ => throw new IOException("denied");
        memory.Load(184220);
        Assert.That(memory.AddMember("bob", "Bob", 12, "console"), Is.True);
        for (var i = 0; i < 10; i++) memory.OnSecond();
        memory.Flush();
        Assert.That(error.Single(), Does.StartWith("Could not read Saved/factions.toml: denied."));
        Assert.That(error.Single(), Does.EndWith(
            "The faction memory starts empty and writes nothing until a restart reads the file."));
        Assert.That(memory.FactionIds, Is.EqualTo(new[] { 12 }));
        Assert.That(File.ReadAllText(path), Is.EqualTo(Example.ReplaceLineEndings("\n")));
        Assert.That(File.Exists(path + ".bad"), Is.False);
    }

    [Test]
    public void UnparseableFileThatCannotBeSetAside_IsKept_AndNothingIsWritten()
    {
        const string text = "version = 1\n[factions.12";
        File.WriteAllText(path, text);
        Directory.CreateDirectory(path + ".bad");
        File.WriteAllText(Path.Combine(path + ".bad", "keep.txt"), "x");
        var memory = Make();
        memory.Load(184220);
        Assert.That(memory.AddMember("bob", "Bob", 12, "console"), Is.True);
        for (var i = 0; i < 10; i++) memory.OnSecond();
        memory.Flush();
        Assert.That(error.Count, Is.EqualTo(1));
        Assert.That(error[0], Does.StartWith("Saved/factions.toml is unreadable at line 2 and could not be set aside: "));
        Assert.That(error[0], Does.Contain("The faction memory starts empty and writes nothing until a restart reads a fixed file."));
        Assert.That(error[0], Does.Not.Contain("It is kept as factions.toml.bad"));
        Assert.That(File.ReadAllText(path), Is.EqualTo(text));
        Assert.That(memory.MembersOf(12), Does.Contain("bob"));
    }

    [Test]
    public void PersistentWriteFailure_LogsL132Once_AndL145WhenItWritesAgain()
    {
        Directory.CreateDirectory(path + ".tmp");
        var memory = Make();
        memory.AddMember("bob", "Bob", 12, "console");
        for (var i = 0; i < 30; i++) memory.OnSecond();
        memory.AddMember("carol", "Carol", 12, "console");
        Assert.That(error.Count(e => e.StartsWith("Could not save Saved/factions.toml: ")), Is.EqualTo(1));
        Directory.Delete(path + ".tmp");
        for (var i = 0; i < 10; i++) memory.OnSecond();
        Assert.That(info.Count(i => i == "Saved/factions.toml was saved again."), Is.EqualTo(1));
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("bob"));
        Assert.That(text, Does.Contain("carol"));

        // Later writes that succeed log nothing more, and a new run of failures logs L132 and L145 once more.
        memory.AddMember("dave", "Dave", 12, "console");
        Assert.That(info.Count(i => i == "Saved/factions.toml was saved again."), Is.EqualTo(1));
        Directory.CreateDirectory(path + ".tmp");
        memory.AddMember("erin", "Erin", 12, "console");
        memory.AddMember("frank", "Frank", 12, "console");
        Assert.That(error.Count(e => e.StartsWith("Could not save Saved/factions.toml: ")), Is.EqualTo(2));
        Directory.Delete(path + ".tmp");
        memory.AddMember("gina", "Gina", 12, "console");
        Assert.That(info.Count(i => i == "Saved/factions.toml was saved again."), Is.EqualTo(2));
        Assert.That(File.ReadAllText(path), Does.Contain("gina"));
    }

    [Test]
    public void FlushThatFailsAgainWhileWritesFail_LogsL149()
    {
        Directory.CreateDirectory(path + ".tmp");
        var memory = Make();
        memory.AddMember("bob", "Bob", 12, "console");
        Assert.That(error.Count, Is.EqualTo(1));
        memory.Flush();
        Assert.That(error.Count, Is.EqualTo(2));
        Assert.That(error[1], Does.StartWith("Could not save Saved/factions.toml before the faction memory was closed: "));
        Assert.That(error[1], Does.EndWith(". The changes since the last write are lost."));
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void FlushThatFailsForTheFirstTime_LogsL149Once()
    {
        var memory = Make();
        memory.SetHome("bob", 12);
        Directory.CreateDirectory(path + ".tmp");
        memory.Flush();
        Assert.That(error.Single(), Does.StartWith("Could not save Saved/factions.toml before the faction memory was closed: "));
    }

    [TestCase("members")]
    [TestCase("memberships")]
    [TestCase("homes")]
    public void FileOverEachOtherLimit_IsUnreadable(string which)
    {
        var sb = new StringBuilder("version = 1\n");
        switch (which)
        {
            case "members":
                sb.Append("[factions.12]\nsince = 0\nmembers = [");
                sb.Append(string.Join(", ", Enumerable.Range(1, 17).Select(i => $"\"user{i:D2}\"")));
                sb.Append("]\n");
                break;
            case "memberships":
                for (var i = 1; i <= 9; i++) sb.Append($"[factions.{i}]\nsince = 0\nmembers = [\"alice\"]\n");
                break;
            default:
                sb.Append("[homes]\n");
                for (var i = 1; i <= 1025; i++) sb.Append($"user{i:D4} = 12\n");
                break;
        }

        var memory = Loaded(sb.ToString());
        Assert.That(error.Single(), Does.StartWith("Saved/factions.toml is unreadable at line "));
        Assert.That(memory.FactionIds, Is.Empty);
    }

    [Test]
    public void ClaimOfAnEmptiedEntry_KeepsItsSince()
    {
        var memory = Make();
        server.gameTimer = 100;
        memory.RecordSelfMove("alice", "Alice", 40, SelfMoveVerdict.Claim);
        memory.RemoveMember("alice", "Alice", 40, "console");
        server.gameTimer = 900;
        memory.RecordSelfMove("bob", "Bob", 40, SelfMoveVerdict.Claim);
        memory.Flush();
        Assert.That(memory.ClaimedBy(40), Is.EqualTo("bob"));
        Assert.That(File.ReadAllText(path), Does.Contain("[factions.40]\nsince = 100\n"));
        Assert.That(File.ReadAllText(path), Does.Contain("claimedBy = \"bob\""));
    }

    [Test]
    public void MissingFile_GivesAnEmptyMemory()
    {
        var memory = Loaded(null);
        Assert.That(memory.FactionIds, Is.Empty);
        Assert.That(memory.PlayerCount, Is.EqualTo(0));
        Assert.That(AllLogs, Is.Empty);
    }

    [Test]
    public void MissingVersion_ReadsAsVersion1()
    {
        var memory = Loaded(Example.Replace("version = 1\n", "").Replace("version = 1\r\n", ""));
        Assert.That(error, Is.Empty);
        Assert.That(memory.FactionIds, Is.EqualTo(new[] { 12, 31 }));
    }

    [Test]
    public void UnknownMemberKeys_AreKept()
    {
        var memory = Loaded("version = 1\n[factions.12]\nsince = 0\nmembers = [\"nobody\"]\n");
        Assert.That(memory.MembersOf(12), Does.Contain("nobody"));
    }

    [Test]
    public void Limits_ColonyListFull()
    {
        var sb = new StringBuilder("version = 1\n");
        for (var i = 1; i <= 64; i++)
            sb.Append($"[factions.{i}]\nsince = 0\nmembers = [\"user{i:D2}\"]\n");
        var memory = Loaded(sb.ToString());
        Assert.That(memory.FactionIds.Count, Is.EqualTo(64));
        Assert.That(memory.DecideSelfMove("newbie", 99, Spectators), Is.EqualTo(SelfMoveVerdict.Full));
    }

    [Test]
    public void Limits_SixteenMembers()
    {
        var memory = Make(FactionMemoryMode.Remember);
        for (var i = 1; i <= 16; i++)
            Assert.That(memory.AddMember($"user{i:D2}", $"User{i:D2}", 31, "console"), Is.True);
        Assert.That(memory.DecideSelfMove("zed", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Full));
        Assert.That(memory.AddMember("zed", "zed", 31, "console"), Is.False);
        Assert.That(memory.MembersOf(31), Does.Not.Contain("zed"));
    }

    [Test]
    public void Limits_EightMemberships()
    {
        var memory = Make();
        for (var id = 1; id <= 8; id++)
            Assert.That(memory.AddMember("alice", "Alice", id, "console"), Is.True);
        Assert.That(memory.AddMember("alice", "Alice", 9, "console"), Is.False);
        Assert.That(memory.DecideSelfMove("alice", 99, Spectators), Is.EqualTo(SelfMoveVerdict.Full));
    }

    [Test]
    public void Limits_EightMembershipsUnderRemember()
    {
        var memory = Make(FactionMemoryMode.Remember);
        for (var id = 1; id <= 8; id++)
            memory.AddMember("alice", "Alice", id, "console");
        memory.AddMember("bob", "Bob", 20, "console");
        Assert.That(memory.DecideSelfMove("alice", 20, Spectators), Is.EqualTo(SelfMoveVerdict.Full));
    }

    [Test]
    public void Limits_TwoClaims()
    {
        var memory = Make();
        Assert.That(memory.DecideSelfMove("alice", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Claim));
        memory.RecordSelfMove("alice", "Alice", 31, SelfMoveVerdict.Claim);
        memory.RecordSelfMove("alice", "Alice", 40, SelfMoveVerdict.Claim);
        Assert.That(memory.DecideSelfMove("alice", 50, Spectators), Is.EqualTo(SelfMoveVerdict.ClaimLimit));
    }

    [Test]
    public void ThirdClaim_IsRefused()
    {
        var memory = Loaded("version = 1\n[factions.31]\nsince = 0\nmembers = [\"alice\"]\nclaimedBy = \"alice\"\n" +
                            "[factions.40]\nsince = 0\nmembers = [\"alice\"]\nclaimedBy = \"alice\"\n");
        Assert.That(memory.DecideSelfMove("alice", 50, Spectators), Is.EqualTo(SelfMoveVerdict.ClaimLimit));
    }

    [Test]
    public void ClaimedBy_IsClearedWhenTheClaimantLeaves()
    {
        var memory = Make();
        memory.RecordSelfMove("alice", "Alice", 31, SelfMoveVerdict.Claim);
        Assert.That(memory.ClaimedBy(31), Is.EqualTo("alice"));
        Assert.That(memory.RemoveMember("alice", "Alice", 31, "console"), Is.True);
        Assert.That(memory.ClaimedBy(31), Is.Null);
        Assert.That(memory.FactionIds, Does.Contain(31));
        Assert.That(memory.MembersOf(31), Is.Empty);
        Assert.That(memory.FactionOf("alice"), Is.Null);
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Claim));
    }

    [Test]
    public void Claim_LogsL128AndRaisesTheEvent()
    {
        server.gameTimer = 500;
        var memory = Make();
        memory.RecordSelfMove("alice", "Alice", 40, SelfMoveVerdict.Claim);
        Assert.That(info, Does.Contain("Faction 40 claimed by Alice at tick 500."));
        var e = events.Events.Single(x => x.Kind == "account.faction_claimed");
        Assert.That(e.Text, Is.EqualTo("Alice claimed faction 40."));
        Assert.That(e.Player, Is.EqualTo("Alice"));
        Assert.That(File.ReadAllText(path), Does.Contain("since = 500").And.Contain("claimedBy = \"alice\""));
        Assert.That(memory.FactionOf("alice"), Is.EqualTo(40));
    }

    [Test]
    public void DecideSelfMove_Rows()
    {
        var memory = Loaded(Example);
        Assert.That(memory.DecideSelfMove("bob", Spectators, Spectators), Is.EqualTo(SelfMoveVerdict.Allowed));
        Assert.That(memory.DecideSelfMove("alice", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Allowed));
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.NotMember));
        Assert.That(memory.DecideSelfMove("bob", 77, Spectators), Is.EqualTo(SelfMoveVerdict.Claim));
    }

    [Test]
    public void RecordSelfMove_AllowedSetsTheHomeAndJoinWritesAtOnce()
    {
        var memory = Loaded(Example, mode: FactionMemoryMode.Remember);
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Join));
        memory.RecordSelfMove("bob", "Bob", 31, SelfMoveVerdict.Join);
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(File.ReadAllText(path), Does.Contain("bob = 31"));

        memory.RecordSelfMove("bob", "Bob", Spectators, SelfMoveVerdict.Allowed);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(memory.FactionIds, Is.EqualTo(new[] { 12, 31 }));
    }

    [Test]
    public void RefusalVerdicts_ChangeNothing()
    {
        var memory = Loaded(Example);
        File.Delete(path);
        foreach (var v in new[] { SelfMoveVerdict.NotMember, SelfMoveVerdict.ClaimLimit, SelfMoveVerdict.Full })
            memory.RecordSelfMove("bob", "Bob", 31, v);
        Assert.That(memory.IsMember("bob", 31), Is.False);
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void MembershipLines_AreLogged()
    {
        var memory = Make();
        memory.AddMember("bob", "Bob", 12, "console");
        memory.RemoveMember("bob", "Bob", 12, "console");
        Assert.That(info, Does.Contain("Bob is now a member of faction 12, by console."));
        Assert.That(info, Does.Contain("Bob is no longer a member of faction 12, by console."));
        Assert.That(memory.RemoveMember("bob", "Bob", 12, "console"), Is.False);
    }

    [Test]
    public void AddMember_InvalidKey_IsRefused()
    {
        var memory = Make();
        Assert.That(memory.AddMember("bob-1", "Bob-1", 12, "console"), Is.False);
        Assert.That(memory.MembersOf(12), Is.Empty);
        Assert.That(info.Any(l => l.Contains("is now a member")), Is.False);
    }

    [Test]
    public void AddMember_OfAMember_WritesNothing()
    {
        var memory = Make();
        memory.AddMember("bob", "Bob", 12, "console");
        File.Delete(path);
        Assert.That(memory.AddMember("bob", "Bob", 12, "console"), Is.True);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(info.Count(l => l.Contains("is now a member")), Is.EqualTo(1));
    }

    [Test]
    public void HomeChangeAlone_IsWrittenAfterTenSecondsAndNotBefore()
    {
        var memory = Make();
        memory.SetHome("bob", 31);
        memory.AddMember("bob", "Bob", 31, "console");
        memory.AddMember("bob", "Bob", 40, "console");
        Assert.That(File.ReadAllText(path), Does.Contain("bob = 31"));
        memory.SetHome("bob", 40);
        for (var i = 0; i < 9; i++) memory.OnSecond();
        Assert.That(File.ReadAllText(path), Does.Contain("bob = 31"));
        memory.OnSecond();
        Assert.That(File.ReadAllText(path), Does.Contain("bob = 40"));
    }

    [Test]
    public void HomeChange_IsWrittenByFlush()
    {
        var memory = Make();
        memory.AddMember("bob", "Bob", 31, "console");
        memory.SetHome("bob", 31);
        memory.AddMember("bob", "Bob", 40, "console");
        memory.SetHome("bob", 40);
        memory.Flush();
        Assert.That(File.ReadAllText(path), Does.Contain("bob = 40"));
    }

    [Test]
    public void MembershipChange_IsWrittenAtOnce()
    {
        var memory = Make();
        memory.AddMember("bob", "Bob", 12, "console");
        Assert.That(File.ReadAllText(path), Does.Contain("members = [\"bob\"]"));
    }

    [Test]
    public void FactionOf_IsNullWhenTheHomesMembershipIsGone()
    {
        var memory = Make();
        memory.AddMember("bob", "Bob", 31, "console");
        memory.SetHome("bob", 31);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        memory.RemoveMember("bob", "Bob", 31, "console");
        Assert.That(memory.FactionOf("bob"), Is.Null);
    }

    [Test]
    public void ForgetPlayer_RemovesEverything()
    {
        var memory = Loaded(Example);
        memory.ForgetPlayer("alice");
        Assert.That(memory.IsMember("alice", 31), Is.False);
        Assert.That(memory.ClaimedBy(31), Is.Null);
        Assert.That(memory.FactionOf("alice"), Is.Null);
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Not.Contain("alice"));
        Assert.That(text, Does.Contain("carol"));
    }

    [Test]
    public void IsKnown_And_HasAnyMember()
    {
        var memory = Make();
        Assert.That(memory.HasAnyMember, Is.False);
        Assert.That(memory.IsKnown(5, 5, Spectators), Is.True);
        Assert.That(memory.IsKnown(Spectators, 5, Spectators), Is.True);
        Assert.That(memory.IsKnown(31, 5, Spectators), Is.False);
        memory.AddMember("bob", "Bob", 31, "console");
        Assert.That(memory.IsKnown(31, 5, Spectators), Is.True);
        Assert.That(memory.HasAnyMember, Is.True);
    }

    [Test]
    public void OwnedWithNoMember_LogsL137()
    {
        var memory = Make(FactionMemoryMode.Owned);
        memory.LogStartStatus();
        Assert.That(info, Does.Contain("Faction memory: Owned, 0 colonies, 0 players."));
        Assert.That(error, Does.Contain(
            "Faction memory: Owned, and no colony has a member. The first player to join a colony owns it, except the host colony, which needs a verified admin or the console's faction add. See \"Turning ownership on\" in docs/hosting-unraid.md."));
    }

    [Test]
    public void StartStatus_OffAndMultifaction()
    {
        Make(FactionMemoryMode.Off).LogStartStatus();
        Assert.That(info, Does.Contain("Faction memory: off."));
        server.settings.multifaction = false;
        Make(FactionMemoryMode.Remember).LogStartStatus();
        Assert.That(info, Does.Contain("Faction memory: off, because multifaction is off."));
        Assert.That(error, Is.Empty);
    }

    [Test]
    public void StartStatus_CountsColoniesAndPlayers()
    {
        Loaded(Example, mode: FactionMemoryMode.Remember).LogStartStatus();
        Assert.That(info, Does.Contain("Faction memory: Remember, 2 colonies, 3 players."));
        Assert.That(error, Is.Empty);
    }

    [Test]
    public void RememberDecisions()
    {
        var memory = Make(FactionMemoryMode.Remember);
        memory.AddMember("alice", "Alice", 31, "console");
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Join));
        for (var i = 1; i <= 15; i++) memory.AddMember($"user{i:D2}", $"User{i:D2}", 31, "console");
        Assert.That(memory.MembersOf(31).Count, Is.EqualTo(16));
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Full));
    }

    [Test]
    public void RefusalLog_IsLimitedPerPlayer()
    {
        var memory = Make();
        Assert.That(memory.ShouldLogRefusal("a"), Is.True);
        Assert.That(memory.ShouldLogRefusal("a"), Is.False);
        Assert.That(memory.ShouldLogRefusal("b"), Is.True);
        for (var i = 0; i < 9; i++) memory.OnSecond();
        Assert.That(memory.ShouldLogRefusal("a"), Is.False);
        memory.OnSecond();
        Assert.That(memory.ShouldLogRefusal("a"), Is.True);
        Assert.That(memory.ShouldLogRefusal("b"), Is.True);
    }

    [Test]
    public void WriteFailure_LogsL132AndRetries()
    {
        Directory.CreateDirectory(path + ".tmp");
        var memory = Make();
        Assert.That(memory.AddMember("bob", "Bob", 12, "console"), Is.True);
        Assert.That(error.Single(), Does.StartWith("Could not save Saved/factions.toml: "));
        Assert.That(error.Single(), Does.EndWith(
            ". The change is kept in memory and written at the next change or at stop."));
        Assert.That(memory.MembersOf(12), Does.Contain("bob"));
        Assert.That(File.Exists(path), Is.False);

        Directory.Delete(path + ".tmp");
        memory.Flush();
        Assert.That(File.ReadAllText(path), Does.Contain("bob"));
    }

    [Test]
    public void FileOrder_IsStable()
    {
        var memory = Make();
        memory.AddMember("zed", "Zed", 40, "console");
        memory.AddMember("amy", "Amy", 12, "console");
        memory.AddMember("bob", "Bob", 12, "console");
        memory.SetHome("zed", 40);
        memory.SetHome("amy", 12);
        memory.Flush();
        var text = File.ReadAllText(path);
        Assert.That(text.IndexOf("[factions.12]", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("[factions.40]", StringComparison.Ordinal)));
        Assert.That(text, Does.Contain("members = [\"amy\", \"bob\"]"));
        Assert.That(text.IndexOf("amy = 12", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("zed = 40", StringComparison.Ordinal)));
    }

    [Test]
    public void Hosted_ServerHasNoFactionMemory()
    {
        Assert.That(TestServers.Hosted("Host").factionMemory, Is.Null);
    }

    // ---- Task 7: pending invites and a bounded leave ----

    private void WritePlayers(bool aliceBanned = false) =>
        File.WriteAllText(Path.Combine(dir.Path, "players.toml"), AccountFile.Serialize(
        [
            new Account("alice", "Alice", Created: "2026-11-01", Banned: aliceBanned,
                BanReason: aliceBanned ? "griefing" : null),
            new Account("carol", "Carol", Created: "2026-11-01"),
        ]));

    private AccountRegistry Registry()
    {
        WritePlayers();
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
        return registry;
    }

    private AccountRegistry LoadedRegistry()
    {
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        return registry;
    }

    private static void Seconds(FactionMemory memory, int n)
    {
        for (var i = 0; i < n; i++) memory.OnSecond();
    }

    private FactionMemory WithAlice(FactionMemoryMode mode = FactionMemoryMode.Owned)
    {
        var memory = Make(mode);
        memory.AddMember("alice", "Alice", 31, "console");
        info.Clear();
        return memory;
    }

    private const string Invited1 = "Alice invited Bob to faction 31.";

    [Test]
    public void AddInvite_RecordsAPendingInvite_AndWritesNothing()
    {
        var memory = WithAlice();
        var before = File.ReadAllBytes(path);
        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        Assert.That(memory.IsMember("bob", 31), Is.False);
        Assert.That(info, Does.Contain(Invited1));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(memory.PendingInviteCount, Is.EqualTo(1));
    }

    [Test]
    public void AddInvite_Refusals()
    {
        var memory = WithAlice();
        memory.AddMember("bob", "Bob", 31, "console");
        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.AlreadyMember));
        Assert.That(memory.AddInvite("carol", "Carol", "dave", "Dave", 31), Is.EqualTo(InviteResult.InviterNotMember));
        for (var i = 0; i < 14; i++) memory.AddMember("fill" + i.ToString("00"), "Fill", 31, "console");
        Assert.That(memory.MembersOf(31), Has.Count.EqualTo(16));
        Assert.That(memory.AddInvite("alice", "Alice", "dave", "Dave", 31), Is.EqualTo(InviteResult.Full));

        var other = WithAlice();
        for (var i = 0; i < 8; i++) other.AddMember("erin", "Erin", 100 + i, "console");
        Assert.That(other.AddInvite("alice", "Alice", "erin", "Erin", 31), Is.EqualTo(InviteResult.Full));
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));
        Assert.That(other.PendingInviteCount, Is.EqualTo(0));
    }

    [Test]
    public void Invite_LastsSixHundredSeconds()
    {
        var memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Seconds(memory, 599);
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        memory.OnSecond();
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));
    }

    [Test]
    public void RenewedInvite_RestartsItsTime_StaysOne_AndLogsOnce()
    {
        var memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        info.Clear();
        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        Seconds(memory, 300);
        Assert.That(memory.AddInvite("carol", "Carol", "bob", "Bob", 31), Is.EqualTo(InviteResult.Renewed));
        Assert.That(memory.PendingInviteCount, Is.EqualTo(1));
        Seconds(memory, 599);
        Assert.That(memory.PendingInviteCount, Is.EqualTo(1));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        memory.OnSecond();
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(info.Count(l => l.Contains("invited Bob")), Is.EqualTo(1));
        Assert.That(info, Does.Contain(Invited1));
    }

    [Test]
    public void Invite_IsVoidOnceTheInviterIsNoMember()
    {
        var memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.RemoveMember("alice", "Alice", 31, "console");
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.NotMember));
    }

    [Test]
    public void RenewedInvite_TakesTheNewInviter()
    {
        var memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Assert.That(memory.AddInvite("carol", "Carol", "bob", "Bob", 31), Is.EqualTo(InviteResult.Renewed));
        memory.RemoveMember("alice", "Alice", 31, "console");
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        info.Clear();
        memory.RecordSelfMove("bob", "Bob", 31, SelfMoveVerdict.Invited);
        Assert.That(info, Does.Contain("Bob joined faction 31 on Carol's invite."));
    }

    [Test]
    public void Invite_IsVoidOnceTheInviterAccountIsDeletedByHand()
    {
        var registry = Registry();
        var memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        File.WriteAllText(Path.Combine(dir.Path, "players.toml"), AccountFile.Serialize(
            [new Account("carol", "Carol", Created: "2026-11-01")]));
        registry.Apply(registry.ReadFile());
        Assert.That(registry.Find("alice"), Is.Null);
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.NotMember));
    }

    [Test]
    public void Invite_IsVoidOnceTheInviterIsBanned()
    {
        var registry = Registry();
        var memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        WritePlayers(aliceBanned: true);
        registry.Apply(registry.ReadFile());
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(memory.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.NotMember));
    }

    [Test]
    public void Invite_IsVoidOnceAccountsAreTurnedOnOrOff()
    {
        var memory = WithAlice();
        server.accounts = null;
        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        WritePlayers();
        server.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        server.accounts = LoadedRegistry();
        Assert.That(memory.HasInvite("bob", 31), Is.False);

        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        server.accounts = LoadedRegistry();
        Assert.That(memory.HasInvite("bob", 31), Is.False);

        Assert.That(memory.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        Assert.That(memory.HasInvite("bob", 31), Is.True);
        server.accounts = null;
        Assert.That(memory.HasInvite("bob", 31), Is.False);
    }

    [Test]
    public void DecideSelfMove_WithAnInvite()
    {
        var owned = WithAlice();
        owned.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Assert.That(owned.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Invited));
        for (var i = 0; i < 15; i++) owned.AddMember("fill" + i.ToString("00"), "Fill", 31, "console");
        Assert.That(owned.MembersOf(31), Has.Count.EqualTo(16));
        Assert.That(owned.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Full));

        var fresh = WithAlice();
        Assert.That(fresh.AddInvite("alice", "Alice", "bob", "Bob", 31), Is.EqualTo(InviteResult.Invited));
        for (var i = 0; i < 8; i++) fresh.AddMember("bob", "Bob", 100 + i, "console");
        Assert.That(fresh.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Full));

        var remember = WithAlice(FactionMemoryMode.Remember);
        remember.AddInvite("alice", "Alice", "bob", "Bob", 31);
        Assert.That(remember.DecideSelfMove("bob", 31, Spectators), Is.EqualTo(SelfMoveVerdict.Invited));
    }

    [Test]
    public void RecordSelfMove_Invited_MakesAMemberAndUsesTheInvite()
    {
        var memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.RecordSelfMove("bob", "Bob", 31, SelfMoveVerdict.Invited);
        Assert.That(memory.IsMember("bob", 31), Is.True);
        Assert.That(memory.FactionOf("bob"), Is.EqualTo(31));
        Assert.That(memory.HasInvite("bob", 31), Is.False);
        Assert.That(File.ReadAllText(path), Does.Contain("\"bob\""));
        Assert.That(info, Does.Contain("Bob joined faction 31 on Alice's invite."));
    }

    [Test]
    public void AddMember_DropsAPendingInviteToThatColony()
    {
        var memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.AddMember("bob", "Bob", 31, "console");
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));
    }

    [Test]
    public void LoadAndForgetPlayer_DropInvites()
    {
        var memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.Load(184220);
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));

        memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.ForgetPlayer("bob");
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));

        memory = WithAlice();
        memory.AddMember("carol", "Carol", 31, "console");
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        memory.ForgetPlayer("alice");
        Assert.That(memory.PendingInviteCount, Is.EqualTo(0));
    }

    [Test]
    public void PendingInvites_NeverReachTheFile()
    {
        var memory = WithAlice();
        memory.AddInvite("alice", "Alice", "bob", "Bob", 31);
        // Both kinds of write run while the invite is pending: a membership change at once and a home change by Flush.
        memory.AddMember("carol", "Carol", 31, "console");
        memory.SetHome("carol", 31);
        memory.SetHome("alice", 40);
        memory.Flush();
        Assert.That(File.ReadAllText(path), Does.Contain("carol"));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("bob"));
        var second = Make();
        second.Load(184220);
        Assert.That(second.PendingInviteCount, Is.EqualTo(0));
        Assert.That(second.HasInvite("bob", 31), Is.False);
    }

    [Test]
    public void Leave_EndsTheMembershipAndTheClaim()
    {
        var memory = Make();
        memory.RecordSelfMove("carol", "Carol", 31, SelfMoveVerdict.Claim);
        memory.AddMember("alice", "Alice", 31, "console");
        info.Clear();
        Assert.That(memory.Leave("carol", "Carol", 31, out var wait), Is.EqualTo(LeaveResult.Left));
        Assert.That(wait, Is.EqualTo(0));
        Assert.That(memory.IsMember("carol", 31), Is.False);
        Assert.That(memory.ClaimedBy(31), Is.Null);
        Assert.That(memory.FactionOf("carol"), Is.Null);
        Assert.That(info, Does.Contain("Carol is no longer a member of faction 31, by Carol."));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("carol"));
    }

    [Test]
    public void Leave_ByTheLastMember_IsRefused()
    {
        var memory = WithAlice();
        var before = File.ReadAllBytes(path);
        Assert.That(memory.Leave("alice", "Alice", 31, out _), Is.EqualTo(LeaveResult.LastMember));
        Assert.That(memory.IsMember("alice", 31), Is.True);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void Leave_OfANonMember_IsNotMember()
    {
        var memory = WithAlice();
        Assert.That(memory.Leave("bob", "Bob", 31, out _), Is.EqualTo(LeaveResult.NotMember));
        Assert.That(info.Any(l => l.Contains("no longer a member")), Is.False);
    }

    [Test]
    public void Leave_AgainWithinTheWait_IsRefused_AndWritesNothing()
    {
        var memory = Make();
        foreach (var id in new[] { 31, 40 })
        {
            memory.AddMember("alice", "Alice", id, "console");
            memory.AddMember("carol", "Carol", id, "console");
        }

        Assert.That(memory.Leave("carol", "Carol", 31, out _), Is.EqualTo(LeaveResult.Left));
        var before = File.ReadAllBytes(path);
        Assert.That(memory.Leave("carol", "Carol", 40, out var w1), Is.EqualTo(LeaveResult.TooSoon));
        Assert.That(w1, Is.EqualTo(60));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        Assert.That(info.Count(l => l == "Carol is no longer a member of faction 31, by Carol."), Is.EqualTo(1));
        Seconds(memory, 59);
        Assert.That(memory.Leave("carol", "Carol", 40, out var w2), Is.EqualTo(LeaveResult.TooSoon));
        Assert.That(w2, Is.EqualTo(1));
        memory.OnSecond();
        Assert.That(memory.Leave("carol", "Carol", 40, out var w3), Is.EqualTo(LeaveResult.Left));
        Assert.That(w3, Is.EqualTo(0));
        Assert.That(info.Count(l => l.StartsWith("Carol is no longer a member")), Is.EqualTo(2));
    }
}
