using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

public class PacketTest
{
    private static IEnumerable<IPacket> RoundtripPackets()
    {
        yield return new ClientCursorPacket(1);

        yield return new ClientCursorPacket(2)
        {
            map = 0,
            icon = 42,
            x = 12.3f,
            z = -7.7f
        };

        yield return new ClientCursorPacket(3)
        {
            map = 2,
            icon = 3,
            x = 1.5f,
            z = 2.5f,
            dragX = 4.4f,
            dragZ = 5.5f
        };

        yield return new ServerCursorPacket(4, new ClientCursorPacket(123));

        yield return new ClientCommandPacket(CommandType.GlobalTimeSpeed, 1, [1, 2, 3]);
        yield return new ClientCommandPacket(CommandType.PlayerCount, 123, []);
        yield return new ClientCommandPacket(CommandType.DebugTools, 0, [255, 0, 255]);

        yield return new ServerCommandPacket
        {
            type = CommandType.Sync,
            ticks = 100,
            factionId = 1,
            mapId = 2,
            playerId = 3,
            data = [42]
        };

        yield return new ServerCommandPacket
        {
            type = CommandType.CreateJoinPoint,
            ticks = 200,
            factionId = 5,
            mapId = 10,
            playerId = 7,
            data = []
        };

        yield return new ClientPingLocPacket(0, 0, 0, 0f, 0f, 0f);

        yield return new ClientPingLocPacket(1, 42, 3, 10.5f, -2.25f, 99.9f);

        yield return new ServerPingLocPacket(7,
            new ClientPingLocPacket(5, 123, 1, 1.23f, 4.56f, 7.89f));

        yield return ServerPlayerListPacket.List([
            new ServerPlayerListPacket.PlayerInfo
            {
                id = 1,
                username = "Alice",
                latency = 42,
                type = PlayerType.Normal,
                status = PlayerStatus.Playing,
                steamId = 123456789,
                steamPersonaName = "AliceSteam",
                ticksBehind = 0,
                simulating = false,
                r = 255, g = 0, b = 0,
                factionId = 10
            },
            new ServerPlayerListPacket.PlayerInfo
            {
                id = 2,
                username = "Bob",
                latency = 99,
                type = PlayerType.Arbiter,
                status = PlayerStatus.Desynced,
                steamId = 987654321,
                steamPersonaName = "BobBot",
                ticksBehind = 5,
                simulating = true,
                r = 0, g = 255, b = 0,
                factionId = 20
            }
        ]);

        yield return ServerPlayerListPacket.Add(new ServerPlayerListPacket.PlayerInfo
        {
            id = 3,
            username = "Charlie",
            latency = 10,
            type = PlayerType.Steam,
            status = PlayerStatus.Simulating,
            steamId = 111222333,
            steamPersonaName = "CharlieC",
            ticksBehind = 1,
            simulating = false,
            r = 0, g = 0, b = 255,
            factionId = 30
        });

        yield return ServerPlayerListPacket.Remove(99);

        yield return ServerPlayerListPacket.Latencies([
            new ServerPlayerListPacket.PlayerLatency
            {
                playerId = 1,
                latency = 42,
                ticksBehind = 0,
                simulating = false,
                frameTime = 16.67f
            },
            new ServerPlayerListPacket.PlayerLatency
            {
                playerId = 2,
                latency = 77,
                ticksBehind = 3,
                simulating = true,
                frameTime = 33.33f
            }
        ]);

        yield return ServerPlayerListPacket.Status(1, PlayerStatus.Playing);

        var sampleOpinion = new SyncOpinion
        {
            startTick = 12345,
            commandRandomStates = [1, 2, 3],
            worldRandomStates = [10, 20, 30],
            mapRandomStates =
            [
                new MapRandomState { mapId = 1, randomStates = [111, 222] },
                new MapRandomState { mapId = 2, randomStates = [333, 444, 555] }
            ],
            traceHashes = [999, 888, 777],
            simulating = true,
            roundMode = RoundModeEnum.ToNearest
        };

        yield return new ClientSyncInfoPacket { SyncOpinion = sampleOpinion };
        yield return new ServerSyncInfoPacket { SyncOpinion = sampleOpinion };

        yield return new ClientSetFactionPacket(123, 123);
        yield return new ServerSetFactionPacket(123, 123);

        yield return new ClientKeepAlivePacket(999, 90, false, 1111);
        yield return new ServerKeepAlivePacket(256);

        yield return new ServerTimeControlPacket(2_123_456, 1000, 1.2f);

        yield return new ServerFreezePacket(true, 1234);
        yield return new ServerFreezePacket(false, 9876);
        yield return ClientFreezePacket.Freeze();
        yield return ClientFreezePacket.Unfreeze();

        yield return ServerChatPacket.Create("");
        yield return ServerChatPacket.Create("ABC123!@#");
        yield return ServerChatPacket.CreateRaw("Usage: whois <username>");

        yield return ClientChatPacket.Create("");
        yield return ClientChatPacket.Create("ABC123!@#");

        yield return new ClientProtocolPacket(50);

        yield return new ServerProtocolOkPacket(true, true) { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes };
        yield return new ServerProtocolOkPacket(false, false);
        yield return new ServerProtocolOkPacket(false, true) { loginMode = LoginMode.None };
        yield return new ServerProtocolOkPacket(true, true) { loginMode = LoginMode.SharedPassword };
        yield return new ServerProtocolOkPacket(true, true)
            { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes, loginMode = LoginMode.Accounts };
        yield return new ServerProtocolOkPacket(false, false) { allowUnsafeActions = true };
        yield return new ServerProtocolOkPacket(true, true)
        {
            autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes, loginMode = LoginMode.Accounts,
            allowUnsafeActions = true
        };

        yield return new ClientUsernamePacket("username");

        yield return new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.Downward,
            staticCtorRoundMode = RoundModeEnum.TowardZero,
            defInfos =
            [
                new KeyedDefInfo { name = "key", count = 1, hash = 123 },
                new KeyedDefInfo { name = "key2", count = 0, hash = 0 }
            ]
        };

