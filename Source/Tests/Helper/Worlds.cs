using Multiplayer.Common;

namespace Tests;

public static class Worlds
{
    public static readonly DateTime Now = new(2026, 11, 14, 20, 30, 15, DateTimeKind.Utc);

    // A Sync command, as StopPersistenceTest's Cmd.
    public static byte[] Cmd(int tick, int mapId = ScheduledCommand.Global) =>
        ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Sync, tick, 0, mapId, 1, []));

    // Standalone server on dataDir with persistence; UtcNow = () => Now; in memory world [1,2,3], session [4],
    // maps 0 -> [10] and 3 -> [13]; mapCmds: -1 -> [Cmd(100)], 0 -> [Cmd(99, 0)], 3 -> []; gameTimer 100.
    // The map command sits at tick 99, so TryStartJoinPointCreation (which advances the timer by one when a map list
    // holds a command at or after gameTimer) does not move the tick.
    public static MultiplayerServer Server(string dataDir)
    {
        var server = TestServers.Standalone(dataDir);
        server.UtcNow = () => Now;
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4];
        server.worldData.mapData[0] = [10];
        server.worldData.mapData[3] = [13];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(100)];
        server.worldData.mapCmds[0] = [Cmd(99, 0)];
        server.worldData.mapCmds[3] = [];
        server.gameTimer = 100;
        return server;
    }

    // Saved/ for that world: WriteJoinPoint at 100, then Cmd(150) and WriteCommandLog at 150.
    public static void Seed(MultiplayerServer server)
    {
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.worldData.mapCmds[ScheduledCommand.Global].Add(Cmd(150));
        server.persistence.WriteCommandLog(server.worldData, 150);
    }

    // Server + Seed + a history (index loaded, FreeBytes = _ => free) set as server.history.
    public static MultiplayerServer WithHistory(string dataDir, long? free = null)
    {
        var server = Server(dataDir);
        Seed(server);
        server.history = Generations.History(server, dataDir, free);
        return server;
    }

    // TryStartJoinPointCreation(true, issuer), one Cmd at gameTimer, then the issuer's upload through
    // HandleWorldDataUpload. D13: asserts that the tick it got equals the fixture's tick.
    public static void JoinPoint(MultiplayerServer server, ServerPlayer issuer, byte[] world,
        params (int Id, byte[] Data)[] maps) => JoinPointLabelled(server, issuer, "", world, maps);

    // JoinPoint for a named checkpoint: the label travels through TryStartJoinPointCreation.
    public static void JoinPointLabelled(MultiplayerServer server, ServerPlayer issuer, string label, byte[] world,
        params (int Id, byte[] Data)[] maps)
    {
        var tick = server.gameTimer;
        if (!server.worldData.TryStartJoinPointCreation(true, issuer, label: label))
            throw new InvalidOperationException("the join point did not start");
        if (server.gameTimer != tick)
            throw new InvalidOperationException($"Join point moved from tick {tick} to {server.gameTimer}");
        server.worldData.tmpMapCmds!.GetOrAddNew(ScheduledCommand.Global).Add(Cmd(server.gameTimer));
        ((ServerPlayingState)issuer.conn.StateObj!).HandleWorldDataUpload(new ByteReader(Upload(world, [4], maps)));
    }

    // The body of a world upload, as JoinPointIssuerTest.Upload writes it.
    public static byte[] Upload(byte[] world, byte[] session, params (int Id, byte[] Data)[] maps)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(maps.Length);
        foreach (var (id, data) in maps)
        {
            writer.WriteInt32(id);
            writer.WritePrefixedBytes(data);
        }
        writer.WritePrefixedBytes(world);
        writer.WritePrefixedBytes(session);
        return writer.ToArray();
    }

    // Relative path -> bytes, '/' separators.
    public static Dictionary<string, byte[]> Snapshot(string dir)
    {
        var result = new Dictionary<string, byte[]>();
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            result[file.Substring(dir.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace(Path.DirectorySeparatorChar, '/')] =
                File.ReadAllBytes(file);
        return result;
    }
}
