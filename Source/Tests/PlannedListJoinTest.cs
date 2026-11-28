using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Plan M task 5: the planned mod list in the join. After the login and before the mod pin decides, a standalone server
// with a planned list sends it and waits for the client's answer. The fixture is ModPinJoinTest's: the server runs on
// its own thread and the test thread reads only the player count and the clients' volatile statics until the server
// has stopped.
[TestFixture]
[NonParallelizable]
public class PlannedListJoinTest
{
    private static readonly DateTime PinnedAt = new(2026, 11, 14, 19, 0, 0, DateTimeKind.Utc);
    private static readonly BootstrapWorldRules Live = new(true, true, TimeControl.EveryoneControls);

    private const string IdsHeader = "# modlist-planned.ids 1";

    private TempDataDir dir = null!;
    private readonly List<string> logs = [];
    private readonly List<Action> teardown = [];
    private MultiplayerServer server = null!;
    private Thread? serverThread;
    private int port;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        lock (logs) logs.Clear();
        ServerLog.info = s => { lock (logs) logs.Add(s); };
        ServerLog.error = s => { lock (logs) logs.Add(s); };
        PlannedListJoiningState.Reset();
        PinnedJoiningState.Reached = null;
        PinnedJoiningState.DefInfos = [];
        PinnedJoiningState.ExpectJoin = true;
        PinnedJoiningState.Password = null;
    }

    [TearDown]
    public void TearDown()
    {
        StopServer();
        foreach (var action in teardown) action();
        teardown.Clear();
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ClientInitDataPacket Reference() =>
        new()
        {
            rwVersion = GameLine.Name + ".4633",
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new KeyedDefInfo { name = "ThingDef", count = 1, hash = 1 }],
            includeConfigs = false,
            rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize([])
        };

    private static readonly KeyedDefInfo[] ReferenceDefs = [new KeyedDefInfo { name = "ThingDef", count = 1, hash = 1 }];

    // modpin.bin and the modpin.build this build writes for it, so the start loads the pin.
    private void WritePin(ClientInitDataPacket packet)
    {
        var bytes = ModPin.Encode(ModPin.PayloadOf(packet), "dylan", PinnedAt);
        File.WriteAllBytes(Path.Combine(dir.Path, ModPin.FileName), bytes);
        File.WriteAllText(Path.Combine(dir.Path, ModPin.BuildFileName),
            MpVersion.Version + "\n" + HistoryText.Sha256Hex(bytes) + "\n");
    }

    // The planned list in file order, and one Workshop id for example.beta that an earlier admin's game gave, so the
    // server sends the list to a joiner it does not ask for ids.
    private void WritePlanned()
    {
        File.WriteAllText(dir.File(PlannedModListFile.FileName),
            "<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>example.beta</li><li>example.alpha</li>" +
            "</activeMods></ModsConfigData>");
        File.WriteAllText(dir.File(PlannedModList.IdsFileName), IdsHeader + "\nexample.beta\t2002\tu\tBeta\n");
    }

    private static void LoadPlanned(MultiplayerServer s, string path)
    {
        s.plannedMods = new PlannedModList(s, path);
        s.plannedMods.Load();
    }

    private void Start(Action<MultiplayerServer> arrange)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test",
            direct = true,
            directAddress = "127.0.0.1:0",
            lan = false,
            autoJoinPoint = 0
        })
        {
            running = true
        };
        server.worldData.savedGame = Array.Empty<byte>();
        server.IsStandaloneServer = true;
        server.modPin = new ModPin(server, dir.Path);

        Assert.That(server.settings.TryParseEndpoints(out var endpoints), Is.Null);
        Assert.That(LiteNetManager.Create(server, endpoints, out var liteNet), Is.True);
        server.netManagers.Add(liteNet);
        port = liteNet.netManagers[0].manager.LocalPort;

        arrange(server);

        serverThread = new Thread(server.Run) { IsBackground = true };
        server.serverThread = serverThread;
        serverThread.Start();
    }

    private void StopServer()
    {
        if (serverThread == null) return;
        server.running = false;
        serverThread.Join(TimeSpan.FromSeconds(5));
        serverThread = null;
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10_000)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }

        return condition();
    }

    private PinnedNetListener Connect(Type stateType, Func<ConnectionBase, MpConnectionState> create)
    {
        var listener = new PinnedNetListener(stateType, create);
        var client = new NetManager(listener);
        client.Start();
        client.Connect("127.0.0.1", port, "");
        teardown.Add(() => client.Stop());
        new Thread(() =>
        {
            while (client.IsRunning)
            {
                client.PollEvents();
                Thread.Sleep(20);
            }
        }) { IsBackground = true }.Start();
        return listener;
    }

    private PinnedNetListener ConnectPlanned() =>
        Connect(typeof(PlannedListJoiningState), c => new PlannedListJoiningState(c));

    private static void PinOn(MultiplayerServer s) =>
        HistoryTestSettings.Change(s, h => h with { Mods = h.Mods with { Pin = PinMode.On } });

    private List<string> Logs()
    {
        lock (logs) return logs.ToList();
    }

    // Pin On without a pin file: the server refuses a joiner who is not a verified admin. The planned list arrives
    // first, so the client can offer the mods before it shows the refusal.
    [Test]
    public void ARefusedJoin_GetsThePlannedListFirst()
    {
        WritePlanned();
        Start(s =>
        {
            PinOn(s);
            LoadPlanned(s, dir.Path);
        });
        PlannedListJoiningState.ExpectJoin = false;
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(PlannedListJoiningState.Reached, Is.EqualTo("planned"));
        Assert.That(PlannedListJoiningState.ReceivedIds,
            Is.EqualTo(new[] { "ludeon.rimworld", "example.beta", "example.alpha" }));
        Assert.That(PlannedListJoiningState.AskIds, Is.False);
        Assert.That(PlannedListJoiningState.Verified, Is.False, "the one id came from an unverified report");
        Assert.That(listener.Received, Does.Contain(Packets.Server_PlannedModList), "the listener sees the list");
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null, "the server refused the join");
        Assert.That(refusal!.Value.Text, Is.EqualTo(ModPin.NoReferenceText));
    }

    // listVerified tells the client whether the server's mod reference is pinned. Without a pin the server takes its
    // reference from the first joiner, so the list is not verified.
    [TestCase(true)]
    [TestCase(false)]
    public void AJoin_GetsThePlannedList_AndJoins_WithListVerifiedFromThePin(bool pinned)
    {
        WritePlanned();
        if (pinned) WritePin(Reference());
        Start(s =>
        {
            if (pinned)
            {
                PinOn(s);
                s.modPin!.LoadAtStart();
            }
            else
            {
                s.SetInitData(ModPin.InitDataOf(Reference()));
            }

            LoadPlanned(s, dir.Path);
        });
        PlannedListJoiningState.DefInfos = ReferenceDefs;
        ConnectPlanned();

        Assert.That(WaitUntil(() => PlannedListJoiningState.Reached == "worldData"), Is.True,
            "reached " + PlannedListJoiningState.Reached);
        Assert.That(PlannedListJoiningState.ReceivedIds,
            Is.EqualTo(new[] { "ludeon.rimworld", "example.beta", "example.alpha" }));
        Assert.That(PlannedListJoiningState.ListVerified, Is.EqualTo(pinned));
        StopServer();
        Assert.That(server.modPin!.Pinned, Is.EqualTo(pinned));
    }

    // The list goes only to a login the server admitted: never after the protocol check alone, never to a wrong
    // password. Two observations: the listener records every packet id that arrives, so a list the test state never
    // reads still counts; and IsVerifiedAdmin, which PacketFor asks first, records whether the server built a list
    // for the joiner at all. The second one matters because LiteNetLib drops a packet queued right before a close, so a
    // list sent just before the protocol refusal never reaches the wire.
    private static void SpyOnPacketFor(MultiplayerServer s, Action built) =>
        s.plannedMods!.IsVerifiedAdmin = _ =>
        {
            built();
            return false;
        };

    [Test]
    public void AProtocolRefusal_GetsNoPlannedList()
    {
        WritePlanned();
        var built = false;
        Start(s =>
        {
            PinOn(s);
            LoadPlanned(s, dir.Path);
            SpyOnPacketFor(s, () => built = true);
        });
        PlannedListJoiningState.Protocol = MpVersion.Protocol + 1;
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        Assert.That(refusal!.Value.Reason, Is.EqualTo(MpDisconnectReason.Protocol));
        Assert.That(listener.Received, Does.Not.Contain(Packets.Server_PlannedModList));
        Assert.That(built, Is.False, "the server built no planned list for the joiner");
        Assert.That(PlannedListJoiningState.ReceivedIds, Is.Null);
    }

    [Test]
    public void AWrongPassword_GetsNoPlannedList()
    {
        WritePlanned();
        var built = false;
        Start(s =>
        {
            PinOn(s);
            TestServers.SetServerPassword(s, "pw");
            LoadPlanned(s, dir.Path);
            SpyOnPacketFor(s, () => built = true);
        });
        PlannedListJoiningState.Password = "wrong";
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        Assert.That(refusal!.Value.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(listener.Received, Does.Contain(Packets.Server_ProtocolOk), "the protocol was accepted");
        Assert.That(listener.Received, Does.Not.Contain(Packets.Server_PlannedModList));
        Assert.That(built, Is.False, "the server built no planned list for the joiner");
        Assert.That(PlannedListJoiningState.ReceivedIds, Is.Null);
    }

    // No modlist-planned.xml: a client that does not know the new packet joins as before.
    [Test]
    public void WithoutAPlannedFile_TheJoinIsAsToday()
    {
        WritePin(Reference());
        Start(s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            LoadPlanned(s, dir.Path);
            s.plannedMods!.IsVerifiedAdmin = _ => true;
        });
        PinnedJoiningState.DefInfos = ReferenceDefs;
        Connect(typeof(PinnedJoiningState), c => new PinnedJoiningState(c));

        Assert.That(WaitUntil(() => PinnedJoiningState.Reached == "worldData"), Is.True,
            "reached " + PinnedJoiningState.Reached);
        StopServer();
        Assert.That(server.plannedMods!.Present, Is.False);
        Assert.That(Logs(), Has.None.StartsWith("Mods: read"));
        Assert.That(Logs(), Has.None.Contain("planned list"));
    }

    [Test]
    public void AnAdminsAnswer_RecordsIds()
    {
        WritePlanned();
        WritePin(Reference());
        Start(s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            LoadPlanned(s, dir.Path);
            s.plannedMods!.IsVerifiedAdmin = p => p.Username == "test1";
        });
        PlannedListJoiningState.DefInfos = ReferenceDefs;
        PlannedListJoiningState.Report =
        [
            new ReportedModCopy { packageId = "example.alpha", name = "Alpha", workshopId = 1001, active = true }
        ];
        ConnectPlanned();

        Assert.That(WaitUntil(() => PlannedListJoiningState.Reached == "worldData"), Is.True,
            "reached " + PlannedListJoiningState.Reached);
        StopServer();

        Assert.That(PlannedListJoiningState.AskIds, Is.True);
        var entries = server.plannedMods!.Entries;
        Assert.That(entries.Single(e => e.PackageId == "example.alpha"),
            Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 1001, true)));
        Assert.That(File.ReadAllText(server.plannedMods.IdsFilePath), Is.EqualTo(
            IdsHeader + "\nexample.alpha\t1001\tv\tAlpha\nexample.beta\t2002\tu\tBeta\n"));
        Assert.That(Logs(), Does.Contain("Mods: test1's game gave Workshop ids for 1 of 2 planned mods."));
    }

    // --- Task 6: a listed friend's login during the setup ---

    private const string ServerPassword = "invite-password-123";
    private const string CarolPassword = "carol-password-123";
    private const string MalloryPassword = "mallory-password-1";
    private const int Iterations = 50000;
    private const int T = MultiplayerServer.NetTicksPerSecond;

    // Bootstrap mode with accounts on, as AccountJoinTest builds them: carol is listed with a password and is no
    // admin, mallory is banned, bob has no password yet. The server password is set.
    private void SetupWithAccounts(MultiplayerServer s)
    {
        s.BootstrapMode = true;
        TestServers.SetServerPassword(s, ServerPassword);
        s.standaloneSettings = SettingsFile.Read("[identity]\naccounts = true").Tables;
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
        [
            new Account("carol", "Carol", PasswordHash.Create(CarolPassword, Iterations), "2026-11-01",
                Created: "2026-11-01"),
            new Account("mallory", "Mallory", PasswordHash.Create(MalloryPassword, Iterations), "2026-11-01",
                Banned: true, Created: "2026-11-01"),
            new Account("bob", "Bob", Created: "2026-11-01"),
        ]));
        var registry = new AccountRegistry(s, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        s.accounts = registry;
        LoadPlanned(s, dir.Path);
    }

    private static readonly Packets[] LaterJoinSteps =
    [
        Packets.Server_UsernameOk, Packets.Server_InitDataRequest, Packets.Server_JoinData,
        Packets.Server_WorldDataStart, Packets.Server_WorldData
    ];

    // Runs action on the server thread and waits for it.
    private void OnServerThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        using var done = new ManualResetEventSlim();
        server.Enqueue(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                failure = ExceptionDispatchInfo.Capture(e);
            }
            finally
            {
                done.Set();
            }
        });
        Assert.That(done.Wait(TimeSpan.FromSeconds(10)), Is.True, "the server thread ran the action");
        failure?.Throw();
    }

    // Deviation 2: during the setup a listed player who proves their own password gets the planned list, answers it,
    // and is then refused as before. Their game's Workshop ids are not asked for and do not count.
    [Test]
    public void ASetupRefusal_OfAProvedFriend_GetsThePlannedListFirst()
    {
        WritePlanned();
        var built = false;
        Start(s =>
        {
            SetupWithAccounts(s);
            SpyOnPacketFor(s, () => built = true);
        });
        PlannedListJoiningState.ExpectJoin = false;
        PlannedListJoiningState.Name = "carol";
        PlannedListJoiningState.Password = CarolPassword;
        PlannedListJoiningState.Report = AlphaReport;
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        Assert.That(PlannedListJoiningState.Reached, Is.EqualTo("planned"));
        Assert.That(PlannedListJoiningState.ReceivedIds,
            Is.EqualTo(new[] { "ludeon.rimworld", "example.beta", "example.alpha" }));
        Assert.That(PlannedListJoiningState.AskIds, Is.False);
        Assert.That(built, Is.True, "the server built the list for carol");
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null, "the server refused the join");
        Assert.That(refusal!.Value.Text, Is.EqualTo(AccountTexts.SetupAdminsOnly));
        Assert.That(listener.Received, Does.Contain(Packets.Server_PlannedModList));
        Assert.That(listener.Received.Intersect(LaterJoinSteps), Is.Empty, "no later join step");

        // Not asked, so the report is ignored: nothing recorded, the ids file as it was.
        Assert.That(server.plannedMods!.Entries.Single(e => e.PackageId == "example.alpha").WorkshopId,
            Is.EqualTo(0UL));
        Assert.That(File.ReadAllText(server.plannedMods.IdsFilePath),
            Is.EqualTo(IdsHeader + "\nexample.beta\t2002\tu\tBeta\n"));
        var log = Logs();
        Assert.That(log, Does.Contain("Login refused for carol: setup allows admins only."));
        Assert.That(log, Does.Contain("Mods: ignored the Workshop ids that Carol sent for the planned list. Only an " +
                                      "admin's game supplies them."));
        Assert.That(log, Has.None.StartsWith("Login: carol"));
    }

    // Ruling 1: the proved-setup refusal is the one refusal that sends Server_LoginResult. It comes before the planned
    // list, and the refusal comes after the answer to the list.
    [Test]
    public void Accounts_ProvedInSetup_GetsResultThenPlannedListThenRefusal()
    {
        WritePlanned();
        Start(SetupWithAccounts);
        PlannedListJoiningState.ExpectJoin = false;
        PlannedListJoiningState.Name = "carol";
        PlannedListJoiningState.Password = CarolPassword;
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();

        var received = listener.Received.ToList();
        var result = received.IndexOf(Packets.Server_LoginResult);
        Assert.That(result, Is.GreaterThan(received.IndexOf(Packets.Server_LoginChallenge)));
        Assert.That(received.IndexOf(Packets.Server_PlannedModList), Is.GreaterThan(result));
        Assert.That(PlannedListJoiningState.LoginProved, Is.True, "the result carried the signature of carol's verifier");
        Assert.That(PlannedListJoiningState.Reached, Is.EqualTo("planned"));
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal!.Value.Text, Is.EqualTo(AccountTexts.SetupAdminsOnly));
    }

    // Only a login that proved its own password gets the list. The spy on IsVerifiedAdmin (PacketFor asks it first)
    // shows the server built nothing for these, whatever reached the wire before the close.
    [TestCase("wrong password")]
    [TestCase("server password only")]
    [TestCase("unlisted")]
    [TestCase("banned")]
    [TestCase("locked")]
    public void ASetupLogin_WithoutItsOwnPassword_GetsNoPlannedList(string attempt)
    {
        WritePlanned();
        var built = false;
        Start(s =>
        {
            SetupWithAccounts(s);
            SpyOnPacketFor(s, () => built = true);
            if (attempt == "locked")
                for (var i = 0; i < LoginLimiter.FailuresToLock; i++)
                    s.accounts!.Logins.Limiter.RecordFailure("carol");
        });
        PlannedListJoiningState.ExpectJoin = false;
        (PlannedListJoiningState.Name, PlannedListJoiningState.Password) = attempt switch
        {
            "wrong password" => ("carol", "guess-password-x"),
            "server password only" => ("bob", ServerPassword),
            "unlisted" => ("zed", ServerPassword),
            "banned" => ("mallory", MalloryPassword),
            _ => ("carol", CarolPassword)
        };
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        var expected = attempt switch
        {
            "wrong password" => null,
            "banned" => AccountTexts.BannedWithReason(null),
            "locked" => AccountTexts.Locked,
            _ => AccountTexts.SetupAdminsOnly
        };
        if (expected == null) Assert.That(refusal!.Value.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        else Assert.That(refusal!.Value.Text, Is.EqualTo(expected));
        Assert.That(listener.Received, Does.Contain(Packets.Server_ProtocolOk), "the protocol was accepted");
        Assert.That(listener.Received, Does.Not.Contain(Packets.Server_PlannedModList));
        Assert.That(built, Is.False, "the server built no planned list for the joiner");
        Assert.That(PlannedListJoiningState.ReceivedIds, Is.Null);
    }

    // A proved friend whose client never answers holds no player slot and is no admin, also after a promotion during
    // the wait. Without a game name the connection counts as not logged in, so the login deadline
    // (UnauthenticatedTimeoutSeconds after the connect) closes it.
    [Test]
    public void AProvedFriend_ThatNeverAnswers_TakesNoSlot_IsNoAdmin_AndTheLoginDeadlineClosesIt()
    {
        WritePlanned();
        Start(s =>
        {
            SetupWithAccounts(s);
            s.settings.maxPlayers = 1;
        });
        PlannedListJoiningState.ExpectJoin = false;
        PlannedListJoiningState.Name = "carol";
        PlannedListJoiningState.Password = CarolPassword;
        PlannedListJoiningState.Reply = "none";
        var listener = ConnectPlanned();
        Assert.That(WaitUntil(() => PlannedListJoiningState.Reached == "planned"), Is.True);

        ServerPlayer carol = null!;
        OnServerThread(() =>
        {
            carol = server.playerManager.Players.Single();
            Assert.That(carol.conn.State, Is.EqualTo(ConnectionStateEnum.ServerJoining));
            Assert.That(carol.Username, Is.Null, "no game name: the login is not admitted");
            Assert.That(carol.Identity, Is.Not.Null);
            Assert.That(carol.Identity!.Name, Is.EqualTo("Carol"));
            Assert.That(carol.Identity.Verified, Is.True);
            Assert.That(carol.Identity.Admin, Is.False);
            Assert.That(carol.IsAdmin, Is.False);
            Assert.That(server.plannedMods!.IsVerifiedAdmin(carol), Is.False);

            // maxPlayers is 1 and carol holds no slot. A logged-in connection would fill it.
            var stranger = IPAddress.Parse("192.0.2.10");
            Assert.That(server.playerManager.OnPreConnect(stranger), Is.Null);
            carol.conn.username = "Carol";
            Assert.That(server.playerManager.OnPreConnect(stranger), Is.EqualTo(MpDisconnectReason.ServerFull));
            carol.conn.username = null;

            // An admin promotes carol while their client waits: the account is an admin now, the connection is not.
            Assert.That(server.accounts!.SetAdmin("carol", true, "test").Status, Is.EqualTo(AccountChangeStatus.Done));
            Assert.That(carol.IsAdmin, Is.False, "a connection that was not admitted is no admin");
            Assert.That(server.plannedMods.IsVerifiedAdmin(carol), Is.False);

            server.playerManager.DropUnauthenticated(
                carol.connectedAtNetTimer + PlayerManager.UnauthenticatedTimeoutSeconds * T - 1);
            Assert.That(server.playerManager.Players, Does.Contain(carol), "the deadline has not passed");
            server.playerManager.DropUnauthenticated(
                carol.connectedAtNetTimer + PlayerManager.UnauthenticatedTimeoutSeconds * T);
            Assert.That(server.playerManager.Players, Does.Not.Contain(carol), "the login deadline closed it");
        });

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(Logs(), Does.Contain($"Disconnected {carol.conn}: no login within " +
                                         $"{PlayerManager.UnauthenticatedTimeoutSeconds} seconds."));
        Assert.That(listener.Received.Intersect(LaterJoinSteps), Is.Empty, "no later join step");
    }

    // With nothing to send (no planned file, or a planned list without any Workshop id for a joiner who is not asked
    // for ids), a proved friend is refused at once, as before this task.
    [TestCase(false)]
    [TestCase(true)]
    public void ASetupRefusal_WithNothingToSend_IsAsToday(bool plannedWithoutIds)
    {
        if (plannedWithoutIds)
            File.WriteAllText(dir.File(PlannedModListFile.FileName),
                "<ModsConfigData><activeMods><li>example.alpha</li></activeMods></ModsConfigData>");
        Start(SetupWithAccounts);
        PlannedListJoiningState.ExpectJoin = false;
        PlannedListJoiningState.Name = "carol";
        PlannedListJoiningState.Password = CarolPassword;
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        Assert.That(server.plannedMods!.Present, Is.EqualTo(plannedWithoutIds));
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        Assert.That(refusal!.Value.Text, Is.EqualTo(AccountTexts.SetupAdminsOnly));
        Assert.That(listener.Received, Does.Not.Contain(Packets.Server_PlannedModList));
        Assert.That(PlannedListJoiningState.Reached, Is.Null);
    }

    // A proved friend's connection takes only the answer to the list. Any other packet closes it, as before a login.
    [Test]
    public void AProvedFriend_ThatSendsAnotherPacket_IsClosed()
    {
        WritePlanned();
        Start(SetupWithAccounts);
        PlannedListJoiningState.ExpectJoin = false;
        PlannedListJoiningState.Name = "carol";
        PlannedListJoiningState.Password = CarolPassword;
        PlannedListJoiningState.Reply = "joinData";
        var listener = ConnectPlanned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        Assert.That(PlannedListJoiningState.Reached, Is.EqualTo("planned"));
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null);
        Assert.That(refusal!.Value.Reason, Is.EqualTo(MpDisconnectReason.ServerPacketRead));
        Assert.That(listener.Received.Intersect(LaterJoinSteps), Is.Empty, "no later join step");
        Assert.That(Logs(), Has.Some.Contains("before login: No handler for packet Client_JoinData"));
    }

    // --- The bootstrap upload and the disconnect, at unit level ---

    private static FieldInfo Configurator =>
        typeof(ServerBootstrapState).GetField("configuratorUsername", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ReportedModCopy[] AlphaReport =
        [new ReportedModCopy { packageId = "example.alpha", name = "Alpha", workshopId = 1001, active = true }];

    // A server in bootstrap mode with accounts off, its planned list loaded, and anna's connection.
    private ServerPlayer BootstrapServerWithAnna()
    {
        WritePlanned();
        server = TestServers.Standalone(dir.Path);
        server.BootstrapMode = true;
        server.running = true;
        Assert.That(server.accounts, Is.Null);
        LoadPlanned(server, dir.Path);
        return server.playerManager.OnConnected(new CapturingConnection("anna"));
    }

    private const string WroteSaveLine = "Bootstrap: wrote save.zip. Configuration complete; stopping server.";

    // anna's game reports AlphaReport in bootstrap mode, arrange runs, then anna uploads a world with the server's
    // rules. The bootstrap paths point into the test's data directory for the upload only.
    private ServerPlayer UploadAsAnna(Action<ServerPlayer> arrange)
    {
        var previous = (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath,
            ServerBootstrapState.SavedWorldPath);
        try
        {
            ServerBootstrapState.SettingsPath = dir.File("settings.toml");
            ServerBootstrapState.SavePath = dir.File("save.zip");
            ServerBootstrapState.SavedWorldPath = Path.Combine(dir.Path, "Saved", "world.dat");
            Configurator.SetValue(null, null);

            var anna = BootstrapServerWithAnna();
            Live.ApplyTo(server.settings);
            File.WriteAllText(ServerBootstrapState.SettingsPath, "gameName = \"x\"\n");
            server.plannedMods!.OnReply(anna, true, AlphaReport);
            Assert.That(server.plannedMods.Entries.Single(e => e.PackageId == "example.alpha").WorkshopId,
                Is.EqualTo(0UL), "held until the upload");
            arrange(anna);

            anna.conn.ChangeState(ConnectionStateEnum.ServerBootstrap);
            ((ServerBootstrapState)anna.conn.StateObj!).HandleSaveData(
                new ClientBootstrapSaveDataPacket(BootstrapSaves.With(Live), []));
            return anna;
        }
        finally
        {
            (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath, ServerBootstrapState.SavedWorldPath) =
                previous;
            Configurator.SetValue(null, null);
        }
    }

    [Test]
    public void TheBootstrapUpload_CommitsTheHeldIds()
    {
        UploadAsAnna(_ => { });

        Assert.That(server.running, Is.False, "the upload stopped the server");
        Assert.That(server.plannedMods!.Entries.Single(e => e.PackageId == "example.alpha"),
            Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 1001, false)));
        Assert.That(File.ReadAllText(server.plannedMods.IdsFilePath), Is.EqualTo(
            IdsHeader + "\nexample.alpha\t1001\tu\tAlpha\nexample.beta\t2002\tu\tBeta\n"));
        var log = Logs();
        var wrote = log.IndexOf(WroteSaveLine);
        var counted = log.IndexOf("Mods: anna's game gave Workshop ids for 1 of 2 planned mods.");
        Assert.That(wrote, Is.GreaterThanOrEqualTo(0));
        Assert.That(counted, Is.GreaterThan(wrote));
    }

    // Lead ruling: a failure while recording the uploader's ids is logged, and the bootstrap still finishes. A null
    // held report (planted through the private field) makes Record throw a NullReferenceException.
    [Test]
    public void ACommitThatThrows_IsLogged_AndTheBootstrapFinishes()
    {
        UploadAsAnna(anna =>
        {
            var held = (Dictionary<ServerPlayer, ReportedModCopy[]>)typeof(PlannedModList)
                .GetField("held", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server.plannedMods)!;
            held[anna] = null!;
        });

        Assert.That(File.Exists(dir.File("save.zip")), Is.True);
        Assert.That(server.running, Is.False, "the upload stopped the server");
        Assert.That(MultiplayerServer.instance, Is.Null, "TryStop ran");
        var log = Logs();
        var failed = log.IndexOf("Mods: could not record the uploader's Workshop ids: NullReferenceException.");
        Assert.That(failed, Is.GreaterThan(log.IndexOf(WroteSaveLine)));
        Assert.That(log.IndexOf(WroteSaveLine), Is.GreaterThanOrEqualTo(0));
    }

    // A connection that leaves drops the report held for it, so nothing of it is recorded later.
    [Test]
    public void ADisconnect_DropsTheHeldReport()
    {
        var anna = BootstrapServerWithAnna();
        server.plannedMods!.OnReply(anna, true, AlphaReport);
        Assert.That(Logs(), Does.Contain("Mods: anna's game sent Workshop ids for the planned list. They count when " +
                                         "anna uploads the world."));

        anna.Disconnect(MpDisconnectReason.Generic);
        Assert.That(server.playerManager.Players, Does.Not.Contain(anna));
        server.plannedMods.CommitUpload(anna);

        Assert.That(server.plannedMods.Entries.Single(e => e.PackageId == "example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(Logs(), Has.None.StartsWith("Mods: anna's game gave Workshop ids"));
        Assert.That(File.ReadAllText(server.plannedMods.IdsFilePath),
            Is.EqualTo(IdsHeader + "\nexample.beta\t2002\tu\tBeta\n"));
    }
}
