using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

/// <summary>
/// What the server remembers of colonies and map claims after a start set player commands aside (A1), run through the
/// real identity and lag modules.
/// </summary>
[TestFixture]
public class SetAsideTablesTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        if (OperatingSystem.IsLinux() && Directory.Exists(Saved(""))) File.SetUnixFileMode(Saved(""), (UnixFileMode)0b111_111_111);
        dir.Dispose();
    }

    private string Saved(string name) => Path.Combine(dir.Path, "Saved", name);

    // The join point world: faction counter 5 (colony 4 exists), map 3 saved, one player command (Sync) at tick 110,
    // stopped at tick 200, and no build record (the log of 0.1.2).
    private void WriteOldWorld(bool withFactionList = true)
    {
        var server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1];
        server.worldData.mapData[3] = [3];
        server.worldData.mapData[4] = [4];
        if (withFactionList) server.worldData.factionList = new FactionList(5, new Dictionary<int, bool> { [4] = true });
        server.worldData.mapCmds[ScheduledCommand.Global] =
            [ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Sync, 110, 0, ScheduledCommand.Global, 1, [1]))];
        server.persistence!.WriteJoinPoint(server.worldData, 200);
        File.Delete(Saved("build.txt"));
    }

    // What the span wrote: colony 4 (it exists) claimed at 150, colony 5 (new) at 120, map 3 (it exists) claimed at 130,
    // map 7 (new) at 125.
    private void WriteTables()
    {
        var scratch = TestServers.Standalone(dir.Path);
        var memory = new FactionMemory(scratch, Saved(""), FactionMemoryMode.Owned);
        memory.Load(0);
        scratch.gameTimer = 50;
        Assert.That(memory.AddMember("olga", "Olga", 3, "console"), Is.True);
        scratch.gameTimer = 150;
        Assert.That(memory.AddMember("paul", "Paul", 4, "console"), Is.True);
        scratch.gameTimer = 120;
        Assert.That(memory.AddMember("quin", "Quin", 5, "console"), Is.True);
        var owners = MapOwnership.Load(Saved(""), () => DateTime.UtcNow, () => 8);
        owners.Claim(3, 4, "paul", 130);
        owners.Claim(7, 5, "quin", 125);
    }

    private MultiplayerServer Start(string settings = "multifaction = true\n[identity]\nfactions = \"Owned\"\n")
    {
        var server = TestServers.Standalone(dir.Path);
        var read = SettingsFile.Read(settings);
        Assert.That(read.Problem, Is.Null);
        server.settings = read.Flat;
        server.standaloneSettings = read.Tables;
        server.persistence!.LoadInto(server);
        var host = new ServerHost(server, dir.Path, []);
        IdentityModule.AfterLoad(host);
        LagModule.AfterLoad(host);
        return server;
    }

    private static MapOwnership Owners(string saved) => MapOwnership.Load(saved, () => DateTime.UtcNow, () => 8);

    private FactionMemory Memory()
    {
        var m = new FactionMemory(TestServers.Standalone(dir.Path), Saved(""), FactionMemoryMode.Owned);
        m.Load(int.MaxValue);
        return m;
    }

    [Test]
    public void Modules_DropTheColonyAndMapMadeInTheSpan_AndKeepTheExistingOnesClaimedInIt()
    {
        WriteOldWorld();
        WriteTables();

        var server = Start();

        Assert.That(server.factionMemory!.FactionIds, Is.EquivalentTo(new[] { 3, 4 }));
        Assert.That(Memory().FactionIds, Is.EquivalentTo(new[] { 3, 4 }));
        var owners = Owners(Saved(""));
        Assert.That(owners.Get(3), Is.Not.Null);
        Assert.That(owners.Get(7), Is.Null);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
        Assert.That(server.persistence!.SetAsideFromTick, Is.Null);
    }

    [Test]
    public void Modules_WithTheFactionMemoryOff_StillCutTheFileAndClearTheTick()
    {
        WriteOldWorld();
        WriteTables();

        var server = Start("[identity]\nfactions = \"Off\"\n");

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(Memory().FactionIds, Is.EquivalentTo(new[] { 3, 4 }));
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
    }

    [Test]
    public void Modules_WhenATableCannotBeWritten_KeepTheTick_AndTheNextStartCutsIt()
    {
        WriteOldWorld();
        WriteTables();
        Directory.CreateDirectory(Saved("mapowners.toml.tmp")); // the claims cannot be written

        Start();
        Assert.That(File.Exists(Saved("setaside.bin")), Is.True);
        Assert.That(logs.Any(l => l.Contains("setaside.bin") && l.Contains("kept")), Is.True);

        Directory.Delete(Saved("mapowners.toml.tmp"));
        var second = Start();
        Assert.That(Owners(Saved("")).Get(7), Is.Null);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
        Assert.That(second.persistence!.SetAsideFromTick, Is.Null);
    }

    [Test]
    public void LoadInto_WritesTheTickBeforeTheFilesAreRewritten()
    {
        WriteOldWorld();
        Directory.CreateDirectory(Saved("world_cmds.dat.tmp")); // the rewrite cannot happen

        var server = TestServers.Standalone(dir.Path);
        server.persistence!.LoadInto(server);

        Assert.That(logs.Any(l => l.StartsWith("Failed to rewrite Saved/ without the commands of another build")), Is.True);
        Assert.That(File.ReadAllBytes(Saved("setaside.bin")), Is.EqualTo(BitConverter.GetBytes(110).Concat(BitConverter.GetBytes(200)).ToArray()));
    }

    [Test]
    public void AFileThatCannotBeDeleted_IsOverwrittenSoItCutsNothingLater()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root") Assert.Ignore("needs a non-root Linux user to make a folder read-only");
        WriteOldWorld();
        var server = TestServers.Standalone(dir.Path);
        server.persistence!.LoadInto(server);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.True);

        File.SetUnixFileMode(Saved(""), UnixFileMode.UserRead | UnixFileMode.UserExecute); // no delete in it
        server.persistence.ClearSetAsideTick();
        File.SetUnixFileMode(Saved(""), (UnixFileMode)0b111_111_111);

        var later = TestServers.Standalone(dir.Path);
        later.persistence!.LoadInto(later);
        Assert.That(later.persistence.SetAsideFromTick, Is.Null);
    }

    [Test]
    public void AGenerationRestoreDeletesTheFile_AndAJoinPointToo_AndGenerationsDoNotTakeIt()
    {
        WriteOldWorld();
        var server = TestServers.Standalone(dir.Path);
        server.persistence!.LoadInto(server);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.True);
        Assert.That(GenerationSet.IsWalkSkipped("setaside.bin"), Is.True);

        GenerationSet.Entry E(string path, byte[] data) => new(path, data, HistoryText.Sha256Hex(data));
        new StandaloneHistory(server, dir.Path).WriteRestoredFiles(
            [E("world.dat", [1]), E("session.dat", []), E("world_cmds.dat", new byte[4]), E("state.bin", BitConverter.GetBytes(200))]);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);

        File.WriteAllBytes(Saved("setaside.bin"), BitConverter.GetBytes(110));
        server.worldData.savedGame = [1];
        server.persistence.WriteJoinPoint(server.worldData, 300);
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
    }

    private static byte[] Tick(int from, int to) => BitConverter.GetBytes(from).Concat(BitConverter.GetBytes(to)).ToArray();

    // ---- Finding 2: a claim of a colony made in the span, on a map the world had ----

    [Test]
    public void Modules_DropAClaimOfAColonyMadeInTheSpan_AndAnOpenDisputeOfOne()
    {
        WriteOldWorld();
        WriteTables();
        var owners = Owners(Saved(""));
        owners.Claim(4, 5, "quin", 135);  // map 4 is in the join point, so only the faction says it is stale
        owners.Claim(3, 5, "quin", 135);  // an existing map claimed by colony 5, which the span made
        Assert.That(owners.Get(3)!.Faction, Is.EqualTo(4)); // the claim of colony 4 stands; this is a dispute of it
        Assert.That(owners.Get(3)!.DisputedFaction, Is.EqualTo(5));

        Start();

        var cut = Owners(Saved(""));
        Assert.That(cut.Get(4), Is.Null);
        Assert.That(cut.Get(3)!.DisputedFaction, Is.Null);
        Assert.That(cut.Get(3)!.State, Is.EqualTo(ClaimState.Claimed));
        Assert.That(cut.Get(3)!.Faction, Is.EqualTo(4));
    }

    // ---- Finding 3: the range [S, L] ----

    [Test]
    public void AKeptFile_CutsOnlyWhatWasRecordedBetweenItsTicks()
    {
        WriteOldWorld();
        WriteTables();
        Directory.CreateDirectory(Saved("mapowners.toml.tmp")); // the claims cannot be written: the file stays
        Start();
        Assert.That(File.Exists(Saved("setaside.bin")), Is.True);
        Directory.Delete(Saved("mapowners.toml.tmp"));

        // The run went on and recorded a colony and a map claim after the stop tick (200).
        var run = TestServers.Standalone(dir.Path);
        var memory = new FactionMemory(run, Saved(""), FactionMemoryMode.Owned);
        memory.Load(int.MaxValue);
        run.gameTimer = 250;
        Assert.That(memory.AddMember("rita", "Rita", 6, "console"), Is.True);
        var owners = Owners(Saved(""));
        owners.Claim(9, 6, "rita", 255);
        run.persistence!.WriteCommandLog(run.worldData, 300); // the stop tick moves on, as it does when the run saves its log

        var again = Start();

        Assert.That(again.factionMemory!.FactionIds, Is.EquivalentTo(new[] { 3, 4, 6 }));
        Assert.That(Owners(Saved("")).Get(9), Is.Not.Null);
        Assert.That(Owners(Saved("")).Get(7), Is.Null);
    }

    [Test]
    public void AFileInTheOldFormat_CutsFromItsTickToTheResumeTick()
    {
        WriteOldWorld();
        var first = TestServers.Standalone(dir.Path);
        first.persistence!.LoadInto(first);                       // sets the commands aside and writes the file
        File.WriteAllBytes(Saved("setaside.bin"), BitConverter.GetBytes(110)); // 0.1.3 build of this branch: four bytes
        WriteTables();

        var server = Start();

        Assert.That(server.factionMemory!.FactionIds, Is.EquivalentTo(new[] { 3, 4 }));
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
    }

    [Test]
    public void AHistoryJoinPoint_DeletesTheFile()
    {
        var server = Worlds.WithHistory(dir.Path);
        Directory.CreateDirectory(Saved(""));
        File.WriteAllBytes(Saved("setaside.bin"), Tick(110, 200));

        var r = server.history!.WriteJoinPoint(server.worldData, 100, new JoinPointMeta("dylan", "ok"), out _);

        Assert.That(r, Is.EqualTo(JoinPointWrite.Kept));
        Assert.That(File.Exists(Saved("setaside.bin")), Is.False);
    }

    // ---- Survivors ----

    [Test]
    public void ALogWithAnEarlierTickAlreadyHeld_KeepsTheEarlierOne_AndALaterHeldTickGivesWay()
    {
        WriteOldWorld(); // earliest set-aside command: 110
        File.WriteAllBytes(Saved("setaside.bin"), Tick(90, 150));
        var a = TestServers.Standalone(dir.Path);
        a.persistence!.LoadInto(a);
        Assert.That(a.persistence.SetAsideFromTick, Is.EqualTo(90));

        WriteOldWorld();
        File.WriteAllBytes(Saved("setaside.bin"), Tick(150, 150));
        var b = TestServers.Standalone(dir.Path);
        b.persistence!.LoadInto(b);
        Assert.That(b.persistence.SetAsideFromTick, Is.EqualTo(110));
    }

    [Test]
    public void Modules_WhenTheColoniesFileCannotBeWritten_KeepTheFile()
    {
        WriteOldWorld();
        WriteTables();
        Directory.CreateDirectory(Saved("factions.toml.tmp"));

        Start();

        Assert.That(File.Exists(Saved("setaside.bin")), Is.True);
    }

    [Test]
    public void ARecordAtTheTickOfTheEarliestSetAsideCommand_IsCutToo()
    {
        WriteOldWorld(); // the earliest set-aside command is at tick 110
        var scratch = TestServers.Standalone(dir.Path);
        var memory = new FactionMemory(scratch, Saved(""), FactionMemoryMode.Owned);
        memory.Load(0);
        scratch.gameTimer = 110;
        Assert.That(memory.AddMember("quin", "Quin", 5, "console"), Is.True);
        Owners(Saved("")).Claim(7, 5, "quin", 110);

        Start();

        Assert.That(Memory().FactionIds, Is.Empty);
        Assert.That(Owners(Saved("")).Get(7), Is.Null);
    }

    [Test]
    public void AFileThatCannotBeRead_IsLoggedAndCutsNothing()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root") Assert.Ignore("needs a non-root Linux user to make a file unreadable");
        WriteOldWorld();
        Directory.CreateDirectory(Saved(""));
        File.WriteAllBytes(Saved("setaside.bin"), Tick(110, 200));
        File.SetUnixFileMode(Saved("setaside.bin"), 0);
        var server = TestServers.Standalone(dir.Path);
        File.WriteAllText(Saved("build.txt"), StandalonePersistence.CurrentBuildRecord()); // no set-aside of its own
        server.persistence!.LoadInto(server);
        File.SetUnixFileMode(Saved("setaside.bin"), (UnixFileMode)0b110_110_110);

        Assert.That(server.persistence.SetAsideFromTick, Is.Null);
        Assert.That(logs.Any(l => l.Contains("Could not read Saved/setaside.bin")), Is.True);
    }

    // ---- R1: with no faction list (a log of 0.1.2), the colonies the faction memory dropped stand for the new ones ----

    [Test]
    public void WithNoFactionList_AClaimOrDisputeByAColonyTheMemoryDropped_IsDroppedToo()
    {
        WriteOldWorld(withFactionList: false);
        WriteTables();                       // colony 5 (Since 120) and colony 4 (Since 150) are in the span; colony 3 is older
        var owners = Owners(Saved(""));
        owners.Claim(4, 3, "olga", 70);      // colony 3 claimed map 4 before the span ...
        owners.Claim(4, 5, "quin", 140);     // colony 5 disputes it in the span

        Start();

        var cut = Owners(Saved(""));
        Assert.That(Memory().FactionIds, Is.EqualTo(new[] { 3 }));
        Assert.That(cut.Get(7), Is.Null);
        Assert.That(cut.Get(4)!.State, Is.EqualTo(ClaimState.Claimed));
        Assert.That(cut.Get(4)!.DisputedFaction, Is.Null);
        Assert.That(cut.OwnerOf(4), Is.EqualTo(3));
        Assert.That(cut.Get(3), Is.Null); // colony 4 is dropped too without a list (its first claim was in the span)
    }
}
