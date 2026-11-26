using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

/// <summary>
/// Item 4 part 3: a standalone server with a written join point, the offline colony rules and the quit limiter. Ann is
/// the only player and the only member of faction 14, which claims maps 6 and 7. The loaded tick has passed.
/// </summary>
public sealed class LeaveFixture : IDisposable
{
    private static readonly DateTime Clock = new(2026, 11, 22, 10, 0, 0, DateTimeKind.Utc);

    private readonly TempDataDir dir;

    public MultiplayerServer Server { get; }
    public OfflinePolicy Policy { get; }
    public JoinPointRequestLimiter Limiter { get; }
    public ServerPlayer Ann { get; }
    public List<string> Info { get; } = [];

    public LeaveFixture(bool holdMaps = true, bool? async = true)
    {
        dir = new TempDataDir();
        ServerLog.info = Info.Add;
        ServerLog.error = Info.Add;

        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        Server = TestServers.Standalone(dir.Path);
        Server.serverTimePerTick = 16;
        Server.worldData.savedGame = [1];
        Server.worldData.sessionData = [2];
        Server.worldData.mapData[6] = [6];
        Server.worldData.mapData[7] = [7];
        Server.worldData.mapCmds[ScheduledCommand.Global] = [];
        Server.worldData.mapCmds[6] = [];
        Server.worldData.mapCmds[7] = [];
        Server.persistence!.WriteJoinPoint(Server.worldData, 0);

        LagFixtures.Attach(Server);
        LagFixtures.SetLag(Server, new LagSettings { HoldMaps = holdMaps });
        var memory = new FactionMemory(Server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ann", "ann", 14, "test");
        Server.factionMemory = memory;

        var owners = MapOwnership.Load(saved, () => Clock, () => 8);
        owners.Claim(6, 14, "ann", 0);
        owners.Claim(7, 14, "ann", 0);

        Ann = AccountTestPlayers.AddPlaying(Server, "ann");
        Ann.frameTime = 16.6f;
        Send(Ann, Opinion(30));

        Limiter = new JoinPointRequestLimiter(Server);
        Server.joinPointLimiter = Limiter;
        Server.EverySecond += Limiter.OnSecond;
        Server.events.Raised += Limiter.OnEvent;

        Policy = LagFixtures.AttachOffline(Server, owners, async);
        Tick(); // the loaded tick passes
    }

    /// <summary>One clock step with ann close and the frame time spent.</summary>
    public void Tick()
    {
        Ann.ticksBehind = 0;
        Ann.ticksBehindReceivedAt = Server.gameTimer;
        Server.realTime = 100;
        Server.ClockStep();
    }

    /// <summary>
    /// The issuer's upload ends the running join point. The upload holds maps 6 and 7, as a real one does: an upload
    /// without them would drop both maps from the stored world, and their claims with them.
    /// </summary>
    public void CompleteJoinPoint(ServerPlayer issuer)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(2);
        foreach (var map in new[] { 6, 7 })
        {
            writer.WriteInt32(map);
            writer.WritePrefixedBytes([(byte)map]);
        }
        writer.WritePrefixedBytes([9]);
        writer.WritePrefixedBytes([]);
        State(issuer).HandleWorldDataUpload(new ByteReader(writer.ToArray()));
    }

    public void Pass(int seconds)
    {
        for (var i = 0; i < seconds; i++) Server.RaiseEverySecond();
    }

    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;

    public void Request(ServerPlayer p, JoinPointRequestReason reason = JoinPointRequestReason.Quit) =>
        State(p).HandleAutosaving(new ClientAutosavingPacket(reason));

    public IReadOnlyList<ServerQuitSavePacket> Answers(ServerPlayer p) => AccountTestPlayers.Conn(p).QuitSavePackets;

    public QuitSaveAnswer[] Kinds(ServerPlayer p) => Answers(p).Select(a => a.answer).ToArray();

    private static ScheduledCommand Parse(byte[] raw) => ScheduledCommand.Deserialize(new ByteReader(raw));

    /// <summary>The MapTimeSpeed commands of the map's command list.</summary>
    public List<ScheduledCommand> Pauses(int mapId)
    {
        if (!Server.worldData.mapCmds.TryGetValue(mapId, out var list)) return [];
        return list.Select(Parse).Where(c => c.type == CommandType.MapTimeSpeed).ToList();
    }

    public void Dispose()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }
}
