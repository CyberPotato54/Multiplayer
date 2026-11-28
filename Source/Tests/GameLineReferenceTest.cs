using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// T6a final review I-1: a joiner whose game runs another RimWorld line (a RimWorld 1.7 game that loaded the 1.6
/// build, which speaks the same protocol) never supplies, replaces or pins a standalone server's reference, and a
/// stored reference of another line is not loaded. Written for whichever line builds it: the other line comes from
/// GameLine.Name.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GameLineReferenceTest
{
    private static string Other => GameLine.Name == "1.6" ? "1.7" : "1.6";
    private static string OtherVersion => Other + ".4871 rev1190";
    private static string ThisVersion => GameLine.Name + ".4633";

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private readonly List<string> logs = [];

    private class JoinerConnection(string name) : ConnectionBase
    {
        public ServerDisconnectPacket? goodbye;
        public bool closed;
        private readonly string name = name;

        public string? Text => goodbye is { reason: MpDisconnectReason.GenericKeyed } bye
            ? new ByteReader(bye.data).ReadString()
            : null;

        protected override void SendRaw(byte[] raw, bool reliable) { }
        protected override void OnClose(ServerDisconnectPacket? bye) { closed = true; goodbye = bye; }
        public override string ToString() => name;
    }

    private class CapturingSender : ConnectionBase
    {
        public readonly List<byte[]> sent = new();
        protected override void SendRaw(byte[] raw, bool reliable) => sent.Add(raw);
        protected override void OnClose(ServerDisconnectPacket? goodbye) { }
    }

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs.Clear();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone(dir.Path);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ClientInitDataPacket Packet(string version) => new()
    {
        rwVersion = version,
        debugOnlySyncCmds = [],
        hostOnlySyncCmds = [],
        modCtorRoundMode = RoundModeEnum.ToNearest,
        staticCtorRoundMode = RoundModeEnum.ToNearest,
        defInfos = [],
        includeConfigs = false,
        rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize([])
    };

    private static void Receive(ConnectionBase conn, SerializedPacket packet)
    {
        var sender = new CapturingSender();
        sender.SendFragmented(packet.id, packet.data);
        foreach (var raw in sender.sent)
            conn.HandleReceiveRaw(new ByteReader(raw), true);
    }

    // A joiner that has sent its protocol version and username, so the server asks it for init data.
    private JoinerConnection LogIn(string name)
    {
        var conn = new JoinerConnection(name);
        server.playerManager.OnConnected(conn);
        conn.ChangeState(ConnectionStateEnum.ServerJoining);
        Receive(conn, ClientProtocolPacket.Current().Serialize());
        Receive(conn, new ClientUsernamePacket(name).Serialize());
        return conn;
    }

    private void PinOn()
    {
        HistoryTestSettings.Change(server, h => h with { Mods = h.Mods with { Pin = PinMode.On } });
        server.modPin = new ModPin(server, dir.Path);
    }

    private static string Expected(string joinerVersion) =>
        $"This server runs RimWorld {GameLine.Name}, and your game runs RimWorld {joinerVersion}. The two versions " +
        $"cannot play together. To join this server, start RimWorld {GameLine.Name}. " +
        GameLineTexts.SteamBranchStep(GameLine.Name);

    // --- The text ---

    [Test]
    public void TheText_NamesThisBuildsLineAndTheJoinersVersion() =>
        Assert.That(GameLineTexts.JoinerOfAnotherLine(OtherVersion), Is.EqualTo(Expected(OtherVersion)));

    [Test]
    public void TheText_ShowsTheJoinersVersionCleaned() =>
        Assert.That(GameLineTexts.JoinerOfAnotherLine(Other + ".1\u0007<b>"), Is.EqualTo(Expected(Other + ".1b")));

    [TestCase("")]
    [TestCase(null)]
    [TestCase("abc")]
    [TestCase("1")]
    [TestCase("1.")]
    public void AVersionWithoutALine_GivesNoText(string? version) =>
        Assert.That(GameLineTexts.JoinerOfAnotherLine(version), Is.Null);

    [Test]
    public void AVersionOfThisLine_GivesNoText() =>
        Assert.That(GameLineTexts.JoinerOfAnotherLine(ThisVersion + " rev1190"), Is.Null);

    // --- The first joiner's init data ---

    [Test]
    public void AJoinerOfTheOtherLine_IsRefused_AndDoesNotSetTheReference()
    {
        var first = LogIn("first");
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Requested));

        Receive(first, Packet(OtherVersion).Serialize());

        Assert.That(server.InitData, Is.Null);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        Assert.That(first.closed, Is.True);
        Assert.That(first.Text, Is.EqualTo(Expected(OtherVersion)));
        Assert.That(logs, Has.Some.EqualTo(
            $"Refused the init data of first: its game runs RimWorld {OtherVersion}, and this server is for RimWorld " +
            $"{GameLine.Name}. The server keeps running and asks the next joiner for its init data."));

        // The next joiner of this build's line is asked and sets the reference.
        var second = LogIn("second");
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Requested));
        Receive(second, Packet(ThisVersion).Serialize());
        Assert.That(second.closed, Is.False);
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(ThisVersion));
    }

    [Test]
    public void AJoinerOfThisLine_SetsTheReference()
    {
        var first = LogIn("first");
        Receive(first, Packet(ThisVersion + " rev1190").Serialize());

        Assert.That(first.closed, Is.False);
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(ThisVersion + " rev1190"));
    }

    [TestCase("")]
    [TestCase("abc")]
    public void AJoinerWithAVersionWithoutALine_SetsTheReferenceAsBefore(string version)
    {
        var first = LogIn("first");
        Receive(first, Packet(version).Serialize());

        Assert.That(first.closed, Is.False);
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(version));
    }

    [Test]
    public void AHostedGame_TakesItsHostsVersionAsBefore()
    {
        server = TestServers.Hosted("first");
        var first = LogIn("first");
        Receive(first, Packet(OtherVersion).Serialize());

        Assert.That(first.closed, Is.False);
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(OtherVersion));
    }

    // --- The pin ---

    [Test]
    public void WithPinOn_AnArmedAdminOfTheOtherLine_PinsNothing()
    {
        PinOn();
        server.modPin!.IsVerified = _ => true;
        server.modPin.Arm("first", "console");
        var first = LogIn("first");

        Receive(first, Packet(OtherVersion).Serialize());

        Assert.That(first.Text, Is.EqualTo(Expected(OtherVersion)));
        Assert.That(server.InitData, Is.Null);
        Assert.That(File.Exists(server.modPin.FilePath), Is.False);
        Assert.That(server.modPin.ArmedName, Is.EqualTo("first"));
    }

    [Test]
    public void AnArmedReplacementOfTheOtherLine_IsRefused_AndTheReferenceStays()
    {
        PinOn();
        server.SetInitData(ModPin.InitDataOf(Packet(ThisVersion)));
        server.modPin!.IsVerified = _ => true;
        server.modPin.Arm("first", "console");
        var first = LogIn("first");

        Receive(first, Packet(OtherVersion).Serialize());

        Assert.That(first.Text, Is.EqualTo(Expected(OtherVersion)));
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(ThisVersion));
        Assert.That(File.Exists(server.modPin.FilePath), Is.False);
        Assert.That(logs, Has.Some.EqualTo(
            $"Refused the init data of first: its game runs RimWorld {OtherVersion}, and this server is for RimWorld " +
            $"{GameLine.Name}. The mod reference stays as it is."));
    }

    [Test]
    public void ReplaceWithAListOfTheOtherLine_StoresNothing()
    {
        PinOn();
        server.SetInitData(ModPin.InitDataOf(Packet(ThisVersion)));
        var admin = TestServers.AddPlayingPlayer(server, "dylan", verified: true, admin: true);

        Assert.That(server.modPin!.Replace(admin, Packet(OtherVersion)), Is.False);

        Assert.That(server.InitData!.RwVersion, Is.EqualTo(ThisVersion));
        Assert.That(File.Exists(server.modPin.FilePath), Is.False);
        Assert.That(logs, Has.Some.EqualTo(
            $"Mods: the mod list of dylan is for RimWorld {OtherVersion}. This server is for RimWorld " +
            $"{GameLine.Name}, so the mod reference stays as it is."));
    }

    // The safer choice of the two: the start does not load such a pin, keeps modpin.bin on disk and waits for an admin
    // as after a build change. Setting the file aside as unreadable would lose it.
    [Test]
    public void AStoredReferenceOfTheOtherLine_IsNotLoaded_AndTheFileStays()
    {
        PinOn();
        var bytes = ModPin.Encode(ModPin.PayloadOf(Packet(OtherVersion)), "dylan",
            new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc));
        File.WriteAllBytes(server.modPin!.FilePath, bytes);
        File.WriteAllText(server.modPin.BuildFilePath, MpVersion.Version + "\n" + HistoryText.Sha256Hex(bytes) + "\n");

        server.modPin.LoadAtStart();

        Assert.That(server.InitData, Is.Null);
        Assert.That(server.modPin.Pinned, Is.False);
        Assert.That(server.modPin.BuildChanged, Is.True);
        Assert.That(server.modPin.WaitsForAdmin, Is.True);
        Assert.That(File.ReadAllBytes(server.modPin.FilePath), Is.EqualTo(bytes));
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.False);
        Assert.That(logs, Has.Some.EqualTo(
            $"Mods: modpin.bin holds a mod reference for RimWorld {OtherVersion}. This server is for RimWorld " +
            $"{GameLine.Name}, so the first verified admin login pins the mod reference again."));
    }

    [Test]
    public void AStoredReferenceOfThisLine_IsLoaded()
    {
        PinOn();
        var bytes = ModPin.Encode(ModPin.PayloadOf(Packet(ThisVersion)), "dylan",
            new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc));
        File.WriteAllBytes(server.modPin!.FilePath, bytes);
        File.WriteAllText(server.modPin.BuildFilePath, MpVersion.Version + "\n" + HistoryText.Sha256Hex(bytes) + "\n");

        server.modPin.LoadAtStart();

        Assert.That(server.InitData!.RwVersion, Is.EqualTo(ThisVersion));
        Assert.That(server.modPin.Pinned, Is.True);
    }
}
