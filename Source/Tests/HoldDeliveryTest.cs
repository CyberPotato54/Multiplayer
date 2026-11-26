using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HoldDeliveryTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private MapOwnership owners = null!;
    private ServerPlayer ann = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server = TestServers.Standalone(dir.Path);
        server.serverTimePerTick = 16;
        LagFixtures.Attach(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private OfflinePolicy Build(int reassertSeconds = 0, bool? async = true)
    {
        LagFixtures.SetLag(server, new LagSettings { HoldMaps = true, ReassertSeconds = reassertSeconds });
        var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "ann", 14, "test");
        memory.AddMember("ben", "ben", 17, "test");
        server.factionMemory = memory;

        owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Claim(6, 17, "ben", 0);
        owners.Claim(7, 17, "ben", 0);
        owners.Claim(8, 17, "ben", 0);
        foreach (var m in new[] { 6, 7, 8 }) server.worldData.mapData[m] = [1];

        ann = AccountTestPlayers.AddPlaying(server, "ann");
        ann.frameTime = 16.6f;
        return LagFixtures.AttachOffline(server, owners, async);
    }

    private void Tick()
    {
        ann.ticksBehind = 0;
        ann.ticksBehindReceivedAt = server.gameTimer;
        server.realTime = 100;
        server.ClockStep();
    }

    private static ScheduledCommand Parse(byte[] raw) => ScheduledCommand.Deserialize(new ByteReader(raw));

    private List<ScheduledCommand> Pauses(int mapId)
    {
        if (!server.worldData.mapCmds.TryGetValue(mapId, out var list)) return [];
        return list.Select(Parse).Where(c => c.type == CommandType.MapTimeSpeed).ToList();
    }

    private int AllPauses() => Pauses(6).Count + Pauses(7).Count + Pauses(8).Count;

    private int Count425(string suffix) =>
        info.Count(l => l.StartsWith("Offline: sent a pause for map ") && l.EndsWith(suffix));

    private void Designator(int mapId) => server.commands.Send(CommandType.Designator, 14, mapId, [1], ann);

    [Test]
    public void ThreeMaps_ThreePauses_InThreeTicks()
    {
        Build();
        Tick(); // the loaded tick passes
        var start = server.gameTimer;
        for (var i = 0; i < 3; i++)
        {
            Tick();
            var map = 6 + i;
            var p = Pauses(map);
            Assert.That(p, Has.Count.EqualTo(1), $"map {map}");
            Assert.That(p[0].ticks, Is.EqualTo(start + i));
            Assert.That(p[0].data, Is.EqualTo(new byte[] { 0 }));
            Assert.That(p[0].factionId, Is.EqualTo(ScheduledCommand.NoFaction));
            Assert.That(p[0].playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
        }

        Assert.That(Count425("(start)."), Is.EqualTo(3));
        Tick();
        Assert.That(AllPauses(), Is.EqualTo(3));
    }

    [Test]
    public void Reassert_L425_IsDetail()
    {
        var policy = Build(5);
        for (var i = 0; i < 6; i++) Tick();
        info.Clear();
        using var detail = new DetailCapture();
        for (var s = 0; s < 5; s++) server.RaiseEverySecond();
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7, 8 }));
        for (var i = 0; i < 4; i++) Tick();
        Assert.That(detail.Lines.Count(l => l.StartsWith("Offline: sent a pause for map ") && l.EndsWith("(reassert).")),
            Is.EqualTo(3));
        Assert.That(info.Count(l => l.Contains("(reassert)")), Is.EqualTo(0));
    }

    [Test]
    public void ReassertZero_NewlyHeldMap_GetsItsPause()
    {
        var policy = Build(0);
        for (var i = 0; i < 6; i++) Tick();
        owners.Assign(9, 17, "console", 0);
        server.worldData.mapData[9] = [1];
        policy.Reconcile("assign");
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 9 }));
        info.Clear();
        Tick();
        Assert.That(Pauses(9), Has.Count.EqualTo(1));
        Assert.That(Count425("(hold)."), Is.EqualTo(1));
        Assert.That(policy.PendingMaps, Is.Empty);
    }

    [Test]
    public void NoOtherCommand_SharesAPauseTick()
    {
        Build();
        for (var i = 0; i < 12; i++)
        {
            if (i % 2 == 1) Designator(6);
            Tick();
        }

        var others = server.worldData.mapCmds.Values.SelectMany(l => l).Select(Parse)
            .Where(c => c.type != CommandType.MapTimeSpeed).Select(c => c.ticks).ToHashSet();
        var pauseTicks = server.worldData.mapCmds.Values.SelectMany(l => l).Select(Parse)
            .Where(c => c.type == CommandType.MapTimeSpeed).Select(c => c.ticks).ToList();
        Assert.That(pauseTicks, Has.Count.EqualTo(3));
        Assert.That(pauseTicks.Any(t => others.Contains(t)), Is.False);
    }

    [Test]
    public void NoPause_InTheLoadedTick()
    {
        Build();
        Assert.That(server.gameTimer, Is.EqualTo(server.startingTimer));
        Tick();
        Assert.That(AllPauses(), Is.EqualTo(0));
    }

    [Test]
    public void BusyTick_IsPassedOver()
    {
        Build();
        Tick();
        Designator(6);
        Tick();
        Assert.That(Pauses(6), Is.Empty);
        Tick();
        Assert.That(Pauses(6), Has.Count.EqualTo(1));
    }

    [Test]
    public void PassedOver300Ticks_SentAsTheLastCommandOfItsTick()
    {
        Build();
        Tick();
        for (var i = 0; i < OfflinePolicy.PassOverTicks; i++)
        {
            Designator(6);
            Tick();
        }

        Assert.That(Pauses(6), Is.Empty);
        Designator(6);
        var tick = server.gameTimer;
        Tick();
        var p = Pauses(6);
        Assert.That(p, Has.Count.EqualTo(1));
        Assert.That(p[0].ticks, Is.EqualTo(tick));
        var list = server.worldData.mapCmds[6];
        Assert.That(Parse(list[^1]).type, Is.EqualTo(CommandType.MapTimeSpeed));
        Assert.That(info.Any(l => l.StartsWith("Offline: the pause for map 6 waited 300 ticks")), Is.True);
    }

    [Test]
    public void ThreeMapsPassedOver_AllSentWithin300TicksOfTheirStart()
    {
        Build();
        Tick();
        var first = server.gameTimer + 1;
        var sentAt = new Dictionary<int, int>();
        for (var i = 0; i < OfflinePolicy.PassOverTicks + 3; i++)
        {
            Designator(6);
            var tick = server.gameTimer;
            Tick();
            foreach (var m in new[] { 6, 7, 8 })
                if (Pauses(m).Count == 1 && !sentAt.ContainsKey(m))
                {
                    sentAt[m] = tick;
                    Assert.That(Parse(server.worldData.mapCmds[m][^1]).type, Is.EqualTo(CommandType.MapTimeSpeed), $"map {m}");
                }
        }

        Assert.That(sentAt.Keys, Is.EquivalentTo(new[] { 6, 7, 8 }));
        foreach (var m in new[] { 6, 7, 8 })
        {
            Assert.That(sentAt[m], Is.LessThanOrEqualTo(first + OfflinePolicy.PassOverTicks + 2), $"map {m}");
        }

        Assert.That(info.Count(l => l.Contains(" waited ")), Is.EqualTo(3));
    }

    [Test]
    public void NobodyPlaying_SendsNothing_AndTheClockStands()
    {
        Build();
        server.playerManager.SetDisconnected(ann.conn, MpDisconnectReason.ClientLeft);
        var t = server.gameTimer;
        for (var i = 0; i < 5; i++)
        {
            server.realTime = 100;
            server.ClockStep();
        }

        Assert.That(server.gameTimer, Is.EqualTo(t));
        Assert.That(AllPauses(), Is.EqualTo(0));
    }

    [Test]
    public void Reassert_AddsHeldMapsOncePerInterval()
    {
        var policy = Build(5);
        for (var i = 0; i < 6; i++) Tick();
        Assert.That(policy.PendingMaps, Is.Empty);
        for (var s = 0; s < 4; s++) server.RaiseEverySecond();
        Assert.That(policy.PendingMaps, Is.Empty);
        server.RaiseEverySecond();
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7, 8 }));
        for (var s = 0; s < 4; s++) server.RaiseEverySecond();
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7, 8 }));
    }

    [Test]
    public void NotLive_GetsNoPause_UntilAPlayersCommand()
    {
        var policy = Build();
        for (var i = 0; i < 6; i++) Tick();
        owners.Assign(9, 17, "console", 0);
        policy.Reconcile("assign");
        for (var i = 0; i < 3; i++) Tick();
        Assert.That(Pauses(9), Is.Empty);
        Designator(9);
        Tick();
        Tick();
        Assert.That(Pauses(9), Has.Count.EqualTo(1));
    }

    [Test]
    public void TimeControlPacket_CountsThePause()
    {
        Build();
        Tick();
        Tick();
        Assert.That(AllPauses(), Is.EqualTo(1));
        Assert.That(server.sentCmdsSnapshot, Is.EqualTo(server.commands.SentCmds));
    }

    [Test]
    public void Pause_ForAMapWithoutAList_IsStoredAndWritten()
    {
        Build();
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        Assert.That(server.worldData.mapCmds.ContainsKey(6), Is.False);
        for (var i = 0; i < 3; i++) Tick();
        Assert.That(server.worldData.mapCmds[6], Has.Count.EqualTo(1));
        server.PersistCommandLog("stop");
        var file = Path.Combine(saved, "maps", "6_cmds.dat");
        Assert.That(File.Exists(file), Is.True);
        Assert.That(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(file)), Has.Count.EqualTo(1));
    }

    [Test]
    public void PendingDrains_ThenTheColonyIsAttended()
    {
        var policy = Build();
        var ben = AccountTestPlayers.AddPlaying(server, "ben");
        server.playerManager.SetDisconnected(ben.conn, MpDisconnectReason.ClientLeft);
        Assert.That(policy.PendingMaps, Is.EqualTo(new[] { 6, 7, 8 }));
        var back = AccountTestPlayers.AddPlaying(server, "ben");
        server.RaiseEverySecond();
        Assert.That(policy.IsAttended(17), Is.False);
        for (var i = 0; i < 6; i++) Tick();
        Assert.That(policy.PendingMaps, Is.Empty);
        server.RaiseEverySecond();
        Assert.That(policy.IsAttended(17), Is.True);
        Assert.That(back.Username, Is.EqualTo("ben"));
    }

    [Test]
    public void Hosted_NeverCallsThePolicy()
    {
        var hosted = TestServers.Hosted("host");
        var p = TestServers.AddPlayingPlayer(hosted, "host");
        p.frameTime = 16.6f;
        for (var i = 0; i < 10; i++)
        {
            p.ticksBehind = 0;
            p.ticksBehindReceivedAt = hosted.gameTimer;
            hosted.realTime = 100;
            hosted.ClockStep();
        }

        Assert.That(hosted.commands.SentCmds, Is.EqualTo(0));
        Assert.That(hosted.gameTimer, Is.GreaterThan(0));
    }
}
