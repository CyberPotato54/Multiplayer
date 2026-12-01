using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class LoginPacketTest
{
    private static byte[] Filled(int length, byte start) =>
        Enumerable.Range(0, length).Select(i => (byte)(start + i)).ToArray();

    private static ClientLoginProofPacket FullProof() => new()
    {
        accountProof = Filled(32, 1),
        serverProof = Filled(32, 40),
        newVerifier = Filled(Scram.SealedVerifierBytes, 130),
        newServerProof = Filled(32, 80),
        sealedDevice = Filled(64, 120)
    };

    // PacketTest.RoundtripPackets includes these, so SnapshotBinaryRepresentation pins their bytes.
    internal static IEnumerable<IPacket> LoginPackets()
    {
        yield return new ClientLoginStartPacket("alice", Filled(24, 1), LoginIntent.Login);
        yield return new ClientLoginStartPacket("bob", Filled(24, 9), LoginIntent.SetPassword);
        yield return new ClientLoginStartPacket("carol", Filled(24, 17), LoginIntent.ChangePassword);

        yield return new ServerLoginChallengePacket
        {
            serverNonce = Filled(24, 3),
            accountSet = new LoginParams(Filled(16, 5), 300000),
            serverSet = new LoginParams(Filled(16, 50), 50000)
        };
        yield return new ServerLoginChallengePacket
            { serverNonce = Filled(24, 3), accountSet = null, serverSet = new LoginParams(Filled(16, 50), 50000) };
        yield return new ServerLoginChallengePacket { serverNonce = Filled(24, 3), accountSet = null, serverSet = null };

        yield return FullProof();
        yield return new ClientLoginProofPacket
        {
            accountProof = [], serverProof = Filled(32, 2), newVerifier = [], newServerProof = [], sealedDevice = []
        };

        yield return new ServerLoginResultPacket(Filled(32, 7));
    }

    [Test]
    public void NewIdsAreAppended()
    {
        Assert.That((int)Packets.Server_PlannedModList, Is.EqualTo(53));
        Assert.That((int)Packets.Client_LoginStart, Is.EqualTo(55));
        Assert.That((int)Packets.Server_LoginChallenge, Is.EqualTo(56));
        Assert.That((int)Packets.Client_LoginProof, Is.EqualTo(57));
        Assert.That((int)Packets.Server_LoginResult, Is.EqualTo(58));
        Assert.That((int)Packets.Count, Is.EqualTo(61));
    }

    [TestCaseSource(nameof(LoginPackets))]
    public void RoundTrips(IPacket original)
    {
        var binder = PacketTest.RuntimeBinderOf(original);
        var back = binder.Deserialize(binder.Serialize(original));

        back.Should().BeEquivalentTo(original, opts => opts.PreferringRuntimeMemberTypes());
    }

    [Test]
    public void AChallengeWithNoSets_ReadsBackWithNoSets()
    {
        var binder = PacketTest.RuntimeBinderOf(typeof(ServerLoginChallengePacket));
        var back = (ServerLoginChallengePacket)binder.Deserialize(binder.Serialize(new ServerLoginChallengePacket
            { serverNonce = Filled(24, 3) }));

        Assert.That(back.accountSet, Is.Null);
        Assert.That(back.serverSet, Is.Null);
        Assert.That(back.serverNonce, Is.EqualTo(Filled(24, 3)));
    }

    [Test]
    public void Start_WithIntentByte3_FailsToBind()
    {
        var bytes = new ClientLoginStartPacket("alice", Filled(24, 1), LoginIntent.ChangePassword).Serialize().data;
        Assert.That(bytes[^1], Is.EqualTo((byte)2), "the intent is the last byte");

        bytes[^1] = 3;
        var binder = PacketTest.RuntimeBinderOf(typeof(ClientLoginStartPacket));
        Assert.Throws<ReaderException>(() => binder.Deserialize(bytes));
    }

    [Test]
    public void ByteFieldsOverTheirLimit_AreRefusedByTheReader()
    {
        Refused(new ClientLoginStartPacket("alice", Filled(25, 1), LoginIntent.Login));
        Refused(new ClientLoginStartPacket(new string('a', 65), Filled(24, 1), LoginIntent.Login));
        Refused(new ServerLoginChallengePacket { serverNonce = Filled(25, 1) });
        Refused(new ServerLoginChallengePacket { serverNonce = Filled(24, 1), serverSet = new LoginParams(Filled(17, 1), 50000) });
        Refused(FullProof() with { accountProof = Filled(33, 1) });
        Refused(FullProof() with { serverProof = Filled(33, 1) });
        Refused(FullProof() with { newVerifier = Filled(Scram.SealedVerifierBytes + 1, 1) });
        Refused(FullProof() with { newServerProof = Filled(33, 1) });
        Refused(FullProof() with { sealedDevice = Filled(65, 1) });
        Refused(new ServerLoginResultPacket(Filled(33, 1)));
    }

    private static void Refused<T>(T packet) where T : struct, IPacket
    {
        var bytes = new ByteWriter();
        packet.Bind(new Tests.Fuzz.LenientPacketWriter(bytes));
        var binder = PacketTest.RuntimeBinderOf(typeof(T));
        Assert.Throws<ReaderException>(() => binder.Deserialize(bytes.ToArray()), typeof(T).Name);
    }

    [Test]
    public void EveryLoginPacket_IsSmallAndUnfragmented()
    {
        Assert.That(FullProof().Serialize().data.Length, Is.LessThan(400));

        Assert.That(PacketTypeInfo<ClientLoginStartPacket>.AllowFragmented, Is.False);
        Assert.That(PacketTypeInfo<ServerLoginChallengePacket>.AllowFragmented, Is.False);
        Assert.That(PacketTypeInfo<ClientLoginProofPacket>.AllowFragmented, Is.False);
        Assert.That(PacketTypeInfo<ServerLoginResultPacket>.AllowFragmented, Is.False);

        Assert.That(PacketTypeInfo<ClientLoginStartPacket>.Id, Is.EqualTo(Packets.Client_LoginStart));
        Assert.That(PacketTypeInfo<ServerLoginChallengePacket>.Id, Is.EqualTo(Packets.Server_LoginChallenge));
        Assert.That(PacketTypeInfo<ClientLoginProofPacket>.Id, Is.EqualTo(Packets.Client_LoginProof));
        Assert.That(PacketTypeInfo<ServerLoginResultPacket>.Id, Is.EqualTo(Packets.Server_LoginResult));
    }

    [Test]
    public void ADefaultProof_WritesEmptyValues()
    {
        var binder = PacketTest.RuntimeBinderOf(typeof(ClientLoginProofPacket));
        var back = (ClientLoginProofPacket)binder.Deserialize(binder.Serialize(new ClientLoginProofPacket()));

        Assert.That(back.accountProof, Is.Empty);
        Assert.That(back.serverProof, Is.Empty);
        Assert.That(back.newVerifier, Is.Empty);
        Assert.That(back.newServerProof, Is.Empty);
        Assert.That(back.sealedDevice, Is.Empty);
    }

    [Test]
    public void DefaultPackets_WriteEmptyValues()
    {
        Assert.That(new ClientLoginStartPacket().Serialize().data, Has.Length.EqualTo(4 + 4 + 1));
        Assert.That(new ServerLoginChallengePacket().Serialize().data, Has.Length.EqualTo(4 + 1 + 1));
        Assert.That(new ServerLoginChallengePacket { serverSet = new LoginParams() }.Serialize().data,
            Has.Length.EqualTo(4 + 1 + 1 + 4 + 4));
        Assert.That(new ServerLoginResultPacket().Serialize().data, Has.Length.EqualTo(4));
    }

    [TestCase(49999, 16, false)]
    [TestCase(50000, 16, true)]
    [TestCase(1000000, 16, true)]
    [TestCase(1000001, 16, false)]
    [TestCase(300000, 15, false)]
    [TestCase(300000, 17, false)]
    public void LoginParams_InBounds(int iterations, int saltLength, bool expected)
    {
        Assert.That(new LoginParams(Filled(saltLength, 1), iterations).InBounds, Is.EqualTo(expected));
        Assert.That(new LoginParams(null!, 300000).InBounds, Is.False);
    }
}
