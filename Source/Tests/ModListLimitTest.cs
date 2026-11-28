using System.IO.Compression;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The first joiner supplies the server's mod list. It is read with a 1 MiB limit, inflated with a cap, and decoded once.
[TestFixture]
[NonParallelizable]
public class ModListLimitTest
{
    private MultiplayerServer server = null!;
    private readonly List<string> errors = [];
    private Action<string>? prevError;
    private Action<string>? prevInfo;

    private class JoinerConnection(string name) : ConnectionBase
    {
        public ServerDisconnectPacket? goodbye;
        public bool closed;
        private readonly string name = name;

        protected override void SendRaw(byte[] raw, bool reliable) { }
        protected override void OnClose(ServerDisconnectPacket? bye) { closed = true; goodbye = bye; }
        public override string ToString() => name;
    }

    private class CapturingConnection : ConnectionBase
    {
        public readonly List<byte[]> sent = new();
        protected override void SendRaw(byte[] raw, bool reliable) => sent.Add(raw);
        protected override void OnClose(ServerDisconnectPacket? goodbye) { }
    }

    private sealed class Chat : IChatSource
    {
        public List<string> Messages { get; } = [];
        public void SendMsg(string msg) => Messages.Add(msg);
        public void SendRawMsg(string msg) => Messages.Add(msg);
    }

    [SetUp]
    public void SetUp()
    {
        server = TestServers.Standalone();
        errors.Clear();
        prevError = ServerLog.error;
        prevInfo = ServerLog.info;
        ServerLog.error = errors.Add;
        ServerLog.info = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.error = prevError;
        ServerLog.info = prevInfo;
        MultiplayerServer.instance = null;
    }

    private static IEnumerable<byte[]> Fragments(SerializedPacket packet)
    {
        var sender = new CapturingConnection();
        sender.SendFragmented(packet.id, packet.data);
        return sender.sent;
    }

    private static void Receive(ConnectionBase conn, IEnumerable<byte[]> raws)
    {
        foreach (var raw in raws)
            conn.HandleReceiveRaw(new ByteReader(raw), true);
    }

