namespace Multiplayer.Common;

public enum JoinPointRequestReason : byte
{
    Save = 1,
    WorldTravel = 2,
    Quit = 3,
    // A new colony asks for its own join point (A234, design 4.12).
    Created = 4,
}
