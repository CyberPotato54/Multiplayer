using System.Security.Cryptography;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// What the generator knows about the server when it makes the next input. The harness fills it from the live server.
public sealed class FuzzTargets
{
    public FuzzState State;
    /// Client packet ids that have a handler in the attacker's state right now (for an async state: the awaited one).
    public Packets[] ValidIds = [];
    public int AttackerId;
    /// The keep-alive id the server expects next from the attacker, and the map it last reported.
    public int AttackerKeepAliveId;
    public int AttackerMapId = -1;
    public int[] HonestIds = [];
    public string[] HonestNames = [];
    /// An honest player with status Desynced (a trace relay target), or -1.
    public int DesyncedId = -1;
    public int[] MapIds = [];
    public int GameTimer;
    /// Only a connection that logged in may use the password; an unauthenticated attacker never sends it.
    public bool KnowsPassword;
    public string Password = "";
    public string AttackerName = "";
    public KeyedDefInfo[] ServerDefs = [];
}

/// One generated input: one or more datagrams for the attacker's connection, and the generator that made it.
public sealed record FuzzInput(string Kind, List<Datagram> Datagrams);

/// Seeded input generator. Every random choice comes from one System.Random built from the seed, so the same seed, state
/// and server give the same inputs in the same order. Packets are built with the packet structs' own Bind methods.
public sealed class PacketFuzzer(int seed)
{
    private readonly Random rng = new(seed);
    private long inputCount;
    private readonly Fragmenter fragmenter = new();
    private FuzzTargets t = new();

    // While set, Bytes() makes payloads large enough to need fragments.
    private bool big;
    // While set, packets are written with LenientPacketWriter and strings and arrays may exceed the reader's limits.
    private bool oversize;

    public static readonly Packets[] ClientIds =
        Enum.GetValues<Packets>().Where(p => p.ToString().StartsWith("Client_")).ToArray();

    public static readonly Packets[] Fragmentable =
    [
        Packets.Client_InitData, Packets.Client_JoinData, Packets.Client_WorldDataUpload, Packets.Client_SyncInfo,
        Packets.Client_Traces, Packets.Client_StandaloneWorldSnapshotUpload, Packets.Client_StandaloneMapSnapshotUpload,
        Packets.Client_BootstrapSave
    ];

    public static readonly int[] InterestingInts =
    [
        0, 1, 2, -1, -2, 3, 4, 7, 8, 15, 16, 127, 128, 255, 256, 511, 512, 513, 999, 1023, 1024, 32767, 32768, 65535,
        65536, 65537, 1 << 20, (1 << 21) - 1, 1 << 21, (1 << 21) + 1, 1 << 23, (1 << 23) + 1, 1 << 24,
        ConnectionBase.MaxFragmentPacketTotalSize, ConnectionBase.MaxFragmentPacketTotalSize + 1, 0x3FFFFFFF,
        0x7FFFFFF0, int.MaxValue - 1, int.MaxValue, int.MinValue, int.MinValue + 1, -32768, -65536
    ];

    private static readonly float[] InterestingFloats =
    [
        0f, 1f, -1f, 16.666666f, 60f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue,
        float.MinValue, float.Epsilon, -float.Epsilon, 1e30f, -1e30f, 1e-30f, 3276.7f, 3276.8f, -3276.9f
    ];

    private static readonly string[] ChatPool =
    [
        "hello", "", " ", "/", "//", "/help", "/? ", "/mods", "/mods 1 1", "/mods 2147483647 2147483647", "/mods -1 0",
        "/pause", "/unpause", "/speed 3", "/speed -1", "/speed 99999999999", "/kick alice", "/kick bob", "/stop",
        "/joinpoint", "/resync alice", "/players", "/status", "/whois alice", "/whois", "/announce hi",
        "/\"unterminated", "/a \"b c\" \"", "/help help help", "\0\0\0", "/\u0000", "/ÿ", "/\uD800",
        "/mods \"1\" \"2\" \"3\" \"4\" \"5\" \"6\"", "‮reversed", "/WHOIS ALICE", "/Pause"
    ];

    public FuzzInput Next(FuzzTargets targets)
    {
        t = targets;
        big = false;
        oversize = false;

        // Inputs come in blocks of 50 that alternate between the full mix and a mostly valid mix (three in four inputs
        // a session), so every seed also keeps attacker connections alive across many inputs.
        var mostlyValid = inputCount++ / 50 % 2 == 1;
        if (mostlyValid && rng.Next(4) != 0) return Session();

        var roll = rng.Next(100);
        if (roll < 16) return new FuzzInput("random-payload", [RandomPayload()]);
        if (roll < 40) return new FuzzInput("mutated", [Mutated(PickValidId())]);
        if (roll < 54) return Fragments();
        if (roll < 62) return new FuzzInput("other-state", [OtherState()]);
        if (roll < 74) return Sequence();
        if (roll < 80) return new FuzzInput("well-formed", [WellFormed(PickValidId())]);
        return Session();
    }

    // ---- input generators ----