        var mpModData = new ClientInitDataPacket.ModData
        {
            name = "Multiplayer",
            packageIdNonUnique = "rwmt.multiplayer",
            source = ClientInitDataPacket.ModSource.SteamWorkshop,
            config = null,
            files = [],
            publishedFileId = 0,
        };
        yield return new ServerJoinDataPacket
        {
            gameName = "GameName",
            playerId = 1,
            rwVersion = "1.6.4566",
            mpVersion = "0.11.0+123456",
            defStatus =
            [
                DefCheckStatus.Ok, DefCheckStatus.Ok, DefCheckStatus.Count_Diff, DefCheckStatus.Hash_Diff,
                DefCheckStatus.Not_Found
            ],
            configsIncluded = false,
            listVerified = true,
            ServerInitData = [mpModData],
        };

        yield return new ServerPlannedModListPacket
        {
            askIds = true,
            verified = false,
            mods =
            [
                new PlannedModData { packageId = "ludeon.rimworld", name = "Core", workshopId = 0 },
                new PlannedModData { packageId = "example.alpha", name = "Alpha", workshopId = 1000001 }
            ]
        };
        yield return new ServerPlannedModListPacket { askIds = false, verified = true, mods = [] };

        yield return new ClientPlannedModIdsPacket
        {
            copies =
            [
                new ReportedModCopy
                    { packageId = "ludeon.rimworld", name = "Core", workshopId = 0, active = true },
                new ReportedModCopy
                    { packageId = "example.alpha", name = "Alpha", workshopId = 1000001, active = false }
            ]
        };
        yield return new ClientPlannedModIdsPacket { copies = [] };

