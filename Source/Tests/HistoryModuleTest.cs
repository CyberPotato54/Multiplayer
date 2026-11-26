using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class HistoryModuleTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private ServerHost host = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        host = new ServerHost(TestServers.Standalone(dir.Path), dir.Path, []);
        host.Server.UtcNow = () => Worlds.Now;
    }

    [TearDown]
    public void TearDown()
    {
        HistoryModule.Stopped(host);
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static string[] Entries(string path) => Directory.GetFileSystemEntries(path);

    // Seeds Saved/ with Worlds.Server's world, then loads it into the host's server as Server.cs does.
    private void SeedAndLoad()
    {
        var seeded = Worlds.Server(dir.Path);
        Worlds.Seed(seeded);
        MultiplayerServer.instance = host.Server;
        host.Server.persistence!.LoadInto(host.Server);
    }

    private StandaloneHistory BeforeLoadWithUnknownFreeSpace()
    {
        HistoryModule.BeforeLoad(host);
        var history = host.Server.history!;
        history.FreeBytes = _ => null;
        return history;
    }

    [Test]
    public void AfterLoadAndStarted_WithoutBeforeLoad_DoNothing()
    {
        Assert.DoesNotThrow(() => HistoryModule.AfterLoad(host));
        Assert.DoesNotThrow(() => HistoryModule.Started(host));

        Assert.That(host.Server.history, Is.Null);
        Assert.That(Entries(dir.Path), Is.Empty);
    }

    [Test]
    public void AllPhases_OnAServerWithoutPersistence_LeaveTheDataDirectoryEmpty()
    {
        var bare = new ServerHost(TestServers.Standalone(), dir.Path, []);

        HistoryModule.BeforeLoad(bare);
        HistoryModule.AfterLoad(bare);
        HistoryModule.Started(bare);
        HistoryModule.Stopped(bare);

        Assert.That(Entries(dir.Path), Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "history")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "desyncs")), Is.False);
        Assert.That(File.Exists(Path.Combine(dir.Path, "modpin.bin")), Is.False);
    }

    [Test]
    public void BeforeLoad_SetsHistory_AndRunsTheStartSteps()
    {
        File.WriteAllText(Path.Combine(dir.Path, "settings.toml"), "gameName = \"T\"\n");
        var stale = Path.Combine(dir.Path, "history", "x.tmp");
        Directory.CreateDirectory(stale);
        File.WriteAllBytes(Path.Combine(stale, "junk"), [1]);

        HistoryModule.BeforeLoad(host);

        Assert.That(host.Server.history, Is.Not.Null);
        Assert.That(Directory.Exists(stale), Is.False);
    }

    [Test]
    public void BeforeLoad_WithoutSettingsToml_OnlyReadsTheIndex()
    {
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        var marker = Path.Combine(saved, StandalonePersistence.IncompleteJoinPointMarker);
        var bytes = GenerationMarker.Encode(MarkerWord.Applying, GenerationId.Format(7, Worlds.Now));
        File.WriteAllBytes(marker, bytes);

        Assert.DoesNotThrow(() => HistoryModule.BeforeLoad(host));

        Assert.That(File.ReadAllBytes(marker), Is.EqualTo(bytes));
        Assert.That(host.Server.history, Is.Not.Null);
    }

    [Test]
    public void BeforeLoad_UnfinishableMarker_ThrowsServerStartException_WithH8()
    {
        File.WriteAllText(Path.Combine(dir.Path, "settings.toml"), "gameName = \"T\"\n");
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        File.WriteAllBytes(Path.Combine(saved, StandalonePersistence.IncompleteJoinPointMarker),
            GenerationMarker.Encode(MarkerWord.Applying, GenerationId.Format(7, Worlds.Now)));

        var e = Assert.Throws<ServerStartException>(() => HistoryModule.BeforeLoad(host));

        Assert.That(e!.Message, Does.StartWith("History: Saved/ is unfinished and cannot be completed: "));
    }

    [Test]
    public void AfterLoad_AdoptsAndLogsH3()
    {
        SeedAndLoad();
        var history = BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        Assert.That(history.List(), Has.Count.EqualTo(1));
        Assert.That(history.List()[0].Kind, Is.EqualTo("adopted"));
        var h9 = logs.FindIndex(l => l.StartsWith("History: Saved/ matches no stored generation. Kept it as generation "));
        var h3 = logs.FindIndex(l => l.StartsWith("History: holds "));
        Assert.That(h9, Is.GreaterThanOrEqualTo(0));
        Assert.That(h3, Is.GreaterThan(h9));
        Assert.That(logs[h3], Is.EqualTo(
            "History: holds 1 generations, 0 MiB of 2048 MiB. Free on the data volume: unknown, floor 512 MiB."));
    }

    [Test]
    public void AfterLoad_H3_NamesDirectoriesThatAreNoGenerations()
    {
        SeedAndLoad();
        var notes = Path.Combine(dir.Path, "history", "notes");
        Directory.CreateDirectory(notes);
        File.WriteAllBytes(Path.Combine(notes, "a.txt"), new byte[10]);
        BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        Assert.That(logs, Does.Contain(
            "History: holds 1 generations, 0 MiB of 2048 MiB. Free on the data volume: unknown, floor 512 MiB. " +
            "1 directories under history/ are not generations (10 bytes)."));
    }

    [Test]
    public void AfterLoad_LogsH24_WhenTheBudgetIsUnderTheDailyTier()
    {
        SeedAndLoad();
        HistoryTestSettings.Set(host.Server, new HistorySettings { History = new HistoryOptions { MaxTotalMiB = 128 } });
        BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        var warning = HistorySettings.Of(host.Server).BudgetWarning();
        Assert.That(warning, Is.Not.Null);
        Assert.That(logs, Does.Contain(warning));
    }

    [Test]
    public void AfterLoad_WithTheDefaultBudget_LogsNoH24()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        Assert.That(logs, Has.None.Contain("is under (keepDaily + 4) x 64"));
    }

    [Test]
    public void AfterLoad_AttachesTheServerAutosave_CountingFromTheLoadedTick()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();
        var loaded = host.Server.gameTimer;
        HistoryTestSettings.Change(host.Server, s => s with { History = s.History with { AutosaveMinutes = 1 } });

        HistoryModule.AfterLoad(host);

        var server = host.Server;
        Assert.That(server.autosave, Is.Not.Null);
        Assert.That(server.worldData.lastJoinPointAtTick, Is.EqualTo(-1));
        AccountTestPlayers.AddPlaying(server, "alice");

        server.gameTimer = loaded + ServerAutosave.TicksPerMinute - 1;
        server.RaiseEverySecond();
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);

        server.gameTimer = loaded + ServerAutosave.TicksPerMinute;
        server.RaiseEverySecond();
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(JoinPointCauses.Autosave));
    }

    [Test]
    public void AfterLoad_WarnsWhenTheServerAndTheClientsBothAutosave()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();
        host.Server.settings.autosaveInterval = 1f;
        HistoryTestSettings.Change(host.Server, s => s with { History = s.History with { AutosaveMinutes = 10 } });

        HistoryModule.AfterLoad(host);

        var warning = HistorySettings.Of(host.Server).AutosaveWarning(1f);
        Assert.That(warning, Is.Not.Null);
        Assert.That(logs, Does.Contain("Warning: " + warning));
    }

    [TestCase(0, 1f)]
    [TestCase(10, 0f)]
    public void AfterLoad_NoAutosaveWarning_WhenOnlyOneSideAutosaves(int minutes, float interval)
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();
        host.Server.settings.autosaveInterval = interval;
        HistoryTestSettings.Change(host.Server, s => s with { History = s.History with { AutosaveMinutes = minutes } });

        HistoryModule.AfterLoad(host);

        Assert.That(logs, Has.None.Contain("Two autosaves are on"));
    }

    [Test]
    public void AfterLoad_InBootstrapMode_AdoptsNothing()
    {
        SeedAndLoad();
        host.Server.BootstrapMode = true;
        var history = BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        Assert.That(history.List(), Is.Empty);
        Assert.That(logs, Has.None.StartWith("History: Saved/ matches no stored generation"));
    }

    [Test]
    public void Started_RaisesTheStartEventsThroughTheQueue()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();
        HistoryModule.AfterLoad(host);
        var recorder = new EventRecorder(host.Server);

        HistoryModule.Started(host);

        Assert.That(recorder.Events, Is.Empty);
        host.Server.queue.RunQueue(ServerLog.Error);
        Assert.That(recorder.Kinds, Is.EqualTo(new[] { "history.adopted" }));
    }

    [Test]
    public void AfterLoad_AttachesEveryComponent()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();

        HistoryModule.AfterLoad(host);

        var server = host.Server;
        Assert.That(server.history, Is.Not.Null);
        Assert.That(server.joinPointLimiter, Is.Not.Null);
        Assert.That(server.modPin, Is.Not.Null);
        Assert.That(server.plannedMods, Is.Not.Null);
        Assert.That(server.evidence, Is.Not.Null);

        server.modPin!.Arm("dylan", "console");
        var armed = server.modPin.ArmedSecondsLeft;
        server.RaiseEverySecond();
        Assert.That(server.joinPointLimiter!.Seconds, Is.EqualTo(1));
        Assert.That(server.modPin.ArmedSecondsLeft, Is.EqualTo(armed - 1));

        var alice = AccountTestPlayers.AddPlaying(server, "alice");
        server.events.Raise("joinpoint.written", "written");
        var request = new ClientAutosavingPacket(JoinPointRequestReason.Save);
        ((ServerPlayingState)alice.conn.StateObj!).HandleAutosaving(request);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(AccountTestPlayers.Conn(alice).ChatMessages, Has.Some.StartWith("Save request ignored"));

        var evidence = new DesyncEvidence(GenerationId.Format(1, Worlds.Now), Worlds.Now, 100, 100, "m", "dylan", "anna",
            "Report", "v", "000001-20261114T203015Z", "aa", "bb", SyncOpinions.Opinion(30), SyncOpinions.Opinion(30),
            null, 0);
        for (var i = 0; i < 3; i++) server.events.Raise("desync.detected", "d", attachment: evidence);
        Assert.That(HistoryModule.Writer!.Dropped, Is.EqualTo(1));
    }

    [Test]
    public void AfterLoad_ReadsThePlannedList_FromTheDataDirectory()
    {
        SeedAndLoad();
        BeforeLoadWithUnknownFreeSpace();
        File.WriteAllText(Path.Combine(dir.Path, PlannedModListFile.FileName),
            "<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>example.alpha</li></activeMods></ModsConfigData>");

        HistoryModule.AfterLoad(host);

        var planned = host.Server.plannedMods!;
        Assert.That(planned.FilePath, Is.EqualTo(Path.Combine(dir.Path, PlannedModListFile.FileName)));
        Assert.That(planned.Entries.Select(e => e.PackageId), Is.EqualTo(new[] { "ludeon.rimworld", "example.alpha" }));
        Assert.That(logs, Does.Contain("Mods: read modlist-planned.xml: 2 mods, 0 with a Workshop id."));
    }

    [Test]
    public void FreeSpaceOf_PicksTheLongestMountPrefix()
    {
        (string Root, long Free)[] mounts = [("/", 100), ("/mnt/user", 50), ("/mnt/user/appdata", 7)];

        Assert.That(HistoryModule.FreeSpaceOf("/mnt/user/appdata/rimworld-mp", mounts), Is.EqualTo(7));
        Assert.That(HistoryModule.FreeSpaceOf("/mnt/user/other", mounts), Is.EqualTo(50));
        Assert.That(HistoryModule.FreeSpaceOf("/mnt/userx", mounts), Is.EqualTo(100));
        Assert.That(HistoryModule.FreeSpaceOf("/mnt/user/appdata/x", mounts.Skip(1)), Is.EqualTo(7));
        Assert.That(HistoryModule.FreeSpaceOf("/mnt/userx", mounts.Skip(1)), Is.Null);
    }
}