    private Datagram RandomPayload()
    {
        if (rng.Next(100) < 2)
            return new Datagram([], rng.Next(2) == 0); // no header byte at all

        var id = rng.Next(100) < 60 ? (int)PickValidId() : rng.Next(64);
        var len = rng.Next(100) switch
        {
            < 10 => 0,
            < 50 => rng.Next(1, 17),
            < 85 => rng.Next(17, 1025),
            < 95 => rng.Next(1025, ConnectionBase.MaxSinglePacketSize),
            < 98 => ConnectionBase.MaxSinglePacketSize,
            _ => ConnectionBase.MaxSinglePacketSize + 1
        };
        var frag = rng.Next(100) < 85 ? 0 : 0x40 * rng.Next(1, 4);
        var payload = new byte[len];
        rng.NextBytes(payload);
        return Single((byte)(id | frag), payload, rng.Next(100) < 85);
    }

    private Datagram Mutated(Packets id)
    {
        var payload = Build(id);
        var header = (byte)id;
        var count = rng.Next(1, 4);
        for (var i = 0; i < count; i++)
        {
            switch (rng.Next(8))
            {
                case 0: // truncate
                    payload = payload[..rng.Next(payload.Length + 1)];
                    break;
                case 1: // extend
                    payload = [..payload, ..RandomBytes(rng.Next(100) < 95 ? rng.Next(1, 65) : rng.Next(65, 70_000))];
                    break;
                case 2: // flip bytes
                    if (payload.Length == 0) break;
                    for (var k = rng.Next(1, 5); k > 0; k--)
                    {
                        var at = rng.Next(payload.Length);
                        payload[at] = rng.Next(2) == 0 ? (byte)rng.Next(256) : (byte)(payload[at] ^ (1 << rng.Next(8)));
                    }
                    break;
                case 3: // overwrite an int32 (a length prefix, a count or an id) with a huge, negative or edge value
                    if (payload.Length < 4) break;
                    WriteInt(payload, rng.Next(payload.Length - 3), Pick(InterestingInts));
                    break;
                case 4: // insert an int32
                {
                    var at = rng.Next(payload.Length + 1);
                    payload = [..payload[..at], ..BitConverter.GetBytes(Pick(InterestingInts)), ..payload[at..]];
                    break;
                }
                case 5: // rebuild with strings and arrays beyond the reader's limits
                    oversize = true;
                    payload = Build(id);
                    oversize = false;
                    break;
                case 6: // send it under another packet id or with fragment bits
                    header = rng.Next(2) == 0 ? (byte)(Pick(ClientIds)) : (byte)(header | (0x40 * rng.Next(1, 4)));
                    break;
                case 7: // drop a slice from the middle
                    if (payload.Length < 2) break;
                    var from = rng.Next(payload.Length);
                    var to = Math.Min(payload.Length, from + rng.Next(1, 9));
                    payload = [..payload[..from], ..payload[to..]];
                    break;
            }
        }

        return Single(header, payload, rng.Next(100) < 90);
    }

    private Datagram OtherState()
    {
        var others = ClientIds.Where(id => !t.ValidIds.Contains(id)).ToArray();
        var id = others.Length > 0 ? Pick(others) : Pick(ClientIds);
        return rng.Next(2) == 0 ? WellFormed(id) : Mutated(id);
    }

    private Datagram WellFormed(Packets id) => Single((byte)id, Build(id), rng.Next(100) < 90);

    private FuzzInput Sequence()
    {
        if (rng.Next(2) == 0)
        {
            var one = rng.Next(3) switch { 0 => RandomPayload(), 1 => Mutated(PickValidId()), _ => WellFormed(PickValidId()) };
            return new FuzzInput("repeat", Enumerable.Repeat(one, Capped(one, rng.Next(2, 41))).ToList());
        }

        // A flood of the cheapest packets: tiny well-formed ones the state accepts, or junk on the unreliable channel.
        Datagram cheap;
        if (rng.Next(3) == 0)
        {
            cheap = Single((byte)rng.Next(64), RandomBytes(rng.Next(0, 4)), reliable: false);
        }
        else
        {
            var id = PickValidId();
            var payload = Build(id);
            cheap = Single((byte)id, payload, rng.Next(2) == 0);
        }

        return new FuzzInput("flood", Enumerable.Repeat(cheap, Capped(cheap, rng.Next(20, 151))).ToList());
    }

    /// Mostly valid traffic on one connection: the rest of the login from the attacker's state, then the packets an
    /// honest client of that state sends, with honest values, and about one in twelve datagrams mutated (four in five of
    /// those on the unreliable channel, which does not drop the connection). It keeps a connection alive across many datagrams,
    /// so faults that need a long-lived connection are reached.
    private FuzzInput Session()
    {
        var list = new List<Datagram>();
        var keepAlive = t.AttackerKeepAliveId;

        // The login steps from here, as an honest client sends them.
        var login = t.State switch
        {
            FuzzState.BootstrapFresh => new[] { Packets.Client_Protocol, Packets.Client_Username },
            FuzzState.Fresh => [Packets.Client_Protocol, Packets.Client_LoginStart, Packets.Client_LoginProof],
            FuzzState.AwaitLoginStart => [Packets.Client_LoginStart, Packets.Client_LoginProof],
            FuzzState.AwaitLoginProof => [Packets.Client_LoginProof],
            FuzzState.AwaitInitData => [Packets.Client_InitData, Packets.Client_JoinData, Packets.Client_WorldRequest],
            FuzzState.AwaitJoinData => [Packets.Client_JoinData, Packets.Client_WorldRequest],
            _ => []
        };
        foreach (var id in login)
            AddHonest(list, id, ref keepAlive);

        var traffic = t.State switch
        {
            FuzzState.Loading => new[] { Packets.Client_KeepAlive },
            FuzzState.Bootstrap or FuzzState.BootstrapFresh =>
                [Packets.Client_BootstrapSettings, Packets.Client_BootstrapSave, Packets.Client_Cursor],
            _ => PlayingTraffic
        };

        var n = rng.Next(8, 33);
        for (var i = 0; i < n; i++)
        {
            if (rng.Next(100) < 8)
            {
                var bad = rng.Next(3) switch
                {
                    0 => RandomPayload(),
                    1 => Mutated(Pick(traffic)),
                    _ => OtherState()
                };
                list.Add(rng.Next(5) != 0 ? bad with { Reliable = false } : bad);
                continue;
            }

            AddHonest(list, PickWeighted(traffic), ref keepAlive);
        }

        return new FuzzInput("session", list);
    }

