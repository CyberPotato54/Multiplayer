using System.Collections.Generic;
using Multiplayer.Common;

namespace Multiplayer.Client;

public record GameDataSnapshot(
    int CachedAtTime,
    byte[] GameData,
    byte[] SessionData,
    Dictionary<int, byte[]> MapData,
    Dictionary<int, List<ScheduledCommand>> MapCmds, // Global cmds are -1, this is mutated by MultiplayerSession.ScheduleCommand
    // The world's faction ids and id counter at the snapshot, for the tail of the join point upload. Null when this
    // snapshot has none (a replay, a joiner's copy) or the counter could not be read.
    List<(int Id, bool IsPlayer)> Factions = null,
    int NextFactionId = -1
);
