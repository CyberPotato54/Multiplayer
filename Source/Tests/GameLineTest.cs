using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// T6a: direct tests of GameLines.cs, the rule both game lines share, and the shape of the constants that
/// tools/protocol.sh reads. This file carries the line-independent tests of the 1.7 line's GameLineTest under the same
/// names, with the 1.6 build's side of the refusal text. A merge from the 1.7 line keeps the line's copy of this file.
/// CrossLineTest holds the refusal tests that run on both lines.
/// </summary>
[TestFixture]
public class GameLineTest
{
    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [TestCase(5709, "1.6")]
    [TestCase(5700, "1.6")]
    [TestCase(5000, "1.6")]
    [TestCase(9999, "1.6")]
    [TestCase(175709, "1.7")]
    [TestCase(175000, "1.7")]
    [TestCase(179999, "1.7")]
    public void LineOf_NamesTheLineOfAForkProtocol(int protocol, string line)
    {
        Assert.That(GameLines.LineOf(protocol), Is.EqualTo(line));
    }

    // Upstream's own numbers (57, or the 50 of the older tests) and numbers between the lines' ranges belong to no
    // line: they get today's refusal. Each line's range ends 10000 above its offset (the plan's 17xxxx pattern), so a
    // later line's 18xxxx is not read as 1.7 (T6 review M-5).
    [TestCase(0)]
    [TestCase(50)]
    [TestCase(57)]
    [TestCase(4999)]
    [TestCase(10000)]
    [TestCase(99999)]
    [TestCase(100000)]
    [TestCase(180000)]
    [TestCase(185709)]
    [TestCase(169999)]
    [TestCase(175000 - 1)]
    [TestCase(-5709)]
    public void LineOf_IsNull_ForANumberOfNoLine(int protocol)
    {
        Assert.That(GameLines.LineOf(protocol), Is.Null);
    }

    [Test]
    public void RefusalVersion_AddsTheTwoLineText_ForAClientOfTheOtherLine()
    {
        Assert.That(GameLines.RefusalVersion(175709, "0.1.0+abc1234"), Is.EqualTo(
            "0.1.0+abc1234\nThis server runs RimWorld 1.6, and your Multiplayer build is for RimWorld 1.7. " +
            "Start RimWorld 1.6 with a Multiplayer build for 1.6 to join this server."));
        // The same line at another revision, and a number of no line, keep today's text.
        Assert.That(GameLines.RefusalVersion(5708, "0.1.0+abc1234"), Is.EqualTo("0.1.0+abc1234"));
        Assert.That(GameLines.RefusalVersion(50, "0.1.0+abc1234"), Is.EqualTo("0.1.0+abc1234"));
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

    [Test]
    public void AClientOfThisLine_AtAnotherRevision_GetsTodaysBytes()
    {
        ServerLog.info = _ => { };
        var conn = Refuse(TestServers.Hosted("host"), MpVersion.Protocol - 1);
        Assert.That(conn.Goodbye!.Value.data, Is.EqualTo(ByteWriter.GetBytes(MpVersion.Version, MpVersion.Protocol)));
    }

    [Test]
    public void AClientOfThisLine_IsAccepted()
    {
        ServerLog.info = _ => { };
        var conn = Refuse(TestServers.Hosted("host"), MpVersion.Protocol);
        Assert.That(conn.CloseReason, Is.Null);
    }

    // tools/protocol.sh reads these two lines to compute the protocol that BUILD.txt, the harness's build.txt and smoke
    // check 30 expect. If a line changes shape, the script stops reading it; this test fails first.
    [Test]
    public void TheSourceLines_KeepTheShapeThatToolsProtocolShReads()
    {
        var version = File.ReadAllText(RepoPath("Source", "Common", "Version.cs"));
        var fork = Regex.Matches(version, @"(?m)^\s*public const int Protocol = GameLine\.ProtocolOffset \+ ([0-9]+);\s*$");
        Assert.That(fork, Has.Count.EqualTo(1));
        Assert.That(int.Parse(fork[0].Groups[1].Value), Is.EqualTo(MpVersion.Protocol - GameLine.ProtocolOffset));

        var line = File.ReadAllText(RepoPath("Source", "Common", "GameLine.cs"));
        var offset = Regex.Matches(line, @"(?m)^\s*public const int ProtocolOffset = ([0-9]+);\s*$");
        Assert.That(offset, Has.Count.EqualTo(1));
        Assert.That(int.Parse(offset[0].Groups[1].Value), Is.EqualTo(GameLine.ProtocolOffset));
        var name = Regex.Matches(line, @"(?m)^\s*public const string Name = ""([0-9.]+)"";\s*$");
        Assert.That(name, Has.Count.EqualTo(1));
        Assert.That(name[0].Groups[1].Value, Is.EqualTo(GameLine.Name));

        var script = File.ReadAllText(RepoPath("tools", "protocol.sh"));
        Assert.That(script, Does.Contain(@"public const int Protocol = GameLine\.ProtocolOffset \+ \K[0-9]+"));
        Assert.That(script, Does.Contain(@"public const int ProtocolOffset = \K[0-9]+"));
    }

    private static string RepoPath(params string[] parts)
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "THIRD-PARTY-NOTICES.txt")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        return Path.Combine(new[] { dir }.Concat(parts).ToArray());
    }
}
