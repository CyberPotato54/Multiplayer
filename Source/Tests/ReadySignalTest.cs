using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The ready signal: server.started names the build, server.ready comes once per run when friends would be admitted.
[TestFixture]
public class ReadySignalTest
{
    private static readonly DateTime Pinned = new(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private ModPin pin = null!;
    private ReadySignal ready = null!;
    private EventRecorder events = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Pinned;
        SetPin(PinMode.On);
        pin = server.modPin = new ModPin(server, dir.Path);
        ready = server.readySignal = new ReadySignal(server);
        server.EverySecond += ready.OnSecond;
        events = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void SetPin(PinMode mode) =>
        HistoryTestSettings.Change(server, s => s with { Mods = s.Mods with { Pin = mode } });

    private static ClientInitDataPacket Packet(int seed = 1)
    {
        var packet = new ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".4633",
            debugOnlySyncCmds = [1, 2],
            hostOnlySyncCmds = [3],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = Enumerable.Range(0, 2)
                .Select(i => new KeyedDefInfo { name = $"Def{i}", count = 10 + i, hash = seed * 100 + i }).ToArray(),
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        return packet;
    }

    private void WritePin(string build)
    {
        File.WriteAllBytes(pin.FilePath, ModPin.Encode(ModPin.PayloadOf(Packet()), "dylan", Pinned));
        File.WriteAllText(pin.BuildFilePath,
            build + "\n" + HistoryText.Sha256Hex(File.ReadAllBytes(pin.FilePath)) + "\n");
    }

    private void AddAdminAccount()
    {
        File.WriteAllText(Path.Combine(dir.Path, AccountFile.FileName),
            AccountFile.Serialize([new Account("dylan", "Dylan", TestLogin.Verifier("dylan-password-0000").Format(), "2026-11-01", Admin: true,
                Created: "2026-11-01")]));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
    }

    private void Supply(ServerPlayer supplier, ClientInitDataPacket packet)
    {
        server.SetInitData(ModPin.InitDataOf(packet));
        pin.OnSupplied(supplier, packet);
    }

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) server.RaiseEverySecond();
    }

    private ServerEvent Event(string kind) => events.Events.Single(e => e.Kind == kind);

    [Test]
    public void StartedText_NamesTheBuild() =>
        Assert.That(ReadySignal.StartedText(false), Is.EqualTo($"The server started on build {MpVersion.Version}."));

    [Test]
    public void StartedText_WhileFriendsWait_AddsTheNote() =>
        Assert.That(ReadySignal.StartedText(true), Is.EqualTo(
            $"The server started on build {MpVersion.Version}. Friends can join after an admin's first join."));

    [Test]
    public void ReadyText_NamesTheBuild() =>
        Assert.That(ReadySignal.ReadyText(), Is.EqualTo($"Build {MpVersion.Version} is ready. Friends can join."));

    [Test]
    public void AdmitsEveryoneThrowing_StillRaisesStartedWithoutWaiting()
    {
        var errors = new List<string>();
        ServerLog.error = errors.Add;
        server.standaloneSettings = null!;

        Assert.DoesNotThrow(() => ready.RaiseStarted());

        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));
        Assert.That(Event("server.started").Data!["waits"], Is.EqualTo("false"));
        Assert.That(ready.Raised, Is.False);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("NullReferenceException"));
    }

    [Test]
    public void APinLoadedAtStart_RaisesReadyRightAfterStarted()
    {
        WritePin(MpVersion.Version);
        pin.LoadAtStart();

        ready.RaiseStarted();

        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started", "server.ready" }));
        Assert.That(Event("server.started").Text, Is.EqualTo(ReadySignal.StartedText(false)));
        Assert.That(Event("server.started").Data!["build"], Is.EqualTo(MpVersion.Version));
        Assert.That(Event("server.started").Data!["protocol"], Is.EqualTo(MpVersion.Protocol.ToString()));
        Assert.That(Event("server.started").Data!["waits"], Is.EqualTo("false"));
        Assert.That(Event("server.ready").Text, Is.EqualTo(ReadySignal.ReadyText()));
        Assert.That(Event("server.ready").Data!["build"], Is.EqualTo(MpVersion.Version));
        Assert.That(ready.Raised, Is.True);
    }

    [Test]
    public void PinOnWithoutReference_ReadyWaitsForTheAdminsJoin()
    {
        AddAdminAccount();
        pin.LoadAtStart();

        ready.RaiseStarted();

        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));
        Assert.That(Event("server.started").Text, Is.EqualTo(ReadySignal.StartedText(true)));
        Assert.That(Event("server.started").Data!["waits"], Is.EqualTo("true"));
        Seconds(3);
        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));

        Supply(TestServers.AddPlayingPlayer(server, "dylan", true, true), Packet());
        Seconds(1);

        Assert.That(events.Kinds, Does.Contain("server.ready"));
        Seconds(5);
        Assert.That(events.Kinds.Count(k => k == "server.ready"), Is.EqualTo(1));
    }

    [Test]
    public void AfterABuildChange_ReadyComesAtTheAdminsWorldRequest()
    {
        AddAdminAccount();
        WritePin("0.11.5+0000000");
        pin.LoadAtStart();
        Assert.That(pin.BuildChanged, Is.True);
        ready.RaiseStarted();
        var dylan = TestServers.AddPlayingPlayer(server, "dylan", true, true);

        Supply(dylan, Packet(seed: 2));
        Seconds(1);
        Assert.That(pin.PendingBy, Is.EqualTo("dylan"));
        Assert.That(events.Kinds, Does.Not.Contain("server.ready"));

        pin.OnWorldRequest(dylan);
        Seconds(1);

        Assert.That(events.Kinds, Does.Contain("server.ready"));
        Assert.That(events.Kinds.Count(k => k == "server.ready"), Is.EqualTo(1));
    }

    [Test]
    public void ReadyComesOncePerRun()
    {
        WritePin(MpVersion.Version);
        pin.LoadAtStart();
        ready.RaiseStarted();
        Assert.That(events.Kinds.Count(k => k == "server.ready"), Is.EqualTo(1));

        server.ClearInitData();
        Seconds(1);
        Supply(TestServers.AddPlayingPlayer(server, "dylan", true, true), Packet(seed: 3));
        Seconds(10);

        Assert.That(events.Kinds.Count(k => k == "server.ready"), Is.EqualTo(1));
    }

    [Test]
    public void PinOffWithoutAnAdminAccount_IsReadyAtStart()
    {
        SetPin(PinMode.Off);

        ready.RaiseStarted();

        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started", "server.ready" }));
        Assert.That(Event("server.started").Data!["waits"], Is.EqualTo("false"));
    }

    [Test]
    public void PinOffWithAnAdminAccount_WaitsForTheFirstJoin()
    {
        SetPin(PinMode.Off);
        AddAdminAccount();

        ready.RaiseStarted();
        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));
        Assert.That(Event("server.started").Text, Is.EqualTo(ReadySignal.StartedText(true)));
        Seconds(3);
        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));

        Supply(TestServers.AddPlayingPlayer(server, "dylan", true, true), Packet());
        Seconds(1);

        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started", "server.ready" }));
    }

    [Test]
    public void InBootstrapMode_NoReadyEvent()
    {
        server.BootstrapMode = true;

        ready.RaiseStarted();
        Seconds(5);
        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started" }));
        Assert.That(Event("server.started").Text, Is.EqualTo(ReadySignal.StartedText(false)));

        // Leaving bootstrap mode shows that OnSecond ran and held back only because of the mode.
        server.BootstrapMode = false;
        SetPin(PinMode.Off);
        Seconds(1);
        Assert.That(events.Kinds, Does.Contain("server.ready"));
    }

    [Test]
    public void OnSecondBeforeStarted_RaisesNothing()
    {
        SetPin(PinMode.Off);

        ready.OnSecond();
        Assert.That(events.Events, Is.Empty);

        ready.RaiseStarted();
        Assert.That(events.Kinds, Is.EqualTo(new[] { "server.started", "server.ready" }));
    }
}
