using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HistoryCommandsTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder recorder = null!;
    private ServerPlayer dylan = null!, anna = null!, alice = null!;

    private sealed class NamedConsole : RecordingChatSource, INamedChatSource
    {
        public string SourceName => "control";
    }

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        history = server.history!;
        server.running = true;
        console = new PrivateRecordingChatSource();
        dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);
        alice = TestServers.AddPlayingPlayer(server, "alice");
        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));
        recorder = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string RequestPath => Path.Combine(dir.Path, "restore.request");

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    // Seqs 1 to 3 at ticks 100, 200 and 300, issued by alice; the world then stands at tick 400.
    private void ThreeJoinPoints()
    {
        for (var i = 1; i <= 3; i++)
        {
            server.gameTimer = 100 * i;
            Worlds.JoinPoint(server, alice, [(byte)(20 + i), 21, 22], (0, [30]));
        }
        server.gameTimer = 400;
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 3, 2, 1 }));
    }

    private GenerationInfo Gen(int seq) => history.List().Single(g => g.Seq == seq);

    private int Announcements() => Chat(dylan).Count(m => m.StartsWith("[Server] rolling back to the save of "));

    // ---- saves ----

    [Test]
    public void Saves_ListsNewestFirst_TenPerPage_WithFlags_AndNoStagedGeneration()
    {
        for (var seq = 1; seq <= 12; seq++)
            Generations.Write(dir.Path, seq, Worlds.Now.AddMinutes(seq), staged: seq == 12,
                issuerState: seq == 11 ? "diverged" : "", modsHash: seq == 10 ? "abc" : "");
        history.LoadIndex();

        Run(console, "saves");

        Assert.That(console.Messages, Has.Count.EqualTo(12));
        Assert.That(console.Messages[0], Is.EqualTo("Saves: 11 generations, 0 MiB of 2048 MiB. Page 1 of 2."));
        Assert.That(console.Messages[1], Is.EqualTo("11  2026-11-14 20:41 UTC  tick 100  0.0 MiB  joinpoint  -  R !"));
        Assert.That(console.Messages[2], Does.EndWith("  joinpoint  -  R M"));
        Assert.That(console.Messages[3], Does.StartWith("9  ").And.EndWith("  joinpoint  -  R"));
        Assert.That(console.Messages[10], Does.StartWith("2  "));
        Assert.That(console.Messages[11],
            Is.EqualTo("Flags: R recent, H hourly, D daily, P restore point, K checkpoint, A auto-kept, ! issuer differed from the desync reference, M other mods."));

        console.Messages.Clear();
        Run(console, "saves 2");
        Assert.That(console.Messages, Has.Count.EqualTo(3));
        Assert.That(console.Messages[0], Is.EqualTo("Saves: 11 generations, 0 MiB of 2048 MiB. Page 2 of 2."));
        Assert.That(console.Messages[1], Does.StartWith("1  ").And.EndWith("  joinpoint  -  H D"));

        Run(console, "saves 3");
        Assert.That(console.Failures[^1], Is.EqualTo("Page 3 is out of range. Last page is 2."));
        Run(console, "saves x");
        Assert.That(console.Failures[^1], Is.EqualTo("Usage: saves [page] | saves export [n|latest|label]"));
    }

    // ---- rollback ----

    [Test]
    public void Rollback_Preview_ChangesNothing()
    {
        ThreeJoinPoints();
        var before = Worlds.Snapshot(dir.Path);
        var g = Gen(2);
        Assert.That(g.Issuer, Is.Not.Empty);

        Run(console, "rollback 2");

        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            $"Generation 2 ({g.Id}): {HistoryText.Utc(g.CreatedUtc)}, tick 200, {HistoryText.MiB1(g.Bytes)} MiB, issuer {g.Issuer}.",
            "A rollback discards 200 ticks of play and disconnects everyone. The state of now is kept as a new generation.",
            "Back to the save of 2026-11-14 20:30 UTC, 0 game days and 0 hours of play before now (0 hours of real time).",
            "Accounts, notes and mail are not rolled back.",
            "To do it, send: rollback 2 confirm",
        }));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(Worlds.Snapshot(dir.Path).Keys, Is.EquivalentTo(before.Keys));
        Assert.That(server.running, Is.True);
        Assert.That(console.Failures, Is.Empty);
    }

    [Test]
    public void Rollback_ToANewerGeneration_Confirm_AnnouncesForward()
    {
        ThreeJoinPoints();
        Generations.Write(dir.Path, 7, Worlds.Now.AddHours(1), kind: "prerestore", tick: 160_400);
        history.LoadIndex();

        Run(dylan, "rollback 7 confirm");

        var g = Gen(7);
        Assert.That(Chat(dylan), Does.Contain($"[Server] rolling back to the save of {HistoryText.Utc(g.CreatedUtc)}, asked by dylan. " +
                                              "The world moves forward 2 game days 16 hours. The server restarts now."));
        Assert.That(recorder.Events.Single(e => e.Kind == "rollback.requested").Data["lostTicks"], Is.EqualTo("-160000"));
    }

    [Test]
    public void Rollback_DashDashPreview_PrintsTheSameLines_AndWritesNoRequest()
    {
        ThreeJoinPoints();
        Run(console, "rollback 2");
        var plain = console.Messages.ToList();
        console.Messages.Clear();

        Run(console, "rollback 2 --preview");

        Assert.That(console.Messages, Is.EqualTo(plain));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(server.running, Is.True);
    }

    private static byte[] GzMap(int mapTicks)
    {
        using var raw = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(raw, System.IO.Compression.CompressionLevel.Optimal, true))
        {
            var xml = System.Text.Encoding.UTF8.GetBytes(
                $"<li><uniqueID>12</uniqueID><mpAsyncTime><mapTicks>{mapTicks}</mapTicks></mpAsyncTime><things/></li>");
            gz.Write(xml, 0, xml.Length);
        }
        return raw.ToArray();
    }

    // The per-colony lines read the stored map file of the target and the map array in memory, at the real element path.
    [Test]
    public void Rollback_Preview_ReadsTheColonyClocksFromRealStoredMapFiles()
    {
        ThreeJoinPoints();
        var files = new Dictionary<string, byte[]> { ["world.dat"] = [1], ["maps/12.dat"] = GzMap(1000), ["maps/13.dat"] = GzMap(5000) };
        Generations.Write(dir.Path, 8, Worlds.Now.AddHours(1), files: files, tick: 100);
        history.LoadIndex();
        server.worldData.mapData[12] = GzMap(61_000);          // a day and 1000 ticks more than the stored one
        server.worldData.mapData[13] = [1, 2, 3];              // not gzip: cannot be read
        LagFixtures.Attach(server);
        var owners = MapOwnership.Load(Path.Combine(dir.Path, "Owners"), () => Worlds.Now, () => 8);
        owners.Claim(12, 17, "ben", 0);
        owners.Claim(13, 18, "cid", 0);
        LagFixtures.AttachOffline(server, owners, true);

        Run(console, "rollback 8");

        Assert.That(console.Messages, Does.Contain("Colony 17 (no members): loses 1 game days 0 hours."));
        Assert.That(console.Messages, Does.Contain("Colony 18 (no members): cannot be read."));
        Assert.That(console.Failures, Is.Empty);
    }

    [Test]
    public void Rollback_Preview_NamesTheJoinersFromTheJournal()
    {
        ThreeJoinPoints();
        server.joinersSince = _ => (new[] { "alice", "bob" }, true);

        Run(console, "rollback 2");

        Assert.That(console.Messages, Does.Contain("Players who joined since that save: alice and bob."));
    }

    [Test]
    public void Rollback_Confirm_WritesTheRequest_Announces_RaisesAndStops()
    {
        ThreeJoinPoints();
        var g = Gen(2);

        Run(dylan, "rollback 2 confirm");

        var request = StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _)!;
        Assert.That(request.Id, Is.EqualTo(g.Id));
        Assert.That(request.RequestedBy, Is.EqualTo("dylan"));
        Assert.That(request.Source, Is.EqualTo("command"));
        Assert.That(info, Does.Contain($"Rollback: dylan asked for generation {g.Id} (tick 200). The server stops now and applies it at the next start."));
        Assert.That(Chat(dylan), Does.Contain("Rollback to generation 2 is requested. The server stops now and applies it at the next start."));
        var announce = $"[Server] rolling back to the save of {HistoryText.Utc(g.CreatedUtc)}, asked by dylan. " +
                       "The world goes back 0 game days 0 hours. The server restarts now.";
        Assert.That(Chat(dylan), Does.Contain(announce));
        Assert.That(Chat(anna), Does.Contain(announce));
        var ev = recorder.Events.Single(e => e.Kind == "rollback.requested");
        Assert.That(ev.Player, Is.EqualTo("dylan"));
        Assert.That(ev.Data["generation"], Is.EqualTo(g.Id));
        Assert.That(ev.Data["tick"], Is.EqualTo("200"));
        Assert.That(ev.Data["lostTicks"], Is.EqualTo("200"));
        Assert.That(ev.Text, Is.EqualTo($"Rolling back to the save of {HistoryText.Utc(g.CreatedUtc)}, asked by dylan. " +
                                        "The world goes back 0 game days 0 hours. The server restarts now."));
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void SecondConfirm_InTheSameLoopPass_IsRefused_AndAnnouncesNothing()
    {
        ThreeJoinPoints();
        Run(dylan, "rollback 2 confirm");
        Run(console, "rollback 3 confirm");

        Assert.That(console.Failures, Is.EqualTo(new[] { "A rollback is already requested." }));
        Assert.That(Announcements(), Is.EqualTo(1));
        Assert.That(recorder.Events.Count(e => e.Kind == "rollback.requested"), Is.EqualTo(1));
        Assert.That(StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _)!.Id, Is.EqualTo(Gen(2).Id));
    }

    [Test]
    public void Confirm_WithARequestFilePresent_IsRefused()
    {
        ThreeJoinPoints();
        history.RequestRestore(Gen(1), "someone", "command");

        Run(dylan, "rollback 2 confirm");

        Assert.That(Chat(dylan), Does.Contain("A rollback is already requested."));
        Assert.That(Announcements(), Is.EqualTo(0));
        Assert.That(recorder.Events.Any(e => e.Kind == "rollback.requested"), Is.False);
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void Confirm_WhenTheStateCannotBeKept_IsRefusedBeforeAnyoneIsDisconnected()
    {
        ThreeJoinPoints();
        history.FreeBytes = _ => HistoryLimits.MiB;

        Run(console, "rollback 2 confirm");

        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(console.Failures[0], Does.StartWith("The current state cannot be kept as a restore point: the data volume has 1 MiB free and the write needs "));
        Assert.That(console.Failures[0], Does.EndWith(". Let a player save, then try again."));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(Announcements(), Is.EqualTo(0));
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void Confirm_ForADamagedGeneration_IsRefused()
    {
        ThreeJoinPoints();
        var path = Path.Combine(dir.Path, "history", Gen(2).Id, "world.dat");
        var bytes = File.ReadAllBytes(path);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        Run(console, "rollback 2 confirm");

        Assert.That(console.Failures, Is.EqualTo(new[] { "Generation 2 cannot be used: world.dat has another SHA-256." }));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void NonAdmin_GetsNoPermission()
    {
        ThreeJoinPoints();

        Run(anna, "rollback 2 confirm");
        Run(anna, "saves");

        Assert.That(Chat(anna).Count(m => m.Contains("No permission")), Is.EqualTo(2));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(server.running, Is.True);
    }

    [Test]
    public void RollbackFromChatOff_RefusesAnAdmin_AndAllowsTheConsole()
    {
        ThreeJoinPoints();
        HistoryTestSettings.Change(server, s => s with { History = s.History with { RollbackFromChat = false } });

        Run(dylan, "rollback 2");
        Assert.That(Chat(dylan), Does.Contain("A rollback from chat is turned off on this server. Use the console."));

        Run(console, "rollback 2");
        Assert.That(console.Messages[^1], Is.EqualTo("To do it, send: rollback 2 confirm"));
        Run(console, "rollback 2 confirm");
        Assert.That(File.Exists(RequestPath), Is.True);
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void UnknownId_IsRefused()
    {
        ThreeJoinPoints();
        Run(console, "rollback 99");
        Assert.That(console.Failures, Is.EqualTo(new[] { "No generation \"99\". Use saves to list them." }));
    }

    [Test]
    public void UsageErrors_AreRefused()
    {
        ThreeJoinPoints();
        Run(console, "rollback");
        Run(console, "rollback 2 now");
        Run(console, "rollback 2 confirm extra");
        Run(console, "rollback 2 --preview confirm");
        Assert.That(console.Failures, Is.EqualTo(Enumerable.Repeat(OwnerSafetyTexts.PreviewUsage, 4)));
    }

    [Test]
    public void InBootstrapMode_ThereIsNoWorld()
    {
        ThreeJoinPoints();
        server.BootstrapMode = true;
        Run(console, "rollback 2");
        Assert.That(console.Failures, Is.EqualTo(new[] { "There is no world to roll back." }));

        server.BootstrapMode = false;
        server.worldData.savedGame = null;
        Run(console, "rollback 2");
        Assert.That(console.Failures, Has.Count.EqualTo(2));
    }

    [Test]
    public void OnAHostedServer_TheCommandsAreClosed()
    {
        TestServers.Hosted("host");
        var source = new PrivateRecordingChatSource();

        MultiplayerServer.instance!.HandleChatCommand(source, "saves");
        MultiplayerServer.instance.HandleChatCommand(source, "rollback 1");

        Assert.That(source.Messages, Is.EqualTo(new[] { "No permission", "No permission" }));
    }

    [Test]
    public void Rollback_ArgumentForms_ResolveTheSameGeneration()
    {
        ThreeJoinPoints();
        var g = Gen(2);
        Generations.Write(dir.Path, 1000000, Worlds.Now.AddHours(1));
        Generations.Write(dir.Path, 50, Worlds.Now.AddHours(1), staged: true);
        history.LoadIndex();

        foreach (var arg in new[] { "02", g.Id })
        {
            console.Messages.Clear();
            Run(console, "rollback " + arg);
            Assert.That(console.Messages[0], Does.StartWith($"Generation 2 ({g.Id}): "));
        }

        console.Messages.Clear();
        Run(console, "rollback 1000000");
        Assert.That(console.Messages[0], Does.StartWith("Generation 1000000 ("));

        console.Messages.Clear();
        Run(console, "rollback  2  CONFIRM");
        Assert.That(StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _)!.Id, Is.EqualTo(g.Id));

        File.Delete(RequestPath);
        server.running = true;
        console.Failures.Clear();
        Run(console, "rollback -5");
        Run(console, "rollback abc");
        Run(console, "rollback 50");
        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "No generation \"-5\". Use saves to list them.",
            "No generation \"abc\". Use saves to list them.",
            "No generation \"50\". Use saves to list them.",
        }));
    }

    [Test]
    public void Rollback_ToALaterGeneration_SaysForward()
    {
        ThreeJoinPoints();
        Generations.Write(dir.Path, 7, Worlds.Now.AddHours(1), kind: "prerestore", tick: 9999);
        history.LoadIndex();

        Run(console, "rollback 7");

        Assert.That(console.Messages[0], Does.EndWith("kind prerestore."));
        Assert.That(console.Messages[1], Is.EqualTo(
            "A rollback moves the world forward to tick 9999 and disconnects everyone. The state of now is kept as a new generation."));
    }

    [Test]
    public void Rollback_Preview_NamesAChangedModReference()
    {
        ThreeJoinPoints();
        Generations.Write(dir.Path, 8, Worlds.Now.AddHours(1), modsHash: "abc");
        history.LoadIndex();

        Run(console, "rollback 8");

        Assert.That(console.Messages, Does.Contain("The mod reference has changed since this generation was written."));
    }

    [Test]
    public void ControlSource_IsNamedByItsSourceName()
    {
        ThreeJoinPoints();
        var control = new NamedConsole();
        var g = Gen(2);

        Run(control, "rollback 2 confirm");

        Assert.That(info, Does.Contain($"Rollback: control asked for generation {g.Id} (tick 200). The server stops now and applies it at the next start."));
        Assert.That(Chat(dylan), Does.Contain($"[Server] rolling back to the save of {HistoryText.Utc(g.CreatedUtc)}, asked by control. " +
                                     "The world goes back 0 game days 0 hours. The server restarts now."));
        Assert.That(StandaloneHistory.ParseRequest(File.ReadAllBytes(RequestPath), out _)!.RequestedBy, Is.EqualTo("control"));
        Assert.That(recorder.Events.Single(e => e.Kind == "rollback.requested").Player, Is.Null);
    }

    // ---- F3 of i1-verify-probe-r1.md: the generation restore.request names stays until the start applies it ----

    private void Retention(int keepRecent) =>
        HistoryTestSettings.Change(server, s => s with
        {
            History = s.History with { KeepRecent = keepRecent, KeepHourly = 0, KeepDaily = 0, MinFreeMiB = 0 },
        });

    private int FilesIn(string id) =>
        Directory.GetFiles(Path.Combine(dir.Path, "history", id), "*", SearchOption.AllDirectories).Length;

    // Probe S3. Join points 1 to 3 with two recent generations kept and no hourly or daily tier, so 1 has no tier once
    // 3 exists and goes after the next successful write. The first Saved/ world file of 3 fails, so its marker stays,
    // its tier pass never runs and 1 is still listed. "rollback 1 confirm" passes its checks. The stop's command log
    // save first retries the join point from 3, and that retry's tier pass leaves 1 alone while restore.request names
    // it, as the start's prerestore copy does for its target (c7e31be). The start then applies the rollback.
    [Test]
    public void TheStopsRetry_KeepsTheGenerationRestoreRequestNames_AndTheStartAppliesIt()
    {
        Retention(2);
        server.gameTimer = 100;
        Worlds.JoinPoint(server, alice, [21, 21, 22], (0, [30]));
        server.gameTimer = 200;
        Worlds.JoinPoint(server, alice, [22, 21, 22], (0, [30]));
        var first = Gen(1);
        // A store writes each file of the set, then generation.toml, then renames the directory; the marker and the
        // first Saved/ world file follow.
        var storeOps = FilesIn(Gen(2).Id) + 1;
        server.gameTimer = 300;
        history.Files.FailOnly = history.Files.Operations + storeOps + 2;
        Worlds.JoinPoint(server, alice, [23, 21, 22], (0, [30]));
        history.Files.FailOnly = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 3, 2, 1 }));
        Assert.That(Gen(1).Tiers, Is.EqualTo(""));

        Run(console, "rollback 1 confirm");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(server.running, Is.False);

        Assert.That(server.PersistCommandLog("stop"), Is.True);
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "history", first.Id)), Is.True, "after the stop");

        MultiplayerServer.instance = null;
        var started = Generations.Start(dir.Path);
        Assert.That(info, Does.Contain($"Rollback: applied generation {first.Id}. The world is at tick 100."));
        Assert.That(started.Server.worldData.savedGame, Is.EqualTo(new byte[] { 21, 21, 22 }));
        Assert.That(File.Exists(RequestPath), Is.False);
    }

    // The room run of a store keeps the requested generation too: under room that only deleting it could make, the
    // write is refused (H7) and the generation stays.
    [Test]
    public void TheRoomRun_KeepsTheGenerationRestoreRequestNames()
    {
        Retention(2);
        server.gameTimer = 100;
        Worlds.JoinPoint(server, alice, [21, 21, 22], (0, [30]));
        var first = Gen(1);
        history.RequestRestore(first, "console", "command");
        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + first.Bytes;

        server.gameTimer = 200;
        Worlds.JoinPoint(server, alice, [22, 21, 22], (0, [30]));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { first.Id }));
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "history", first.Id)), Is.True);
    }

    // ---- CannotKeepCurrent ----

    [Test]
    public void CannotKeepCurrent_IsNullWithRoom_AndGivesThePlansReasonWithout()
    {
        ThreeJoinPoints();
        Assert.That(history.CannotKeepCurrent(server.worldData), Is.Null);

        history.FreeBytes = _ => HistoryLimits.MiB;
        Assert.That(history.CannotKeepCurrent(server.worldData), Does.StartWith("the data volume has 1 MiB free and the write needs "));
    }

    // T9 M1 of the plan 2 review. The start's prerestore copy keeps the rollback's target out of its plan (StoreCopy
    // with keepId), so it never deletes the target for room. The confirm's check planned with the target as a
    // candidate, so under room that only deleting the target made, the confirm passed, the server stopped and
    // disconnected everyone, and the start refused the request (it cannot keep the current state). The check now leaves
    // the target out too.
    [Test]
    public void Confirm_WhenOnlyDeletingTheTargetWouldMakeRoom_IsRefusedBeforeAnyoneIsDisconnected()
    {
        Retention(2);
        server.gameTimer = 100;
        Worlds.JoinPoint(server, alice, [21, 21, 22], (0, [30]));
        var first = Gen(1);
        server.gameTimer = 150;
        // The copy B of the state now needs free >= 2B + headroom: one byte short, unless generation 1 goes.
        var b = StandalonePersistence.JoinPointFiles(server.worldData, server.gameTimer).Files.Sum(f => (long)f.Data.LongLength) +
                GenerationSet.WalkOtherFiles(Path.Combine(dir.Path, "Saved"), new List<GenerationSet.LeftOut>())
                    .Sum(e => (long)e.Data.LongLength);
        Assert.That(first.Bytes, Is.GreaterThan(0));
        history.FreeBytes = _ => 2 * b + HistoryLimits.WriteHeadroomBytes - 1;

        Run(console, "rollback 1 confirm");

        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(console.Failures[0], Does.StartWith("The current state cannot be kept as a restore point: "));
        Assert.That(File.Exists(RequestPath), Is.False);
        Assert.That(Announcements(), Is.EqualTo(0));
        Assert.That(server.running, Is.True);
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { first.Id }));
    }
}