    // A first joiner that has sent its protocol version and username, so the server asks for init data.
    private JoinerConnection LoginFirstJoiner(string name = "first")
    {
        var conn = new JoinerConnection(name);
        server.playerManager.OnConnected(conn);
        conn.ChangeState(ConnectionStateEnum.ServerJoining);
        Receive(conn, Fragments(ClientProtocolPacket.Current().Serialize()));
        Receive(conn, Fragments(new ClientUsernamePacket(name).Serialize()));
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Requested));
        return conn;
    }

    // The packet's bytes with rawMods appended after the fixed fields, so the writer's own limit does not apply.
    private static SerializedPacket InitPacket(byte[] rawMods)
    {
        var head = new ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".4633",
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            defInfos = [],
            rawMods = [],
        }.Serialize();
        return new SerializedPacket(head.id, head.data.Concat(rawMods).ToArray());
    }

    private static ClientInitDataPacket.ModData Entry(Random rng, int i)
    {
        var files = new List<ClientInitDataPacket.ModFile>();
        for (var f = 0; f < 12; f++)
            files.Add(new ClientInitDataPacket.ModFile
            {
                path = $"Mod{i}/Assemblies/Assembly{f}.dll",
                hash = rng.Next(),
                assemblyVersion = "1.0.0.0",
                fileVersion = "1.0.0.0",
                productVersion = "1.0.0",
                writeTime = 638_000_000_000_000_000L + rng.NextInt64(1_000_000_000_000),
            });
        return new ClientInitDataPacket.ModData
        {
            name = $"Realistic Mod Number {i}",
            packageIdNonUnique = $"author{i}.mod{i}",
            publishedFileId = (ulong)rng.NextInt64(3_000_000_000),
            source = ClientInitDataPacket.ModSource.SteamWorkshop,
            files = files,
        };
    }

    // Entries until the compressed list holds at least targetBytes.
    private static (byte[] raw, int count) ModListOfAbout(int targetBytes)
    {
        var rng = new Random(7);
        var mods = new List<ClientInitDataPacket.ModData>();
        byte[] raw = [];
        while (raw.Length < targetBytes)
        {
            for (var i = 0; i < 20; i++) mods.Add(Entry(rng, mods.Count));
            raw = ClientInitDataPacket.ModData.ListBinder.Serialize(mods);
        }
        return (raw, mods.Count);
    }

    private static byte[] DeflateBomb(int mebibytes)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal))
        {
            var zeros = new byte[1 << 20];
            for (var i = 0; i < mebibytes; i++) deflate.Write(zeros, 0, zeros.Length);
        }
        return Prefixed(output.ToArray());
    }

    // The stored form of a Gzipped value: the length of the deflate stream, then the stream.
    private static byte[] Prefixed(byte[] deflated) => BitConverter.GetBytes(deflated.Length).Concat(deflated).ToArray();

    [Test]
    public void ModListOf200Kb_IsAcceptedFromTheFirstJoinerAndShownByModsCommand()
    {
        var (raw, count) = ModListOfAbout(200_000);
        Assert.That(raw.Length, Is.InRange(200_000, 260_000));
        Assert.That(count, Is.GreaterThan(100));
        var first = LoginFirstJoiner();

        Receive(first, Fragments(InitPacket(raw)));

        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(first.closed, Is.False);
        Assert.That(errors, Is.Empty);
        var chat = new Chat();
        server.HandleChatCommand(chat, "mods 1 3");
        Assert.That(chat.Messages, Does.Contain($"Mods ({count}), page 1/{(count + 2) / 3}:"));
        Assert.That(chat.Messages, Does.Contain("- Realistic Mod Number 0 (author0.mod0)"));
    }

    [Test]
    public void ModListJustOver1MiB_IsRefusedWithALogLine_TheJoinerIsToldAndInitDataIsNotLeftRequested()
    {
        var raw = new byte[(1 << 20) + 1];
        new Random(3).NextBytes(raw);
        var first = LoginFirstJoiner();

        Receive(first, Fragments(InitPacket(raw)));

        Assert.That(server.InitData, Is.Null);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        Assert.That(first.closed, Is.True);
        Assert.That(first.goodbye, Is.Not.Null);
        Assert.That(first.goodbye!.Value.reason, Is.EqualTo(MpDisconnectReason.GenericKeyed));
        Assert.That(errors, Has.Some.Contains("Limits: the compressed list 1 MiB, inflated 16 MiB"));
        // The server keeps running and the next joiner is asked again.
        var second = LoginFirstJoiner("second");
        Assert.That(second.closed, Is.False);
    }

    [Test]
    public void ModListOfExactly1MiB_PassesTheReadLimit()
    {
        // Not a valid list, so it is refused later for its content, never for its size.
        var raw = new byte[1 << 20];
        new Random(3).NextBytes(raw);
        var first = LoginFirstJoiner();

        Receive(first, Fragments(InitPacket(raw)));

        Assert.That(errors, Has.None.Contains("1 MiB limit"));
    }

    [Test]
    public void DeflateBomb_IsRefusedByTheJoinAndByTheBinder()
    {
        var bomb = DeflateBomb(28);
        Assert.That(bomb.Length, Is.LessThan(64 * 1024));
        Assert.Throws<ReaderException>(() => ClientInitDataPacket.ModData.ListBinder.Deserialize(bomb));

        var first = LoginFirstJoiner();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Receive(first, Fragments(InitPacket(bomb)));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(server.InitData, Is.Null);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        Assert.That(first.closed, Is.True);
        Assert.That(errors, Has.Some.Contains("Inflated data is larger than"));
        Assert.That(allocated, Is.LessThan(64 << 20), "bytes allocated refusing the bomb");
    }

    [Test]
    public void ModsCommand_DecodesTheStoredListOnce()
    {
        var (raw, _) = ModListOfAbout(50_000);
        var first = LoginFirstJoiner();
        Receive(first, Fragments(InitPacket(raw)));
        Assert.That(server.InitData, Is.Not.Null);

        var chat = new Chat();
        server.HandleChatCommand(chat, "mods");
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++) server.HandleChatCommand(chat, "mods");
        var perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 20;

        // Decoding the list per call would allocate several times its inflated size (well over 100 KB).
        Assert.That(perCall, Is.LessThan(40_000));
    }

    [Test]
    public void ListCountLargerThanTheBytesLeft_IsRefusedWithoutAllocatingTheCount()
    {
        // 16 MiB inflated, claiming 2^24 entries of at least 22 bytes each.
        var inflated = new byte[16 << 20];
        BitConverter.GetBytes(1 << 24).CopyTo(inflated, 0);
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal))
            deflate.Write(inflated, 0, inflated.Length);
        var raw = Prefixed(output.ToArray());

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ReaderException>(() => ClientInitDataPacket.ModData.ListBinder.Deserialize(raw));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(64 << 20));
    }
}