        yield return new ClientFrameTimePacket(0f);
        yield return new ClientFrameTimePacket(0.5f);
        yield return new ClientFrameTimePacket(123f);

        yield return new ServerInitDataRequestPacket(true);
        yield return new ServerInitDataRequestPacket(false);

        yield return new ClientInitDataPacket
        {
            rwVersion = "1.0.0",
            debugOnlySyncCmds = [1, 2, 3, 4],
            hostOnlySyncCmds = [1],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.TowardZero,
            defInfos =
            [
                new KeyedDefInfo { name = "key", count = 1, hash = 123 },
                new KeyedDefInfo { name = "key2", count = 0, hash = 0 }
            ],
            Mods = [mpModData],
        };

        // real code is using GZip compressed content for the traces, but we are only testing on the wire representation
        // and are treating the bytes as opaque, so it doesn't matter
        yield return new ClientTracesPacket { playerId = 123, rawTraces = "trace 1\ntrace 2"u8.ToArray(), rawJittedMethods = "jitted methods"u8.ToArray() };
        yield return ServerTracesPacket.Request(9001, 1000, 5);
        yield return ServerTracesPacket.Transfer("trace 1\ntrace 2"u8.ToArray(), "jitted methods"u8.ToArray());

        yield return new ServerNotificationPacket("key");
        yield return new ServerNotificationPacket("key") { args = ["1", "2", "3"] };

        yield return new ClientSelectedPacket
            { newlySelectedIds = [1, 2, 3], unselectedIds = [4, 5, 6], reset = false };
        yield return new ClientSelectedPacket { newlySelectedIds = [999], unselectedIds = [111], reset = true };

        yield return new ServerSelectedPacket(1,
            new ClientSelectedPacket { newlySelectedIds = [1, 10, 100], reset = false, unselectedIds = [] });

        yield return new ClientDesyncedPacket(1234, 4567);
        yield return new ClientDesyncedPacket(0, 0);
        yield return new ClientDesyncedPacket(100, 0);

        foreach (var login in LoginPacketTest.LoginPackets())
            yield return login;

