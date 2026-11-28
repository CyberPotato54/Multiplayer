namespace Multiplayer.Common.Networking.Packet;

/// <summary>
/// The name a game sends to a server that asks for no password. A server with a password or accounts takes
/// Client_LoginStart instead, so no password travels in this packet.
/// </summary>
[PacketDefinition(Packets.Client_Username)]
public record struct ClientUsernamePacket(string username) : IPacket
{
    public string username = username;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref username);
    }
}