    private static readonly Packets[] PlayingTraffic =
    [
        Packets.Client_KeepAlive, Packets.Client_KeepAlive, Packets.Client_KeepAlive, Packets.Client_Command,
        Packets.Client_Command, Packets.Client_Command, Packets.Client_Command, Packets.Client_Cursor,
        Packets.Client_Cursor, Packets.Client_FrameTime, Packets.Client_SyncInfo, Packets.Client_Chat,
        Packets.Client_Selected, Packets.Client_PingLocation, Packets.Client_WorldReady, Packets.Client_Freeze,
        Packets.Client_SetFaction, Packets.Client_StandaloneWorldSnapshotUpload, Packets.Client_StandaloneMapSnapshotUpload,
        Packets.Client_Traces, Packets.Client_Autosaving, Packets.Client_WorldDataUpload, Packets.Client_Desynced,
        Packets.Client_RequestRejoin, Packets.Client_Debug
    ];

    // The rare ones (a join point, a desync report, a rejoin, a debug reset, a world upload) come once in a while.
    private Packets PickWeighted(Packets[] from)
    {
        while (true)
        {
            var id = Pick(from);
            var rare = id is Packets.Client_Autosaving or Packets.Client_Desynced or Packets.Client_RequestRejoin or
                Packets.Client_Debug or Packets.Client_WorldDataUpload;
            if (!rare || rng.Next(6) == 0) return id;
        }
    }

    /// A packet as an honest client sends it, with plausible values.
    private Datagram Honest(Packets id, ref int keepAlive)
    {
        byte[] payload = id switch
        {
            Packets.Client_Protocol => Ser(ClientProtocolPacket.Current()),
            Packets.Client_Username => Ser(new ClientUsernamePacket(t.AttackerName)),
            // An attacker without the password cannot answer the challenge, so its proof is made up.
            Packets.Client_LoginStart => Ser(new ClientLoginStartPacket(t.AttackerName, RandomBytes(Scram.NonceBytes),
                LoginIntent.Login)),
            Packets.Client_InitData => Ser(FuzzHarness.ServerInitPacket()),
            Packets.Client_JoinData => Ser(FuzzHarness.HonestJoinData()),
            Packets.Client_KeepAlive => Ser(new ClientKeepAlivePacket(keepAlive++, rng.Next(0, 6), false, 0)),
            Packets.Client_Command => Ser(HonestCommand()),
            Packets.Client_Cursor => Ser(new ClientCursorPacket((byte)rng.Next(256))
            {
                map = 0, icon = 1, x = rng.Next(0, 250), z = rng.Next(0, 250), dragX = 0, dragZ = 0
            }),
            Packets.Client_FrameTime => Ser(new ClientFrameTimePacket(16.6f + rng.Next(0, 30))),
            Packets.Client_SyncInfo => Ser(new ClientSyncInfoPacket { SyncOpinion = HonestOpinion() }),
            Packets.Client_Chat => Ser(new ClientChatPacket { msg = rng.Next(3) == 0 ? Pick(ChatPool) : "hi " + rng.Next(100) }),
            Packets.Client_Selected => Ser(new ClientSelectedPacket
            {
                reset = Bool(), newlySelectedIds = Enumerable.Range(0, rng.Next(0, 5)).Select(_ => rng.Next(1000)).ToArray(),
                unselectedIds = []
            }),
            Packets.Client_PingLocation => Ser(new ClientPingLocPacket(0, 0, 0, rng.Next(250), 0, rng.Next(250))),
            Packets.Client_Freeze => Ser(new ClientFreezePacket(Bool())),
            Packets.Client_SetFaction => Ser(new ClientSetFactionPacket(t.AttackerId, rng.Next(1, 3))),
            Packets.Client_StandaloneWorldSnapshotUpload => WorldSnapshot(),
            Packets.Client_StandaloneMapSnapshotUpload => MapSnapshot(),
            Packets.Client_Traces => Ser(new ClientTracesPacket
            {
                playerId = t.DesyncedId >= 0 ? t.DesyncedId : PlayerId(), rawTraces = RandomBytes(rng.Next(0, 900)),
                rawJittedMethods = RandomBytes(rng.Next(0, 64))
            }),
            Packets.Client_Autosaving => Ser(new ClientAutosavingPacket(rng.Next(2) == 0
                ? JoinPointRequestReason.Save
                : JoinPointRequestReason.WorldTravel)),
            Packets.Client_WorldDataUpload => WorldUpload(),
            Packets.Client_Desynced => Ser(new ClientDesyncedPacket(t.GameTimer, rng.Next(0, 100))),
            Packets.Client_BootstrapSettings => Ser(new ClientBootstrapSettingsPacket(new ServerSettings { gameName = "fuzz" })),
            _ => Build(id)
        };

        return Single((byte)id, payload, true);
    }