        foreach (var page in PagePacketsTest.PagePackets())
            yield return page;
    }

    private static readonly List<Type> UnstablePackets = [
        // Uses deflate compression which *is* lossless, but it is not
        // guaranteed to always be represented by the same bytes
        typeof(ClientInitDataPacket),
        typeof(ServerJoinDataPacket)
    ];

    [TestCaseSource(nameof(RoundtripPackets))]
    public void TestRoundtrip(IPacket original)
    {
        var binder = RuntimeBinderOf(original);
        var serialize = binder.Serialize(original);
        var deserialized = binder.Deserialize(serialize);

        deserialized.Should().BeEquivalentTo(original, opts => opts.PreferringRuntimeMemberTypes());
    }

    [Test]
    public void ClientSelectedPacket_RoundtripsExactly8000Ids()
    {
        var ids = Enumerable.Range(0, 8000).ToArray();
        var original = new ClientSelectedPacket { newlySelectedIds = ids, unselectedIds = ids, reset = true };
        var binder = RuntimeBinderOf(original);

        var deserialized = (ClientSelectedPacket)binder.Deserialize(binder.Serialize(original));

        deserialized.newlySelectedIds.Should().Equal(ids);
        deserialized.unselectedIds.Should().Equal(ids);
        deserialized.reset.Should().BeTrue();
    }

    [Test]
    public void ClientSelectedPacket_Refuses8001Ids()
    {
        var ids = Enumerable.Range(0, 8001).ToArray();
        var fits = new[] { 1, 2, 3 };
        var packets = new[]
        {
            new ClientSelectedPacket { newlySelectedIds = ids, unselectedIds = fits },
            new ClientSelectedPacket { newlySelectedIds = fits, unselectedIds = ids }
        };

        foreach (var packet in packets)
        {
            // The writer refuses the packet.
            var strict = packet;
            Assert.Throws<WriterException>(() => strict.Serialize());

            // The reader refuses the bytes a modified client would send.
            var lenient = packet;
            var bytes = new ByteWriter();
            lenient.Bind(new Tests.Fuzz.LenientPacketWriter(bytes));
            var binder = RuntimeBinderOf(typeof(ClientSelectedPacket));
            Assert.Throws<ReaderException>(() => binder.Deserialize(bytes.ToArray()));
        }
    }

    private static void AssertRefusedByWriterAndReader<T>(T packet) where T : struct, IPacket
    {
        // The writer refuses the packet.
        var strict = packet;
        Assert.Throws<WriterException>(() => strict.Serialize());

        // The reader refuses the bytes a modified peer would send.
        var lenient = packet;
        var bytes = new ByteWriter();
        lenient.Bind(new Tests.Fuzz.LenientPacketWriter(bytes));
        var binder = RuntimeBinderOf(typeof(T));
        Assert.Throws<ReaderException>(() => binder.Deserialize(bytes.ToArray()));
    }

    [Test]
    public void PlannedModList_Refuses1001Mods()
    {
        var mods = Enumerable.Range(0, ServerPlannedModListPacket.MaxMods + 1)
            .Select(i => new PlannedModData { packageId = "a.b" + i, name = "n", workshopId = 1 }).ToArray();
        AssertRefusedByWriterAndReader(new ServerPlannedModListPacket { mods = mods });

        var exact = new ServerPlannedModListPacket { mods = mods[..ServerPlannedModListPacket.MaxMods] };
        var binder = RuntimeBinderOf(typeof(ServerPlannedModListPacket));
        var back = (ServerPlannedModListPacket)binder.Deserialize(binder.Serialize(exact));
        back.mods.Should().HaveCount(ServerPlannedModListPacket.MaxMods);
    }

    // The reader refuses a package id over 64 bytes and a name over 256 bytes in UTF-8, as the writer does, in both
    // planned list packets. At the limit both round-trip.
    [Test]
    public void PlannedModPackets_RefuseAPackageIdOrANameOverItsLimit()
    {
        var idAtLimit = "a." + new string('b', PlannedModData.MaxPackageIdBytes - 2);
        var nameAtLimit = new string('n', PlannedModListFile.MaxNameBytes);

        AssertRefusedByWriterAndReader(new ServerPlannedModListPacket
            { mods = [new PlannedModData { packageId = idAtLimit + "c", name = "n", workshopId = 1 }] });
        AssertRefusedByWriterAndReader(new ServerPlannedModListPacket
            { mods = [new PlannedModData { packageId = "a.b", name = nameAtLimit + "n", workshopId = 1 }] });
        AssertRefusedByWriterAndReader(new ClientPlannedModIdsPacket
        {
            copies = [new ReportedModCopy { packageId = idAtLimit + "c", name = "n", workshopId = 1, active = true }]
        });
        AssertRefusedByWriterAndReader(new ClientPlannedModIdsPacket
        {
            copies = [new ReportedModCopy { packageId = "a.b", name = nameAtLimit + "n", workshopId = 1, active = true }]
        });

        var listBinder = RuntimeBinderOf(typeof(ServerPlannedModListPacket));
        var list = (ServerPlannedModListPacket)listBinder.Deserialize(listBinder.Serialize(new ServerPlannedModListPacket
            { mods = [new PlannedModData { packageId = idAtLimit, name = nameAtLimit, workshopId = 1 }] }));
        list.mods.Single().packageId.Should().Be(idAtLimit);
        list.mods.Single().name.Should().Be(nameAtLimit);

        var idsBinder = RuntimeBinderOf(typeof(ClientPlannedModIdsPacket));
        var ids = (ClientPlannedModIdsPacket)idsBinder.Deserialize(idsBinder.Serialize(new ClientPlannedModIdsPacket
        {
            copies = [new ReportedModCopy { packageId = idAtLimit, name = nameAtLimit, workshopId = 1, active = true }]
        }));
        ids.copies.Single().name.Should().Be(nameAtLimit);
    }

    [Test]
    public void PlannedModIds_Refuses2001Copies()
    {
        var copies = Enumerable.Range(0, ClientPlannedModIdsPacket.MaxCopies + 1)
            .Select(i => new ReportedModCopy { packageId = "a.b" + i, name = "n", workshopId = 1, active = true })
            .ToArray();
        AssertRefusedByWriterAndReader(new ClientPlannedModIdsPacket { copies = copies });

        var exact = new ClientPlannedModIdsPacket { copies = copies[..ClientPlannedModIdsPacket.MaxCopies] };
        var binder = RuntimeBinderOf(typeof(ClientPlannedModIdsPacket));
        var back = (ClientPlannedModIdsPacket)binder.Deserialize(binder.Serialize(exact));
        back.copies.Should().HaveCount(ClientPlannedModIdsPacket.MaxCopies);
    }

    [Test]
    public void JoinData_ListVerified_RoundTrips_BeforeTheModList()
    {
        var modData = new ClientInitDataPacket.ModData
        {
            name = "Multiplayer",
            packageIdNonUnique = "rwmt.multiplayer",
            source = ClientInitDataPacket.ModSource.SteamWorkshop,
            config = null,
            files = [],
            publishedFileId = 0,
        };
        var binder = RuntimeBinderOf(typeof(ServerJoinDataPacket));
        foreach (var verified in new[] { true, false })
        {
            var original = new ServerJoinDataPacket
            {
                gameName = "G", playerId = 2, rwVersion = "1.6", mpVersion = "0.1",
                defStatus = [DefCheckStatus.Ok], configsIncluded = true, listVerified = verified,
                ServerInitData = [modData],
            };
            var back = (ServerJoinDataPacket)binder.Deserialize(binder.Serialize(original));
            back.listVerified.Should().Be(verified);
            back.configsIncluded.Should().BeTrue();
            back.ServerInitData.Should().HaveCount(1);
            back.ServerInitData[0].packageIdNonUnique.Should().Be("rwmt.multiplayer");
        }
    }

    // The packets that carry a deflate stream in their last field. The snapshot shows the bytes before that field and
    // the inflated content of the field, so it does not depend on the platform's compressor (R8).
    private static readonly List<Type> ScrubbedPackets = [typeof(ClientInitDataPacket)];

    // rawMods is the packet's last field (BindRemaining): a 4-byte length, then that many deflate bytes.
    internal static string DescribeScrubbed(ClientInitDataPacket packet, byte[] serialized)
    {
        var raw = packet.rawMods;
        var cut = serialized.Length - raw.Length;
        if (cut < 0 || !serialized.AsSpan(cut).SequenceEqual(raw))
            throw new InvalidOperationException("rawMods is not the tail of the serialized packet");
        if (raw.Length < 4)
            throw new InvalidOperationException("rawMods holds no length prefix");
        var length = BitConverter.ToInt32(raw, 0);
        // The stated length must account for every byte after the prefix: a field that does not end the packet, or a
        // length that stops short, would otherwise hide bytes from the snapshot.
        if (length < 0 || raw.Length != 4 + length)
            throw new InvalidOperationException("rawMods states " + length + " deflate bytes but holds " + (raw.Length - 4));
        using var input = new MemoryStream(raw, 4, length);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflate.CopyTo(output);
        // DeflateStream ends quietly at a truncated stream (it does not throw), so the inflated bytes must also parse as
        // the mod list the field claims to hold: a stream cut short leaves a list that does not parse to its end
        try
        {
            _ = packet.Mods;
        }
        catch (Exception e)
        {
            throw new InvalidOperationException("rawMods does not hold a whole mod list: " + e.Message, e);
        }
        return BitConverter.ToString(serialized, 0, cut) + " | rawMods inflated: " + BitConverter.ToString(output.ToArray());
    }

    private static ClientInitDataPacket SampleInit() => RoundtripPackets().OfType<ClientInitDataPacket>().First();

    // The same inflated content as the packet's rawMods, stored with no compression (same length-prefix scheme).
    private static byte[] StoredRawMods(byte[] raw)
    {
        using var input = new MemoryStream(raw, 4, BitConverter.ToInt32(raw, 0));
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        inflate.CopyTo(inflated);
        using var stored = new MemoryStream();
        using (var deflate = new DeflateStream(stored, CompressionLevel.NoCompression, true))
            deflate.Write(inflated.ToArray(), 0, (int)inflated.Length);
        var bytes = stored.ToArray();
        return BitConverter.GetBytes(bytes.Length).Concat(bytes).ToArray();
    }

    [Test]
    public void ClientInitData_SnapshotText_DoesNotDependOnTheDeflateBytes()
    {
        var first = SampleInit();
        var second = first;
        second.rawMods = StoredRawMods(first.rawMods);
        second.rawMods.Should().NotEqual(first.rawMods);

        var binder = RuntimeBinderOf(typeof(ClientInitDataPacket));
        DescribeScrubbed(second, binder.Serialize(second)).Should()
            .Be(DescribeScrubbed(first, binder.Serialize(first)));
    }

    [Test]
    public void ClientInitData_SnapshotText_ShowsTheInflatedModList()
    {
        var packet = SampleInit();
        using var input = new MemoryStream(packet.rawMods, 4, BitConverter.ToInt32(packet.rawMods, 0));
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        inflate.CopyTo(inflated);

        var text = DescribeScrubbed(packet, RuntimeBinderOf(typeof(ClientInitDataPacket)).Serialize(packet));
        text.Should().Contain("rawMods inflated: ");
        text.Should().EndWith("rawMods inflated: " + BitConverter.ToString(inflated.ToArray()));
        text.Should().NotContain("bytes)");
    }

    [Test]
    public void ClientInitData_ScrubRefusesARawModsThatIsNotTheTail()
    {
        var packet = SampleInit();
        var serialized = RuntimeBinderOf(typeof(ClientInitDataPacket)).Serialize(packet);
        serialized[^1] ^= 0xFF;
        var act = () => DescribeScrubbed(packet, serialized);
        act.Should().Throw<InvalidOperationException>();
    }

    // The sample packet with its rawMods changed, serialized with the new field at the tail.
    private static (ClientInitDataPacket Packet, byte[] Serialized) WithRawMods(Func<byte[], byte[]> change)
    {
        var packet = SampleInit();
        var serialized = RuntimeBinderOf(typeof(ClientInitDataPacket)).Serialize(packet);
        var cut = serialized.Length - packet.rawMods.Length;
        packet.rawMods = change(packet.rawMods);
        return (packet, serialized.Take(cut).Concat(packet.rawMods).ToArray());
    }

    [Test]
    public void ClientInitData_ScrubRefusesALengthThatDoesNotAccountForTheRestOfTheBytes()
    {
        // one stray byte after the stream: the stated length stops short of the end of the field
        var (extra, extraBytes) = WithRawMods(raw => raw.Concat(new byte[] { 0x7F }).ToArray());
        var tooShort = () => DescribeScrubbed(extra, extraBytes);
        tooShort.Should().Throw<InvalidOperationException>().WithMessage("rawMods states * deflate bytes but holds *");

        // the length claims more than the field holds
        var (long_, longBytes) = WithRawMods(raw => BitConverter.GetBytes(raw.Length).Concat(raw.Skip(4)).ToArray());
        var tooLong = () => DescribeScrubbed(long_, longBytes);
        tooLong.Should().Throw<InvalidOperationException>();

        var (negative, negativeBytes) = WithRawMods(raw => BitConverter.GetBytes(-1).Concat(raw.Skip(4)).ToArray());
        var refused = () => DescribeScrubbed(negative, negativeBytes);
        refused.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void ClientInitData_ScrubRefusesACorruptedDeflateStream()
    {
        // a first byte of 0xFF is a final block of the reserved type, which no inflater accepts
        var (corrupt, corruptBytes) = WithRawMods(raw => { var copy = (byte[])raw.Clone(); copy[4] = 0xFF; return copy; });
        var act = () => DescribeScrubbed(corrupt, corruptBytes);
        act.Should().Throw<Exception>();
    }

    [Test]
    public void ClientInitData_ScrubRefusesATruncatedDeflateStream()
    {
        // half of the stream, with a length prefix that matches what is left
        var (cut, cutBytes) = WithRawMods(raw =>
        {
            var kept = raw.Skip(4).Take((raw.Length - 4) / 2).ToArray();
            return BitConverter.GetBytes(kept.Length).Concat(kept).ToArray();
        });
        var act = () => DescribeScrubbed(cut, cutBytes);
        act.Should().Throw<Exception>();
    }

    [Test]
    public async Task SnapshotBinaryRepresentation()
    {
        var packetsByType = RoundtripPackets().GroupBy(p => p.GetType());
        foreach (var packetsOfType in packetsByType)
        {
            var binder = RuntimeBinderOf(packetsOfType.Key);
            var text = new StringBuilder();
            var scrubbed = ScrubbedPackets.Contains(packetsOfType.Key);
            var stable = !UnstablePackets.Contains(packetsOfType.Key) || scrubbed;
            if (!stable)
                text.Append("This packet is not byte-stable while serialized, meaning it can be serialized" +
                            " differently due to various factors, but it does deserialize into the same object\n\n");

            foreach (var packet in packetsOfType)
            {
                var serialized = binder.Serialize(packet);
                if (packet is ClientInitDataPacket init && scrubbed)
                {
                    text.AppendLine(DescribeScrubbed(init, serialized));
                    continue;
                }
                text.Append(BitConverter.ToString(serialized));
                if (serialized.Length > 32)
                    text.Append($" ({serialized.Length} bytes)");
                text.AppendLine();
            }

            await Verify(text).UseDirectory("packet-serializations").UseFileName(packetsOfType.Key.Name).DisableDiff()
                .AutoVerify(includeBuildServer: !stable);
        }
    }

    internal static Binder<IPacket> RuntimeBinderOf(IPacket p) => RuntimeBinderOf(p.GetType());
    internal static Binder<IPacket> RuntimeBinderOf(Type type) => (PacketBuffer buf, ref IPacket? packet) =>
    {
        // Normally packets are structs, so they can't be null, but here we are using them dynamically, so we need to
        // initialize them.
        packet ??= (IPacket)Activator.CreateInstance(type)!;
        packet.Bind(buf);
    };

    private static byte[] WriteProtocolOk(ServerProtocolOkPacket packet)
    {
        var writer = new ByteWriter();
        packet.Bind(new PacketWriter(writer));
        return writer.ToArray();
    }

    private static ServerProtocolOkPacket ReadProtocolOk(byte[] bytes)
    {
        var packet = new ServerProtocolOkPacket();
        packet.Bind(new PacketReader(new ByteReader(bytes)));
        return packet;
    }

    private static readonly byte[] TodaysProtocolOk = [1, 1, 0, 0, 0xA0, 0x40, 1, 0, 0, 0];

    [Test]
    public void ProtocolOk_Unspecified_WritesTodaysBytes()
    {
        var packet = new ServerProtocolOkPacket(true, true) { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes };

        Assert.That(packet.loginMode, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(WriteProtocolOk(packet), Is.EqualTo(TodaysProtocolOk));
    }

    [TestCase(LoginMode.None, (byte)1)]
    [TestCase(LoginMode.SharedPassword, (byte)2)]
    [TestCase(LoginMode.Accounts, (byte)3)]
    public void ProtocolOk_AMode_AddsOneTrailingByte(LoginMode mode, byte expected)
    {
        var bytes = WriteProtocolOk(new ServerProtocolOkPacket(true, true)
            { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes, loginMode = mode });

        Assert.That(bytes, Is.EqualTo(TodaysProtocolOk.Append(expected).ToArray()));
        Assert.That(ReadProtocolOk(bytes).loginMode, Is.EqualTo(mode));
    }

    [Test]
    public void ProtocolOk_TodaysTenBytes_ReadAsUnspecified()
    {
        var read = ReadProtocolOk(TodaysProtocolOk);

        Assert.That(read.loginMode, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(read.hasPassword, Is.True);
        Assert.That(read.isStandaloneServer, Is.True);
        Assert.That(read.autosaveInterval, Is.EqualTo(5f));
        Assert.That(read.autosaveUnit, Is.EqualTo(AutosaveUnit.Minutes));
    }

    [TestCase((byte)0)]
    [TestCase((byte)4)]
    [TestCase((byte)9)]
    [TestCase((byte)255)]
    public void ProtocolOk_AnUnknownTrailingByte_ReadsAsUnspecified(byte trailing)
    {
        var read = ReadProtocolOk(TodaysProtocolOk.Append(trailing).ToArray());

        Assert.That(read.loginMode, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(read.autosaveInterval, Is.EqualTo(5f));
    }

    [Test]
    public void ProtocolOk_FlagOff_WritesTodaysBytes()
    {
        var packet = new ServerProtocolOkPacket(true, true) { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes };
        Assert.That(packet.allowUnsafeActions, Is.False);
        Assert.That(WriteProtocolOk(packet), Is.EqualTo(TodaysProtocolOk));
    }

    [Test]
    public void ProtocolOk_FlagOn_HostedGame_WritesAZeroModeByteThenTheFlag()
    {
        var bytes = WriteProtocolOk(new ServerProtocolOkPacket(true, true)
            { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes, allowUnsafeActions = true });

        Assert.That(bytes, Is.EqualTo(TodaysProtocolOk.Append((byte)0).Append((byte)1).ToArray()));
        var read = ReadProtocolOk(bytes);
        Assert.That(read.loginMode, Is.EqualTo(LoginMode.Unspecified));
        Assert.That(read.allowUnsafeActions, Is.True);
    }

    [TestCase(LoginMode.None, (byte)1)]
    [TestCase(LoginMode.Accounts, (byte)3)]
    public void ProtocolOk_FlagOn_WithAMode_WritesTheModeThenTheFlag(LoginMode mode, byte modeByte)
    {
        var bytes = WriteProtocolOk(new ServerProtocolOkPacket(true, true)
            { autosaveInterval = 5f, autosaveUnit = AutosaveUnit.Minutes, loginMode = mode, allowUnsafeActions = true });

        Assert.That(bytes, Is.EqualTo(TodaysProtocolOk.Append(modeByte).Append((byte)1).ToArray()));
        Assert.That(ReadProtocolOk(bytes).loginMode, Is.EqualTo(mode));
        Assert.That(ReadProtocolOk(bytes).allowUnsafeActions, Is.True);
    }

    [TestCase((byte)0)]
    [TestCase((byte)2)]
    [TestCase((byte)255)]
    public void ProtocolOk_ATrailingFlagByteOtherThanOne_ReadsAsOff(byte flag)
    {
        var read = ReadProtocolOk(TodaysProtocolOk.Append((byte)3).Append(flag).ToArray());
        Assert.That(read.loginMode, Is.EqualTo(LoginMode.Accounts));
        Assert.That(read.allowUnsafeActions, Is.False);
    }

    [Test]
    public void ProtocolOk_AModeByteAlone_ReadsAsOff() =>
        Assert.That(ReadProtocolOk(TodaysProtocolOk.Append((byte)2).ToArray()).allowUnsafeActions, Is.False);
}
