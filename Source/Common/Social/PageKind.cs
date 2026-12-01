namespace Multiplayer.Common.Social;

/// <summary>
/// The pages a player can ask the server for with <c>ClientPageRequestPacket</c>. The value is the byte on the wire, so a
/// kind is only ever added with a new number, and a number is never reused.
/// </summary>
public enum PageKind : byte
{
    Board = 1,
    Chronicle = 2,
    Summary = 3
}
