using Multiplayer.Common;

namespace Tests;

internal static class TestServerHelpers
{
    // The issuer's upload through the real handler, which ends the join point and writes it.
    public static void CompleteJoinPoint(MultiplayerServer server, ServerPlayer issuer) =>
        CompleteJoinPoint(server, issuer, [9]);

    // The same upload with the given bytes as the saved game, for the world size events.
    public static void CompleteJoinPoint(MultiplayerServer server, ServerPlayer issuer, byte[] savedGame)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(0);
        writer.WritePrefixedBytes(savedGame);
        writer.WritePrefixedBytes([]);
        ((ServerPlayingState)issuer.conn.StateObj!).HandleWorldDataUpload(new ByteReader(writer.ToArray()));
    }
}