    /// Adds an honest packet the way a client sends it: in fragments when it is long and its id allows them.
    private void AddHonest(List<Datagram> list, Packets id, ref int keepAlive)
    {
        var d = Honest(id, ref keepAlive);
        if (d.Raw.Length > ConnectionBase.MaxFragmentPacketSize && Fragmentable.Contains(id))
            list.AddRange(fragmenter.Split(id, d.Raw[1..]).Select(r => new Datagram(r, true)));
        else
            list.Add(d);
    }

    private ClientCommandPacket HonestCommand()
    {
        // Mostly maps the server holds and the world; one in five a map id the server does not hold, as for a map made
        // since the last join point (more often than a real client makes maps, so that a long connection shows the cost).
        var map = rng.Next(10) switch
        {
            < 2 => rng.Next(2, 100_000),
            < 5 => ScheduledCommand.Global,
            _ => t.MapIds.Length > 0 ? Pick(t.MapIds) : 0
        };
        return rng.Next(6) switch
        {
            0 => new ClientCommandPacket(CommandType.Designator, map, RandomBytes(rng.Next(4, 64))),
            1 => new ClientCommandPacket(CommandType.Sync, map, [..BitConverter.GetBytes(rng.Next(0, 6)), ..RandomBytes(rng.Next(0, 64))]),
            2 => new ClientCommandPacket(CommandType.MapTimeSpeed, map, [(byte)rng.Next(0, 5)]),
            3 => new ClientCommandPacket(CommandType.GlobalTimeSpeed, ScheduledCommand.Global, [(byte)rng.Next(0, 5)]),
            4 => new ClientCommandPacket(CommandType.TimeSpeedVote, ScheduledCommand.Global,
                [(byte)rng.Next(0, 6), ..BitConverter.GetBytes(-1)]),
            _ => new ClientCommandPacket(CommandType.PlayerCount, ScheduledCommand.Global,
                [..BitConverter.GetBytes(t.AttackerMapId), ..BitConverter.GetBytes(t.MapIds.Length > 0 ? Pick(t.MapIds) : 0)])
        };
    }

    private SyncOpinion HonestOpinion() => new()
    {
        startTick = t.GameTimer - rng.Next(0, 30),
        commandRandomStates = UInts(rng.Next(1, 4)),
        worldRandomStates = UInts(rng.Next(1, 4)),
        mapRandomStates = [new MapRandomState { mapId = 0, randomStates = UInts(rng.Next(1, 4)) }],
        traceHashes = Enumerable.Range(0, rng.Next(0, 20)).Select(_ => rng.Next()).ToList(),
        simulating = false,
        roundMode = RoundModeEnum.ToNearest
    };

    // A Client_RequestRejoin in Playing sends the whole world, and a second one closes the connection (F-6, fixed); a
    // few in a row show that, more only cost time.
    private static int Capped(Datagram d, int count) =>
        d.Id == Packets.Client_RequestRejoin && d.FragState == 0 ? Math.Min(count, 3) : count;

