namespace Multiplayer.Common;

public enum CommandType : byte
{
    // Global scope
    GlobalTimeSpeed,
    TimeSpeedVote,
    PauseAll,
    CreateJoinPoint,
    InitPlayerData,

    // Mixed scope
    Sync,
    DebugTools,

    // Map scope
    MapTimeSpeed,
    Designator,
    PlayerCount,

    // Global scope, server only: allowUnsafeActions, one byte (1 allowed, 0 not).
    UnsafeActions,

    // Global scope, server only: the table of sitting players, a count then pairs of player id and faction id
    Sitters,
}
