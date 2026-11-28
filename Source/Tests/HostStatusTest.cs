using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Task 4 of v0.1.1: the host block, the Attention block and the JSON line of status full and status --json.
[TestFixture]
public class HostStatusTest
{
    private static readonly DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
    private const string Secret = "TOKENSECRET";

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Now;
        server.running = true;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Configure(bool accounts = false, PinMode pin = PinMode.Off, int autosaveMinutes = 0)
    {
        HistoryTestSettings.Change(server, s => s with
        {
            Mods = s.Mods with { Pin = pin },
            History = s.History with { AutosaveMinutes = autosaveMinutes }
        });
        server.standaloneSettings = new StandaloneSettings
        {
            Identity = new IdentitySettings { Accounts = accounts },
            History = server.standaloneSettings.History,
            Ops = server.standaloneSettings.Ops,
            Lag = server.standaloneSettings.Lag
        };
    }

    private HostStatusFacts Gather() => HostStatus.Gather(server);

    private IReadOnlyList<string> Host() => HostStatus.HostLines(Gather());

    private static void Accounts(MultiplayerServer s, string dataDir, params Account[] accounts)
    {
        File.WriteAllText(Path.Combine(dataDir, AccountFile.FileName), AccountFile.Serialize(accounts));
        var registry = new AccountRegistry(s, dataDir, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        s.accounts = registry;
    }

    private static Account WithPassword(string name) =>
        new(name.ToLowerInvariant(), name, TestLogin.Verifier(name + "-password-0000").Format(), "2026-11-01",
            Created: "2026-11-01");

    private static Account NoPassword(string name) => new(name.ToLowerInvariant(), name, Created: "2026-11-01");

    [Test]
    public void BaseLines_AreTodaysFourLines()
    {
        server.gameTimer = 120;
        server.workTicks = 45;
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.mapData[10] = [7, 8, 9];
        server.worldData.lastJoinPointAtTick = 90;
        TestServers.AddPlayingPlayer(server, "host");
        TestServers.AddPlayingPlayer(server, "guest");

        Assert.That(HostStatus.BaseLines(Gather()), Is.EqualTo(new[]
        {
            "Server: running",
            "World: loaded, maps=1, join point=last at tick 90",
            "Ticks: game=120, net=0, work=45",
            "Players: connected=2, joined=2, playing=2"
        }));
    }

    [Test]
    public void HostLines_ShowEachValue()
    {
        Configure(accounts: true, pin: PinMode.On);
        Accounts(server, dir.Path, WithPassword("Dylan"), NoPassword("Bob"), NoPassword("Carl"));
        server.history = Generations.History(server, dir.Path, 51234L * 1024 * 1024 + 5);
        Generations.Write(dir.Path, 1, Now.AddHours(-3), declaredBytes: 800L * 1024 * 1024);
        Generations.Write(dir.Path, 2, Now.AddHours(-1), declaredBytes: 12L * 1024 * 1024);
        server.history.LoadIndex();
        server.evidence = new EvidencePolicy(server);
        server.evidence.SetIncidents(Enumerable.Range(1, 3).Select(i =>
            new IncidentInfo("i" + i, i, Now, 10, "anna", "dylan", "x", 10)).ToList());
        WritePin("Dylan");
        var started = Now.AddMinutes(-134);
        server.hostStatusExtras = () => new HostStatusExtras(started, Now.AddMinutes(-12), "discord.com", "ok 40 s ago");

        var lines = Host();

        Assert.That(lines, Is.EqualTo(new[]
        {
            $"Build {MpVersion.Version}, protocol {MpVersion.Protocol}. Up 2 h 14 min.",
            "Last join point: 12 min ago.",
            $"Pin: pinned by Dylan on {HistoryText.Utc(Now.AddDays(-2))}.",
            "Planned list: none.",
            "Accounts without a password: 2.",
            $"History: 2 generations, 812 of 2048 MiB, newest {HistoryText.Utc(Now.AddHours(-1))}.",
            "Desync incidents: 3.",
            "Webhook: discord.com, last ok 40 s ago.",
            "Free space: 51234 MiB."
        }));
    }

    [Test]
    public void HostLines_ShowTheEmptyForms()
    {
        Assert.That(Host(), Is.EqualTo(new[]
        {
            $"Build {MpVersion.Version}, protocol {MpVersion.Protocol}.",
            "Last join point: none in this run.",
            "Pin: off.",
            "Planned list: none.",
            "Accounts: off.",
            "History: none.",
            "Desync incidents: 0.",
            "Webhook: off.",
            "Free space: unknown."
        }));
    }

    [Test]
    public void HostLines_PinOnWithoutAReference_WaitsForAnAdmin()
    {
        Configure(pin: PinMode.On);
        server.modPin = new ModPin(server, dir.Path);

        Assert.That(Host(), Does.Contain("Pin: waits for an admin's first join."));
    }

    [Test]
    public void HostLines_ShowTheFirstPlannedLine()
    {
        File.WriteAllText(Path.Combine(dir.Path, PlannedModListFile.FileName),
            "<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>example.alpha</li></activeMods></ModsConfigData>");
        server.plannedMods = new PlannedModList(server, dir.Path);
        server.plannedMods.Load();

        var line = Host().Single(l => l.StartsWith("Planned list:"));

        Assert.That(line, Is.EqualTo(server.plannedMods.StatusLines()[0]));
    }

    [Test]
    public void HostLines_WebhookWithoutAResult_SaysNone()
    {
        server.hostStatusExtras = () => new HostStatusExtras(Now, null, "discord.com", "none");

        Assert.That(Host(), Does.Contain("Webhook: discord.com, last none."));
    }

    [TestCase(45, "45 s")]
    [TestCase(720, "12 min")]
    [TestCase(2 * 3600 + 14 * 60, "2 h 14 min")]
    [TestCase(3 * 86400 + 4 * 3600, "3 d 4 h")]
    public void Duration_ShowsTheTwoLargestUnits(int seconds, string expected) =>
        Assert.That(HostStatus.Duration(TimeSpan.FromSeconds(seconds)), Is.EqualTo(expected));

    [Test]
    public void Attention_PinOffWithAccounts()
    {
        Configure(accounts: true);

        Assert.That(Host().TakeLast(2), Is.EqualTo(new[]
        {
            "Attention:",
            "- pin is \"Off\" with accounts on, so the first join after each start must be an admin's. " +
            "See \"After a mod update\" in docs/hosting-unraid.md."
        }));
    }

    [Test]
    public void Attention_TwoAutosaves()
    {
        Configure(autosaveMinutes: 10);

        Assert.That(server.standaloneSettings.History.AutosaveWarning(server.settings.autosaveInterval), Is.Not.Null);
        Assert.That(Host().TakeLast(2), Is.EqualTo(new[]
        {
            "Attention:",
            "- two autosaves are on. See \"The server's autosave\" in docs/hosting-unraid.md."
        }));
    }

    [Test]
    public void Attention_ServerPasswordAfterEveryoneHasOne()
    {
        Configure(accounts: true, pin: PinMode.On);
        Accounts(server, dir.Path, WithPassword("Dylan"), WithPassword("Anna"));
        server.serverVerifier = TestLogin.Verifier("server-password-0000");

        Assert.That(Host().TakeLast(2), Is.EqualTo(new[]
        {
            "Attention:",
            "- the server password is still set and every listed player has a password. " +
            "See \"The server password's life\" in docs/hosting-unraid.md."
        }));
    }

    [Test]
    public void Attention_ServerPassword_NotWhileSomeoneHasNone()
    {
        Configure(accounts: true, pin: PinMode.On);
        Accounts(server, dir.Path, WithPassword("Dylan"), NoPassword("Bob"));
        server.serverVerifier = TestLogin.Verifier("server-password-0000");

        Assert.That(Host(), Does.Not.Contain("Attention:"));
    }

    [Test]
    public void NoAttentionBlock_WhenNothingApplies()
    {
        Assert.That(Host(), Does.Not.Contain("Attention:"));
        Assert.That(Gather().Attention, Is.Empty);
    }

    [Test]
    public void NoSecret_InLinesOrJson()
    {
        Configure(accounts: true, pin: PinMode.On);
        var dylan = WithPassword("Dylan");
        Accounts(server, dir.Path, dylan, NoPassword("Bob"));
        server.serverVerifier = TestLogin.Verifier("server-password-0000");
        var verifierText = server.serverVerifier.Format();
        var extras = new HostStatusExtras(Now.AddHours(-1), Now,
            new Uri("https://discord.com/api/webhooks/123/" + Secret).Host, "ok 5 s ago");
        server.hostStatusExtras = () => extras;
        var facts = Gather();

        var everything = string.Join("\n", HostStatus.BaseLines(facts).Concat(HostStatus.HostLines(facts))) + "\n" +
                         HostStatus.Json(facts) + "\n" + facts + "\n" + extras;

        Assert.That(everything, Does.Contain("discord.com"));
        Assert.That(everything, Does.Not.Contain(Secret));
        Assert.That(everything, Does.Not.Contain("/api/webhooks"));
        Assert.That(everything, Does.Not.Contain("scram-sha256$"));
        Assert.That(everything, Does.Not.Contain(dylan.Hash!));
        Assert.That(everything, Does.Not.Contain(verifierText));
    }

    [Test]
    public void PinnedByName_IsCleaned()
    {
        Configure(pin: PinMode.On);
        WritePin("Dy‮lan");

        Assert.That(Host().Single(l => l.StartsWith("Pin:")), Does.Contain("pinned by Dy?lan on"));
    }

    [Test]
    public void PinnedByName_DropsRichTextTags()
    {
        Configure(pin: PinMode.On);
        WritePin("<b>Name</b>");

        var pinLine = Host().Single(l => l.StartsWith("Pin:"));

        Assert.That(pinLine, Does.StartWith("Pin: pinned by Name on"));
        Assert.That(HostStatus.Json(Gather()), Does.Contain("pinned by Name on").And.Not.Contain("<color"));
    }

    [Test]
    public void Attention_ServerPassword_NotWhenEveryAccountIsBanned()
    {
        Configure(accounts: true, pin: PinMode.On);
        Accounts(server, dir.Path, new Account("mallory", "Mallory", Banned: true, BanReason: "x", Created: "2026-11-01"));
        server.serverVerifier = TestLogin.Verifier("server-password-0000");

        Assert.That(Host(), Does.Not.Contain("Attention:"));
    }

    [Test]
    public void Gather_WithAThrowingHostOnlySource_ShowsUnknownAndStillAnswers()
    {
        server.hostStatusExtras = () => throw new InvalidOperationException("boom");

        var facts = Gather();
        var lines = HostStatus.HostLines(facts);

        Assert.That(lines, Does.Contain($"Build {MpVersion.Version}, protocol {MpVersion.Protocol}. Up unknown."));
        Assert.That(lines, Does.Contain("Last join point: unknown."));
        Assert.That(lines, Does.Contain("Webhook: unknown."));
        Assert.That(lines, Does.Contain("Pin: off."));
        using var doc = JsonDocument.Parse(HostStatus.Json(facts));
        Assert.That(doc.RootElement.GetProperty("uptimeSeconds").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(doc.RootElement.GetProperty("webhook").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(doc.RootElement.GetProperty("running").GetBoolean(), Is.True);
    }

    [Test]
    public void GatherBase_DoesNotTouchTheHostOnlySources()
    {
        var calls = 0;
        server.hostStatusExtras = () => { calls++; throw new InvalidOperationException("boom"); };

        var lines = HostStatus.BaseLines(HostStatus.GatherBase(server));

        Assert.That(calls, Is.Zero);
        Assert.That(lines, Has.Count.EqualTo(4));
    }

    [Test]
    public void Json_IsOneLineThatParses()
    {
        server.history = Generations.History(server, dir.Path, 2048L * 1024 * 1024);
        server.hostStatusExtras = () => new HostStatusExtras(Now.AddSeconds(-90), Now.AddSeconds(-30), null, "off");

        var json = HostStatus.Json(Gather());

        Assert.That(json, Does.Not.Contain("\n"));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        foreach (var key in new[]
                 {
                     "running", "world", "ticks", "players", "build", "protocol", "uptimeSeconds", "joinPointAgeSeconds",
                     "pin", "planned", "accountsWithoutPassword", "history", "desyncIncidents", "webhook", "freeMiB",
                     "attention"
                 })
            Assert.That(root.TryGetProperty(key, out _), Is.True, key);
        Assert.That(root.GetProperty("running").GetBoolean(), Is.True);
        Assert.That(root.GetProperty("build").GetString(), Is.EqualTo(MpVersion.Version));
        Assert.That(root.GetProperty("protocol").GetInt32(), Is.EqualTo(MpVersion.Protocol));
        Assert.That(root.GetProperty("uptimeSeconds").GetInt64(), Is.EqualTo(90));
        Assert.That(root.GetProperty("joinPointAgeSeconds").GetInt64(), Is.EqualTo(30));
        Assert.That(root.GetProperty("freeMiB").GetInt64(), Is.EqualTo(2048));
        Assert.That(root.GetProperty("planned").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("accountsWithoutPassword").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("history").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("webhook").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("attention").GetArrayLength(), Is.Zero);
    }

    [Test]
    public void Json_WithoutAnyExtras_HasNullUnknowns()
    {
        using var doc = JsonDocument.Parse(HostStatus.Json(Gather()));

        Assert.That(doc.RootElement.GetProperty("uptimeSeconds").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(doc.RootElement.GetProperty("joinPointAgeSeconds").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(doc.RootElement.GetProperty("freeMiB").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    // modpin.bin and a modpin.build that vouches for it, loaded as a start does. The pin was made two days before Now.
    private void WritePin(string by)
    {
        var pin = server.modPin = new ModPin(server, dir.Path);
        var packet = new ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".4633",
            debugOnlySyncCmds = [1],
            hostOnlySyncCmds = [2],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new KeyedDefInfo { name = "Def0", count = 10, hash = 100 }],
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        var bytes = ModPin.Encode(ModPin.PayloadOf(packet), by, Now.AddDays(-2));
        File.WriteAllBytes(pin.FilePath, bytes);
        File.WriteAllText(pin.BuildFilePath, MpVersion.Version + "\n" + HistoryText.Sha256Hex(bytes) + "\n");
        pin.LoadAtStart();
        Assert.That(pin.Pinned, Is.True);
    }
}
