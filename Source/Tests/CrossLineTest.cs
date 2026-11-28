using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// T6a: the server's refusal of a client of the other game line, written for whichever line builds it. The values of
/// the other line come from GameLine and GameLines, so the same file runs on the 1.6 build and on the 1.7 build.
/// </summary>
[TestFixture]
public class CrossLineTest
{
    private const string Hint = "Ask the server owner for the group's mod build.";

    private static string Other => GameLine.Name == "1.6" ? "1.7" : "1.6";

    private static int OtherProtocol => GameLines.OffsetOf(Other)!.Value + (MpVersion.Protocol - GameLine.ProtocolOffset);

    private static string LineText =>
        $"This server runs RimWorld {GameLine.Name}, and your Multiplayer build is for RimWorld " +
        $"{Other}. Start RimWorld {GameLine.Name} with a Multiplayer build for {GameLine.Name} to join this server.";

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static CapturingConnection Refuse(MultiplayerServer server, int clientProtocol)
    {
        var conn = new CapturingConnection(null!);
        var player = server.playerManager.OnConnected(conn);
        player.conn.ChangeState(ConnectionStateEnum.ServerJoining);
        var p = new ClientProtocolPacket(clientProtocol).Serialize();
        player.HandleReceive(new ByteReader([(byte)p.id, .. p.data]), reliable: true);
        return conn;
    }

    private static (string Version, int Protocol) Goodbye(CapturingConnection conn)
    {
        Assert.That(conn.CloseReason, Is.EqualTo(MpDisconnectReason.Protocol));
        var reader = new ByteReader(conn.Goodbye!.Value.data);
        return (reader.ReadString(), reader.ReadInt32());
    }

    // A client of the other line is refused with the text that names both lines, on a hosted game and on a standalone
    // server, after the buildHint. The protocol in the goodbye is this server's own.
    [Test]
    public void AClientOfTheOtherLine_IsRefusedWithTheTwoLineText()
    {
        ServerLog.info = _ => { };
        var hosted = Goodbye(Refuse(TestServers.Hosted("host"), OtherProtocol));
        Assert.That(hosted.Version, Is.EqualTo($"{MpVersion.Version}\n{LineText}"));
        Assert.That(hosted.Protocol, Is.EqualTo(MpVersion.Protocol));
        MultiplayerServer.instance = null;

        var server = TestServers.Standalone();
        OpsToml.Apply(server, "[onboarding]\nbuildHint = \"" + Hint + "\"\n");
        var standalone = Goodbye(Refuse(server, OtherProtocol));
        Assert.That(standalone.Version, Is.EqualTo($"{MpVersion.Version}; {Hint}\n{LineText}"));
        Assert.That(standalone.Protocol, Is.EqualTo(MpVersion.Protocol));
    }

    // LiteNetLib 1.3.1 drops a disconnect's data when 9 + its length reaches the MTU (508; the fork sets no MTU), and
    // the data is the reason byte plus the version string and the protocol. The line text adds about 150 bytes to the
    // version string. The settings allow a buildHint of at most 120 printable ASCII characters, so the longest goodbye
    // stays well inside the limit. A later text on this path, or a wider hint rule, fails here first.
    [Test]
    public void TheLongestGoodbye_ToTheOtherLine_StaysWithinTheDisconnectDataLimit()
    {
        ServerLog.info = _ => { };
        var hint = new string('~', OpsSettings.MaxBuildHintLength);
        var server = TestServers.Standalone();
        OpsToml.Apply(server, "[onboarding]\nbuildHint = \"" + hint + "\"\n");
        var conn = Refuse(server, OtherProtocol);
        var data = conn.Goodbye!.Value.data;
        Assert.That(9 + 1 + data.Length, Is.LessThan(508 - 100), "the longest goodbye keeps a margin of 100 bytes");
        Assert.That(Goodbye(conn).Version, Is.EqualTo($"{MpVersion.Version}; {hint}\n{LineText}"));
        MultiplayerServer.instance = null;

        // The premise: a hint longer than the limit, or with a character outside printable ASCII, is refused.
        foreach (var bad in new[] { new string('x', OpsSettings.MaxBuildHintLength + 1), "\u4e2d", "\u2014", "\ud83d\ude00" })
        {
            Assert.That(() => OpsToml.Apply(TestServers.Standalone(), "[onboarding]\nbuildHint = \"" + bad + "\"\n"),
                NUnit.Framework.Throws.Exception.With.Message.Contains("buildHint"));
            MultiplayerServer.instance = null;
        }
    }
}
