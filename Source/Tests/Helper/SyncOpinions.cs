using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

public static class SyncOpinions
{
    // startTick as given; commands [5]; world [world]; one map (id 0) with [7]; traces [11, 12]; not simulating;
    // RoundModeEnum.ToNearest.
    public static SyncOpinion Opinion(int startTick, uint world = 1) => new()
    {
        startTick = startTick,
        commandRandomStates = [5],
        worldRandomStates = [world],
        mapRandomStates = [new MapRandomState { mapId = 0, randomStates = [7] }],
        traceHashes = [11, 12],
        simulating = false,
        roundMode = RoundModeEnum.ToNearest
    };

    public static byte[] Raw(SyncOpinion opinion) => new ClientSyncInfoPacket { SyncOpinion = opinion }.rawSyncOpinion;

    public static void Send(ServerPlayer from, SyncOpinion opinion) =>
        ((ServerPlayingState)from.conn.StateObj!).HandleDesyncCheck(new ClientSyncInfoPacket { SyncOpinion = opinion });
}