    private FuzzInput Fragments()
    {
        var valid = Fragmentable.Where(t.ValidIds.Contains).ToArray();
        var id = valid.Length > 0 && rng.Next(100) < 80 ? Pick(valid) : Pick(Fragmentable);
        var fragId = (byte)rng.Next(256);

        var mode = rng.Next(15);
        if (mode == 14)
        {
            // More than declared: a first fragment that claims a small total and many parts, then full-size parts well
            // past that total. The server compares the received size with the declared one only after the last part.
            var declared = (uint)Pick(new[] { 0, 1, 1000, 2000, rng.Next(0, 70_000) });
            var count = rng.Next(4) == 0 ? rng.Next(200, 600) : rng.Next(3, 60);
            var list = new List<Datagram>(count + 1);
            var w = new ByteWriter();
            w.WriteByte((byte)((byte)id | 0x40));
            w.WriteByte(fragId);
            w.WriteUShort((ushort)Pick(new[] { count + 2, 65535 }));
            w.WriteUInt32(declared);
            w.WriteRaw(RandomBytes(ConnectionBase.MaxFragmentPacketSize - 7));
            list.Add(new Datagram(w.ToArray(), true));
            var part = RandomBytes(ConnectionBase.MaxFragmentPacketSize - 1);
            for (var i = 0; i < count; i++)
                list.Add(new Datagram([(byte)((byte)id | 0x40), fragId, ..part], true));
            return new FuzzInput("fragments-overlong", list);
        }

        if (mode == 13)
        {
            // Claim only: the first fragment of a packet declaring a large total, and nothing after it.
            var w = new ByteWriter();
            w.WriteByte((byte)((byte)id | 0x40));
            w.WriteByte(fragId);
            w.WriteUShort((ushort)Pick(new[] { 2, 3, 100, 65535 }));
            w.WriteUInt32((uint)Pick(new[]
            {
                1 << 20, 1 << 23, 1 << 24, ConnectionBase.MaxFragmentPacketTotalSize - 1,
                ConnectionBase.MaxFragmentPacketTotalSize
            }));
            w.WriteRaw(RandomBytes(rng.Next(0, 32)));
            return new FuzzInput("fragment-claim", [new Datagram(w.ToArray(), true)]);
        }

        big = true;
        var payload = Build(id);
        big = false;

        var raws = fragmenter.Split(id, payload);
        foreach (var raw in raws)
            if ((raw[0] & 0xC0) != 0) raw[1] = fragId;

        var n = raws.Count;
        var kind = "fragments";
        switch (mode)
        {
            case 0: case 1: case 2: case 3:
                kind = "fragments-valid";
                break;
            case 4:
                kind = "fragments-shuffled";
                Shuffle(raws);
                break;
            case 5 when n > 2:
                kind = "fragments-dropped";
                raws.RemoveAt(rng.Next(1, n - 1));
                break;
            case 6 when n > 1:
                kind = "fragments-overlap";
                var dup = rng.Next(n);
                raws.Insert(rng.Next(dup, n + 1), raws[dup]);
                break;
            case 7 when n > 1:
                kind = "fragments-truncated";
                raws = raws.Take(rng.Next(1, n)).ToList();
                break;
            case 8 when n > 1:
                kind = "fragments-bad-parts";
                var parts = Pick(new[] { 0, 1, 2, n - 1, n + 1, 65535 });
                BitConverter.GetBytes((ushort)parts).CopyTo(raws[0], 2);
                break;
            case 9 when n > 1:
                kind = "fragments-bad-total";
                var size = Pick(new[]
                {
                    0u, (uint)payload.Length - 1, (uint)payload.Length + 1,
                    (uint)ConnectionBase.MaxFragmentPacketTotalSize, (uint)ConnectionBase.MaxFragmentPacketTotalSize + 1,
                    uint.MaxValue, 0x80000000u
                });
                BitConverter.GetBytes(size).CopyTo(raws[0], 4);
                break;
            case 10 when n > 1:
                kind = "fragments-interleaved";
                var other = raws[0].ToArray();
                other[1] = (byte)(fragId + 1);
                raws.Insert(rng.Next(1, n), other);
                break;
            case 11 when n > 1:
                kind = "fragments-packet-inside";
                raws.Insert(rng.Next(1, n), WellFormed(PickValidId()).Raw);
                break;
            case 12 when n > 1:
                kind = "fragments-mixed-header";
                var at = rng.Next(1, n);
                raws[at] = raws[at].ToArray();
                raws[at][0] = rng.Next(2) == 0
                    ? (byte)((byte)Pick(Fragmentable) | (raws[at][0] & 0xC0))
                    : (byte)((raws[at][0] & 0x3F) | 0x40 * rng.Next(0, 4));
                break;
            default:
                kind = "fragments-flipped";
                var f = rng.Next(n);
                raws[f] = raws[f].ToArray();
                if (raws[f].Length > 2)
                    raws[f][rng.Next(2, raws[f].Length)] ^= (byte)(1 << rng.Next(8));
                break;
        }

        var reliable = rng.Next(100) < 90;
        return new FuzzInput(kind, raws.Select(r => new Datagram(r, reliable)).ToList());
    }

    // ---- well-formed packets ----

