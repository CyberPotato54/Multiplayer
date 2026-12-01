using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
public class PageServiceTest
{
    private TempDataDir dir = null!;
    private List<string> errors = null!;
    private MultiplayerServer server = null!;
    private PageService service = null!;
    private ServerPlayer ann = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        errors = [];
        ServerLog.error = errors.Add;
        server = TestServers.Standalone(dir.Path);
        PageModule.AfterLoad(new ServerHost(server, dir.Path, []));
        service = PageModule.For(server)!;
        ann = AccountTestPlayers.AddPlaying(server, "ann");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static IReadOnlyList<PageRow> Rows(params string[] first) => first.Select(f => new PageRow(f)).ToList();

    private static CapturingConnection ConnOf(ServerPlayer player) => AccountTestPlayers.Conn(player);

    private static void Request(ServerPlayer player, byte kind) =>
        ((ServerPlayingState)player.conn.StateObj!).HandlePageRequest(new ClientPageRequestPacket(kind));

    private static List<ServerPagePacket> Pages(ServerPlayer player) => ConnOf(player).Sent
        .Where(p => p.Id == Packets.Server_Page)
        .Select(p =>
        {
            var packet = new ServerPagePacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return packet;
        })
        .ToList();

    [Test]
    public void ARegisteredKind_IsAnsweredWithItsRows()
    {
        foreach (var kind in new[] { PageKind.Board, PageKind.Chronicle, PageKind.Summary })
        {
            var name = kind.ToString();
            service.Register(kind, _ => Rows(name, "second"));
        }

        Request(ann, (byte)PageKind.Chronicle);

        var pages = Pages(ann);
        Assert.That(pages, Has.Count.EqualTo(1));
        Assert.That(pages[0].kind, Is.EqualTo((byte)PageKind.Chronicle));
        Assert.That(pages[0].rows.Select(r => r.f0), Is.EqualTo(new[] { "Chronicle", "second" }));
    }

    [Test]
    public void EachKind_GetsItsOwnProvider()
    {
        service.Register(PageKind.Board, _ => Rows("board"));
        service.Register(PageKind.Summary, _ => Rows("summary"));

        Request(ann, (byte)PageKind.Summary);
        Request(ann, (byte)PageKind.Board);

        Assert.That(Pages(ann).Select(p => (p.kind, p.rows[0].f0)),
            Is.EqualTo(new[] { ((byte)PageKind.Summary, "summary"), ((byte)PageKind.Board, "board") }));
    }

    [Test]
    public void TheProvider_GetsTheAskingPlayer()
    {
        var ben = AccountTestPlayers.AddPlaying(server, "ben");
        service.Register(PageKind.Summary, p => Rows(p.Username));

        Request(ben, (byte)PageKind.Summary);

        Assert.That(Pages(ben)[0].rows[0].f0, Is.EqualTo("ben"));
        Assert.That(Pages(ann), Is.Empty);
    }

    [Test]
    public void TheRegistryStartsEmpty_SoAKnownKindWithoutAProviderGetsNothing()
    {
        Assert.That(service.Has(PageKind.Board), Is.False);

        Request(ann, (byte)PageKind.Board);

        Assert.That(ConnOf(ann).Sent.Where(p => p.Id == Packets.Server_Page), Is.Empty);
        Assert.That(ConnOf(ann).Goodbye, Is.Null);
        Assert.That(errors, Is.Empty);
    }

    [TestCase((byte)0)]
    [TestCase((byte)4)]
    [TestCase((byte)255)]
    public void AnUnknownKind_GetsNothingAndStaysConnected(byte kind)
    {
        service.Register(PageKind.Board, _ => Rows("board"));

        Request(ann, kind);

        Assert.That(Pages(ann), Is.Empty);
        Assert.That(ConnOf(ann).Goodbye, Is.Null);
    }

    [Test]
    public void MoreThan64Rows_AreCutTo64()
    {
        service.Register(PageKind.Board, _ => Enumerable.Range(0, 70).Select(i => new PageRow("row " + i)).ToList());

        Request(ann, (byte)PageKind.Board);

        var rows = Pages(ann).Single().rows;
        Assert.That(rows, Has.Length.EqualTo(ServerPagePacket.MaxRows));
        Assert.That(rows[63].f0, Is.EqualTo("row 63"));
    }