    public byte[] Build(Packets id) => id switch
    {
        Packets.Client_Protocol => Ser(new ClientProtocolPacket(rng.Next(4) == 0 ? Int() : MpVersion.Protocol)),
        Packets.Client_Username => Ser(new ClientUsernamePacket(UserName())),
        Packets.Client_LoginStart => Ser(new ClientLoginStartPacket(UserName(), LoginBytes(Scram.NonceBytes),
            (LoginIntent)(rng.Next(10) < 8 ? rng.Next(0, 3) : rng.Next(3, 256)))),
        Packets.Client_LoginProof => Ser(new ClientLoginProofPacket
        {
            accountProof = LoginBytes(Scram.KeyBytes), serverProof = LoginBytes(Scram.KeyBytes),
            newVerifier = LoginBytes(Scram.SealedVerifierBytes), newServerProof = LoginBytes(Scram.KeyBytes),
            sealedDevice = LoginBytes(ClientLoginProofPacket.MaxSealBytes)
        }),
        Packets.Client_InitData => Ser(InitData()),
        Packets.Client_JoinData => Ser(new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeOf(), staticCtorRoundMode = RoundModeOf(), defInfos = Defs()
        }),
        Packets.Client_Command => Ser(Command()),
        Packets.Client_WorldDataUpload => WorldUpload(),
        Packets.Client_Chat => Ser(new ClientChatPacket { msg = ChatMsg(), helpOnlyUsableCommands = Bool() }),
        Packets.Client_KeepAlive => Ser(new ClientKeepAlivePacket(Int(), Int(), Bool(), Int())),
        Packets.Client_SyncInfo => Ser(new ClientSyncInfoPacket { rawSyncOpinion = Opinion() }),
        Packets.Client_Cursor => Ser(new ClientCursorPacket((byte)rng.Next(256))
        {
            map = rng.Next(3) == 0 ? byte.MaxValue : (byte)rng.Next(256), icon = (byte)rng.Next(256), x = Float(),
            z = Float(), dragX = Float(), dragZ = Float()
        }),
        Packets.Client_Desynced => Ser(new ClientDesyncedPacket(Tick(), Int())),
        Packets.Client_Freeze => Ser(new ClientFreezePacket(Bool())),
        Packets.Client_Selected => Ser(new ClientSelectedPacket
        {
            reset = Bool(), newlySelectedIds = Ints(oversize ? rng.Next(8001, 9000) : rng.Next(0, 201)),
            unselectedIds = Ints(rng.Next(0, 201))
        }),
        Packets.Client_PingLocation => Ser(new ClientPingLocPacket(MapId(), Int(), Int(), Float(), Float(), Float())),
        Packets.Client_Traces => Ser(new ClientTracesPacket
        {
            playerId = PlayerId(), rawTraces = Bytes(), rawJittedMethods = Bytes()
        }),
        Packets.Client_Autosaving => Ser(new ClientAutosavingPacket((JoinPointRequestReason)rng.Next(0, 4))),
        Packets.Client_SetFaction => Ser(new ClientSetFactionPacket(PlayerId(), Int())),
        Packets.Client_FrameTime => Ser(new ClientFrameTimePacket(Float())),
        Packets.Client_StandaloneWorldSnapshotUpload => WorldSnapshot(),
        Packets.Client_StandaloneMapSnapshotUpload => MapSnapshot(),
        Packets.Client_BootstrapSettings => Ser(new ClientBootstrapSettingsPacket(RandomSettings())),
        Packets.Client_BootstrapSave => BootstrapSave(),
        _ => [] // WorldRequest, WorldReady, SteamRequest, Debug, RequestRejoin carry nothing
    };

    private byte[] Ser<T>(T packet) where T : struct, IPacket
    {
        if (oversize)
        {
            var w = new ByteWriter();
            packet.Bind(new LenientPacketWriter(w));
            return w.ToArray();
        }

        try
        {
            return packet.Serialize().data;
        }
        catch (WriterException)
        {
            // A field went over the writer's own limit: write it anyway, the way a modified client would.
            var w = new ByteWriter();
            packet.Bind(new LenientPacketWriter(w));
            return w.ToArray();
        }
    }

    private ClientInitDataPacket InitData() => new()
    {
        rwVersion = Str(64),
        debugOnlySyncCmds = Ints(rng.Next(0, 20)),
        hostOnlySyncCmds = Ints(rng.Next(0, 20)),
        modCtorRoundMode = RoundModeOf(),
        staticCtorRoundMode = RoundModeOf(),
        defInfos = Defs(),
        includeConfigs = Bool(),
        rawMods = rng.Next(8) switch
        {
            // A small bomb: big enough to break the allocation bound, cheap enough to run thousands of times.
            0 when rng.Next(4) == 0 => DeflateBomb(4),
            1 or 2 => ClientInitDataPacket.ModData.ListBinder.Serialize(Enumerable.Range(0, rng.Next(0, 5))
                .Select(_ => new ClientInitDataPacket.ModData
                {
                    packageIdNonUnique = Plain(32), name = Plain(32), publishedFileId = (ulong)rng.NextInt64(),
                    source = (ClientInitDataPacket.ModSource)rng.Next(0, 6), files = [], config = null
                }).ToList()),
            _ => Bytes(32767)
        }
    };

    /// A mod list as ModData.ListBinder reads it (a length-prefixed deflate stream) that inflates to the given number of
    /// MiB of zeros. 28 MiB still fits the 32 KiB limit on Client_InitData's mod list.
    public static byte[] DeflateBomb(int mib)
    {
        lock (Bombs)
        {
            if (Bombs.TryGetValue(mib, out var cached)) return cached;
            using var output = new MemoryStream();
            using (var deflate = new System.IO.Compression.DeflateStream(output, System.IO.Compression.CompressionLevel.SmallestSize))
            {
                var zeros = new byte[1 << 20];
                for (var i = 0; i < mib; i++) deflate.Write(zeros);
            }
            var compressed = output.ToArray();
            return Bombs[mib] = [..BitConverter.GetBytes(compressed.Length), ..compressed];
        }
    }

    private static readonly Dictionary<int, byte[]> Bombs = new();

    private ClientCommandPacket Command()
    {
        var type = rng.Next(100) switch
        {
            < 85 => (CommandType)rng.Next(0, 10),
            < 95 => (CommandType)rng.Next(10, 16),
            _ => (CommandType)rng.Next(16, 256)
        };

        byte[] data = type switch
        {
            CommandType.Sync or CommandType.DebugTools when rng.Next(4) != 0 =>
                [..BitConverter.GetBytes(Pick(new[] { 7, 8, 0, 1, Int() })), ..Bytes()],
            CommandType.PlayerCount when rng.Next(4) != 0 =>
                [..BitConverter.GetBytes(MapId()), ..BitConverter.GetBytes(MapId())],
            CommandType.GlobalTimeSpeed or CommandType.MapTimeSpeed or CommandType.TimeSpeedVote when rng.Next(4) != 0 =>
                RandomBytes(rng.Next(1, 6)),
            CommandType.InitPlayerData when rng.Next(2) == 0 =>
                [..BitConverter.GetBytes(PlayerId()), 1],
            // Data that fits the client packet but not the relayed one (17 bytes of header plus the data).
            _ when rng.Next(40) == 0 => RandomBytes(rng.Next(65_500, 65_532)),
            _ => Bytes(65535)
        };

        return new ClientCommandPacket(type, MapId(), data);
    }

    private byte[] WorldUpload()
    {
        var w = new ByteWriter();
        var maps = rng.Next(5) == 0 ? Pick(InterestingInts) : rng.Next(0, 4);
        w.WriteInt32(maps);
        for (var i = 0; i < Math.Min(maps, 4); i++)
        {
            w.WriteInt32(MapId());
            w.WritePrefixedBytes(rng.Next(8) == 0 ? null : Bytes());
        }

        w.WritePrefixedBytes(rng.Next(8) == 0 ? null : Bytes());
        w.WritePrefixedBytes(rng.Next(8) == 0 ? null : Bytes());
        return w.ToArray();
    }

    private byte[] WorldSnapshot()
    {
        var world = Bytes();
        var session = Bytes();
        return Ser(new ClientStandaloneWorldSnapshotPacket
        {
            tick = Tick(), worldData = world, sessionData = session, sha256Hash = Hash(world, session)
        });
    }

    private byte[] MapSnapshot()
    {
        var data = Bytes();
        return Ser(new ClientStandaloneMapSnapshotPacket
        {
            mapId = MapId(), tick = Tick(), mapData = data, sha256Hash = Hash(data)
        });
    }

    private byte[] BootstrapSave()
    {
        // The server stores only a save with the world rules of its settings. One upload in four is such a save with
        // rules picked at random, so some of them match and the bootstrap still completes under the fuzzer.
        var data = rng.Next(4) == 0
            ? BootstrapSaves.With(Bool(), Bool(), (TimeControl)rng.Next(0, 3))
            : Bytes();
        return Ser(new ClientBootstrapSaveDataPacket(data, Hash(data)));
    }

    private byte[] Hash(params byte[][] parts)
    {
        switch (rng.Next(4))
        {
            case 0: return [];
            case 1: return RandomBytes(oversize ? rng.Next(33, 100) : 32);
            default:
                using (var sha = SHA256.Create())
                {
                    foreach (var p in parts) sha.TransformBlock(p, 0, p.Length, null, 0);
                    sha.TransformFinalBlock([], 0, 0);
                    return sha.Hash!;
                }
        }
    }

    private byte[] Opinion()
    {
        if (rng.Next(4) == 0) return Bytes(ClientSyncInfoPacket.MaxLength);

        if (rng.Next(6) == 0)
        {
            // A list count that claims more items than follow: three empty lists, then trace hashes claiming up to the
            // binder's limit with a few items behind it.
            var c = new ByteWriter();
            c.WriteInt32(Tick());
            c.WriteInt32(0);
            c.WriteInt32(0);
            c.WriteInt32(0);
            c.WriteInt32(Pick(new[] { 1 << 16, 1 << 20, (1 << 21) - 1, 1 << 21, 32767, Int() }));
            c.WriteRaw(RandomBytes(4 * rng.Next(0, 8)));
            return c.ToArray();
        }

        var traces = big ? rng.Next(300, 6000) : rng.Next(0, 40);
        var opinion = new SyncOpinion
        {
            startTick = Tick(),
            commandRandomStates = UInts(rng.Next(0, 10)),
            worldRandomStates = UInts(rng.Next(0, 10)),
            mapRandomStates = Enumerable.Range(0, rng.Next(0, 3))
                .Select(_ => new MapRandomState { mapId = MapId(), randomStates = UInts(rng.Next(0, 10)) }).ToList(),
            traceHashes = Enumerable.Range(0, traces).Select(_ => rng.Next()).ToList(),
            simulating = Bool(),
            roundMode = RoundModeOf()
        };

        var w = new ByteWriter();
        PacketBuffer buf = oversize ? new LenientPacketWriter(w) : new PacketWriter(w);
        opinion.Bind(buf);
        return w.ToArray();
    }

    private ServerSettings RandomSettings() => new()
    {
        gameName = Str(256),
        directAddress = rng.Next(2) == 0 ? "0.0.0.0:30502" : Str(256),
        maxPlayers = Int(),
        autosaveInterval = Float(),
        autosaveUnit = (AutosaveUnit)rng.Next(0, 3),
        steam = Bool(), direct = Bool(), lan = Bool(), arbiter = Bool(), asyncTime = Bool(), multifaction = Bool(),
        debugMode = Bool(), desyncTraces = Bool(), syncConfigs = Bool(),
        autoJoinPoint = (AutoJoinPointFlags)rng.Next(0, 16),
        devModeScope = (DevModeScope)rng.Next(0, 3),
        hasPassword = Bool(),
        // The upload carries the server password as a verifier: a well-formed one or any text up to its limit.
        passwordVerifier = rng.Next(2) == 0
            ? new ScramVerifier(PasswordHash.Iterations, RandomBytes(PasswordHash.SaltBytes), RandomBytes(Scram.KeyBytes),
                RandomBytes(Scram.KeyBytes)).Format()
            : Str(ScramVerifier.MaxTextLength),
        pauseOnLetter = (PauseOnLetter)rng.Next(0, 5),
        pauseOnJoin = Bool(), pauseOnDesync = Bool(),
        timeControl = (TimeControl)rng.Next(0, 4)
    };

    // ---- field values ----

    private Packets PickValidId() => t.ValidIds.Length > 0 && rng.Next(100) < 85 ? Pick(t.ValidIds) : Pick(ClientIds);

    private T Pick<T>(T[] from) => from[rng.Next(from.Length)];

    private bool Bool() => rng.Next(2) == 0;

    private int Int() => rng.Next(2) == 0 ? Pick(InterestingInts) : rng.Next(int.MinValue, int.MaxValue);

    private int Tick() => rng.Next(3) switch
    {
        0 => t.GameTimer + rng.Next(-60, 61),
        1 => rng.Next(0, 1000),
        _ => Int()
    };

    private float Float() => rng.Next(3) switch
    {
        0 => Pick(InterestingFloats),
        1 => (float)(rng.NextDouble() * 200 - 100),
        _ => BitConverter.Int32BitsToSingle(rng.Next(int.MinValue, int.MaxValue))
    };

    private int PlayerId() => rng.Next(6) switch
    {
        0 or 1 => Pick(t.HonestIds),
        2 => t.AttackerId,
        3 => Pick(new[] { -1, 999, int.MaxValue, int.MinValue }),
        _ => Int()
    };

    private int MapId() => rng.Next(6) switch
    {
        0 or 1 or 2 => t.MapIds.Length > 0 ? Pick(t.MapIds) : 0,
        3 => ScheduledCommand.Global,
        4 => Pick(new[] { -2, 2, 999, int.MaxValue, int.MinValue }),
        _ => Int()
    };

    private RoundModeEnum RoundModeOf() =>
        rng.Next(10) < 8 ? RoundModeEnum.ToNearest : (RoundModeEnum)rng.Next(-2, 6);

    private int[] Ints(int n) => Enumerable.Range(0, n).Select(_ => Int()).ToArray();

    private List<uint> UInts(int n) => Enumerable.Range(0, n).Select(_ => (uint)rng.Next()).ToList();

    private KeyedDefInfo[] Defs()
    {
        if (rng.Next(10) < 4 && !oversize) return t.ServerDefs.ToArray();

        var n = oversize ? rng.Next(513, 1500) : big ? rng.Next(60, 512) : rng.Next(0, 8);
        var names = new[] { "ThingDef", "PawnKindDef", "Duplicate", "" };
        // With oversize set, one name is over the limit and the count is; the rest stay short so generation stays fast.
        var longOne = oversize ? rng.Next(n) : -1;
        var wasOversize = oversize;
        oversize = false;
        var defs = Enumerable.Range(0, n).Select(i => new KeyedDefInfo
        {
            name = i == longOne ? new string('d', rng.Next(129, 4000)) : rng.Next(3) == 0 ? Pick(names) : Str(24) + i,
            count = Int(),
            hash = Int()
        }).ToArray();
        oversize = wasOversize;
        return defs;
    }

    private string UserName() => rng.Next(12) switch
    {
        0 or 1 or 2 => t.AttackerName,
        3 => Pick(t.HonestNames),
        4 => "ab",
        5 => "abcdefghijklmnop",
        6 => "bad name!",
        7 => "",
        8 => "üñí_ok",
        9 => t.AttackerName.ToUpperInvariant(),
        _ => Str(20)
    };

    private string ChatMsg() => rng.Next(3) == 0 ? Str(200) : Pick(ChatPool);

    // A login field of random length: mostly the length the reader expects, else empty, shorter, or longer than its limit.
    private byte[] LoginBytes(int size) => RandomBytes(oversize ? size + rng.Next(1, 65) : rng.Next(10) switch
    {
        < 6 => size,
        6 => 0,
        7 or 8 => rng.Next(0, size + 1),
        _ => size + rng.Next(1, 65)
    });

    private string Plain(int maxLen)
    {
        var was = oversize;
        oversize = false;
        var s = Str(maxLen);
        oversize = was;
        return s;
    }

    private string Str(int maxLen)
    {
        var len = oversize ? maxLen + rng.Next(1, 100) : rng.Next(4) == 0 ? rng.Next(0, maxLen + 1) : rng.Next(0, 17);
        if (oversize && rng.Next(4) == 0) len = 40_000;
        var chars = new char[len];
        for (var i = 0; i < len; i++)
            chars[i] = rng.Next(10) switch
            {
                0 => (char)rng.Next(0, 32),
                1 => (char)rng.Next(0x80, 0x800),
                2 => (char)rng.Next(0xD800, 0xE000), // lone surrogates
                _ => (char)rng.Next(0x20, 0x7F)
            };
        return new string(chars);
    }

    private byte[] Bytes(int max = int.MaxValue)
    {
        int len;
        if (big)
            len = rng.Next(100) < 95 ? rng.Next(1100, 20_000) : rng.Next(20_000, 300_000);
        else
            len = rng.Next(100) switch
            {
                < 10 => 0,
                < 70 => rng.Next(1, 65),
                < 95 => rng.Next(65, 4097),
                _ => rng.Next(4097, 70_000)
            };
        return RandomBytes(Math.Min(len, max));
    }

    private byte[] RandomBytes(int len)
    {
        var b = new byte[len];
        rng.NextBytes(b);
        return b;
    }

    private void Shuffle<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static void WriteInt(byte[] buf, int at, int value) => BitConverter.GetBytes(value).CopyTo(buf, at);

    private static Datagram Single(byte header, byte[] payload, bool reliable) => new([header, ..payload], reliable);
}