    [Test]
    public void ALongOrMissingField_IsCutToItsLimitSoThePacketAlwaysWrites()
    {
        var wide = new string('é', 200);
        service.Register(PageKind.Board, _ => new List<PageRow>
        {
            new(new string('a', 500), null!, wide, "", "ok", new string('€', 100))
        });

        Request(ann, (byte)PageKind.Board);

        var row = Pages(ann).Single().rows.Single();
        Assert.That(row.f0, Has.Length.EqualTo(PageRow.MaxFieldBytes));
        Assert.That(row.f1, Is.EqualTo(""));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(row.f2), Is.EqualTo(PageRow.MaxFieldBytes));
        Assert.That(row.f4, Is.EqualTo("ok"));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(row.f5), Is.LessThanOrEqualTo(PageRow.MaxFieldBytes));
    }

    [Test]
    public void AProviderThatReturnsNull_SendsAnEmptyPage()
    {
        service.Register(PageKind.Board, _ => null!);

        Request(ann, (byte)PageKind.Board);

        Assert.That(Pages(ann).Single().rows, Is.Empty);
    }

    [Test]
    public void EachRequest_SpendsTheChatBucket()
    {
        service.Register(PageKind.Board, _ => Rows("board"));
        var burst = ann.traffic.BucketOf(Relay.Chat).Capacity;

        for (var i = 0; i < burst + 5; i++)
            Request(ann, (byte)PageKind.Board);

        Assert.That(Pages(ann), Has.Count.EqualTo(burst));
    }

    [Test]
    public void ARequestForAnUnknownKind_AlsoSpendsTheChatBucket()
    {
        service.Register(PageKind.Board, _ => Rows("board"));
        var burst = ann.traffic.BucketOf(Relay.Chat).Capacity;

        for (var i = 0; i < burst; i++)
            Request(ann, 200);
        Request(ann, (byte)PageKind.Board);

        Assert.That(Pages(ann), Is.Empty);
    }

    [Test]
    public void AHostedGame_IgnoresTheRequestAndHasNoService()
    {
        var hosted = TestServers.Hosted("host");
        PageModule.AfterLoad(new ServerHost(hosted, dir.Path, []));
        var guest = AccountTestPlayers.AddPlaying(hosted, "ann");

        Request(guest, (byte)PageKind.Board);

        Assert.That(PageModule.For(hosted), Is.Null);
        Assert.That(hosted.pages, Is.Null);
        Assert.That(Pages(guest), Is.Empty);
        Assert.That(ConnOf(guest).Goodbye, Is.Null);
    }

    [Test]
    public void AProviderThatThrows_IsLoggedByTypeAndThePlayerStaysConnected()
    {
        service.Register(PageKind.Board, _ => throw new InvalidOperationException("secret detail"));
        service.Register(PageKind.Summary, _ => Rows("fine"));

        Request(ann, (byte)PageKind.Board);
        Request(ann, (byte)PageKind.Summary);

        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain(nameof(InvalidOperationException)).And.Contain("ann"));
        Assert.That(errors[0], Does.Not.Contain("secret detail"));
        Assert.That(ConnOf(ann).Goodbye, Is.Null);
        Assert.That(Pages(ann).Single().kind, Is.EqualTo((byte)PageKind.Summary));
    }

    [Test]
    public void ASecondProviderForTheSameKind_ReplacesTheFirst()
    {
        service.Register(PageKind.Board, _ => Rows("first"));
        service.Register(PageKind.Board, _ => Rows("second"));

        Request(ann, (byte)PageKind.Board);

        Assert.That(Pages(ann).Single().rows.Single().f0, Is.EqualTo("second"));
    }

    [Test]
    public void TheRequestPacket_ReachesTheHandlerThroughTheConnection()
    {
        service.Register(PageKind.Board, _ => Rows("board"));
        var serialized = new ClientPageRequestPacket((byte)PageKind.Board).Serialize();

        ann.conn.HandleReceiveRaw(new ByteReader([(byte)serialized.id, .. serialized.data]), true);

        Assert.That(Pages(ann).Single().rows.Single().f0, Is.EqualTo("board"));
    }

    [Test]
    public void ARequestFromAPlayerWhoIsNotPlayingYet_ReachesNoProvider()
    {
        // The joining state has no handler for the request, so the connection refuses it as any unknown packet.
        var called = false;
        service.Register(PageKind.Board, _ =>
        {
            called = true;
            return Rows("board");
        });
        var joining = AccountTestPlayers.AddJoining(server, "ben");
        var serialized = new ClientPageRequestPacket((byte)PageKind.Board).Serialize();

        Assert.Throws<PacketReadException>(() =>
            joining.conn.HandleReceiveRaw(new ByteReader([(byte)serialized.id, .. serialized.data]), true));

        Assert.That(called, Is.False);
        Assert.That(Pages(joining), Is.Empty);
    }

    [Test]
    public void TheModuleRunner_SetsTheServiceOnAStandaloneServer()
    {
        var other = TestServers.Standalone(dir.Path);

        ServerModules.Run(ServerPhase.AfterLoad, new ServerHost(other, dir.Path, []));

        Assert.That(PageModule.For(other), Is.Not.Null);
        Assert.That(other.pages, Is.SameAs(PageModule.For(other)));
    }

    [Test]
    public void ASecondLoad_ReplacesTheService()
    {
        var first = PageModule.For(server);

        PageModule.AfterLoad(new ServerHost(server, dir.Path, []));

        Assert.That(PageModule.For(server), Is.Not.SameAs(first));
        Assert.That(server.pages, Is.SameAs(PageModule.For(server)));
    }
}
