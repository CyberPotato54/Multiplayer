using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class WorldCommandTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder events = null!;
    private List<string> info = null!, errors = null!;

    // An auditor that starts at once, counts its starts and finishes when the test says so.
    private sealed class FakeAuditor : IWorldAuditor
    {
        public int Starts;
        public AuditInput? Last;
        public Action<AuditOutcome>? Done;
        public bool IsRunning { get; set; }

        public void WriteReport(string auditDir, string fileName, string text) { }

        public void Start(AuditInput input, string auditDir, Action<AuditOutcome> done)
        {
            Starts++;
            Last = input;
            Done = done;
            IsRunning = true;
        }

        public void Finish(AuditResult result)
        {
            IsRunning = false;
            Done!(new AuditOutcome(result, Last!.Tick, Last.CapBytes, DateTime.UtcNow));
        }
    }

    private static byte[] Gz(string xml)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(raw, CompressionLevel.Optimal, true))
        {
            var bytes = new UTF8Encoding(false).GetBytes(xml);
            gz.Write(bytes, 0, bytes.Length);
        }
        return raw.ToArray();
    }

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        server.running = true;
        console = new PrivateRecordingChatSource();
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

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private void Drain() => server.queue.RunQueue(ServerLog.Error);

    private static AuditResult Canned(params string[] top) =>
        new(true, "", ["World audit at tick 100."], top, 1234, 77);

    [Test]
    public void BadArguments_GiveTheUsage()
    {
        foreach (var line in new[] { "world", "world audit top", "world audit top 0", "world audit top 11", "world audit top x", "world other", "world audit 3" })
            Run(console, line);
        Assert.That(console.Failures, Is.All.EqualTo("Usage: world audit [top N]"));
        Assert.That(console.Failures, Has.Count.EqualTo(7));
    }

    [Test]
    public void Audit_StartsOnce_AnswersAtOnce_AndRefusesASecondWhileOneRuns()
    {
        var fake = new FakeAuditor();
        server.auditor = fake;

        Run(console, "world audit");
        Run(console, "world audit");

        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "World audit started. It is written to audit/last.txt in the data folder.",
            "A world audit is already running.",
        }));
        Assert.That(fake.Starts, Is.EqualTo(1));
        Assert.That(fake.Last!.TopKinds, Is.EqualTo(3));

        Run(console, "world audit top 5");
        Assert.That(console.Failures, Is.EqualTo(new[] { "A world audit is already running.", "A world audit is already running." }));
        fake.Finish(Canned("Filth 31 %"));
        Run(console, "world audit top 5");
        Assert.That(fake.Last!.TopKinds, Is.EqualTo(5));
    }

    [Test]
    public void NoWorld_AndBootstrapMode_AreRefused()
    {
        server.auditor = new FakeAuditor();
        server.BootstrapMode = true;
        Run(console, "world audit");
        server.BootstrapMode = false;
        server.worldData.savedGame = null;
        Run(console, "world audit");

        Assert.That(console.Failures, Is.EqualTo(new[] { "There is no world to audit.", "There is no world to audit." }));
    }

    [Test]
    public void APlayerThatIsNotAnAdmin_IsRefused()
    {
        server.auditor = new FakeAuditor();
        var guest = AccountTestPlayers.AddPlaying(server, "gwen", true, false);

        Run(guest, "world audit");

        Assert.That(AccountTestPlayers.Conn(guest).ChatMessages, Is.EqualTo(new[] { "No permission" }));
    }

    [Test]
    public void TheInput_HoldsTheMapsAndTheOwnersColonyName()
    {
        var fake = new FakeAuditor();
        server.auditor = fake;
        LagFixtures.Attach(server);
        var owners = MapOwnership.Load(Path.Combine(dir.Path, "Owners"), () => Worlds.Now, () => 8);
        owners.Claim(3, 17, "ben", 0);
        LagFixtures.AttachOffline(server, owners, true);

        Run(console, "world audit");

        var maps = fake.Last!.Maps;
        Assert.That(maps.Select(m => m.MapId), Is.EqualTo(new[] { 0, 3 }));
        Assert.That(maps.Single(m => m.MapId == 3).Colony, Is.EqualTo("colony 17 (no members)"));
        Assert.That(maps.Single(m => m.MapId == 0).Colony, Is.Empty);
    }

    [Test]
    public void TheRealAuditor_WritesTheReportAndTheJson_ThenLogsTheResult()
    {
        server.auditor = new WorldAuditor();
        server.worldData.savedGame = Gz("<savegame><game><world>" + new string('w', 200) + "</world></game></savegame>");
        server.worldData.sessionData = Gz("<s/>");
        server.worldData.mapData[0] = Gz("<li><things><thing Class=\"Filth\"><def>Dirt</def></thing></things></li>");
        server.worldData.mapData[3] = Gz("<li><things><thing Class=\"Plant\"><def>Grass</def></thing></things></li>");

        Run(console, "world audit");
        Assert.That(console.Failures, Is.Empty);
        var auditDir = Path.Combine(dir.Path, "audit");
        var until = DateTime.UtcNow.AddSeconds(15);
        while (server.auditor.IsRunning && DateTime.UtcNow < until) Thread.Sleep(20);
        until = DateTime.UtcNow.AddSeconds(5);
        while (!File.Exists(Path.Combine(auditDir, "last.json")) && DateTime.UtcNow < until) Thread.Sleep(20);
        Drain();

        var text = File.ReadAllText(Path.Combine(auditDir, "last.txt"));
        Assert.That(text, Does.StartWith("World audit at tick 100."));
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(auditDir, "last.json")));
        var root = json.RootElement;
        foreach (var key in new[] { "time", "tick", "bytes", "capBytes", "percent", "result", "reason" })
            Assert.That(root.TryGetProperty(key, out _), Is.True, key);
        Assert.That(root.GetProperty("result").GetString(), Is.EqualTo("ok"));
        Assert.That(root.GetProperty("tick").GetInt32(), Is.EqualTo(100));
        Assert.That(info.Any(l => l.StartsWith("World audit done at tick 100")), Is.True);
        Assert.That(events.Kinds, Does.Not.Contain("world.audit"), "the command raises no event");

        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(Path.Combine(auditDir, "last.txt")), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(File.GetUnixFileMode(auditDir),
                Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        }
    }

    // ---- the 75 and 90 percent steps ----

    private void Fill(long bytes) => server.worldData.mapData[7] = new byte[bytes];

    [Test]
    public void Crossing75Percent_StartsOneAudit_AndRaisesWorldAuditWhenItEnds()
    {
        var fake = new FakeAuditor();
        server.auditor = fake;
        server.worldData.mapData.Clear();

        Fill(17L << 20);                                       // 53 percent: the 50 percent step starts none
        server.worldData.RaiseWorldSizeEvents();
        Assert.That(fake.Starts, Is.EqualTo(0));

        Fill(25L << 20);                                       // 78 percent
        server.worldData.RaiseWorldSizeEvents();
        Assert.That(fake.Starts, Is.EqualTo(1));
        Assert.That(events.Kinds.Count(k => k == "world.size"), Is.EqualTo(2));

        Fill(30L << 20);                                       // 93 percent while the audit runs: none starts
        server.worldData.RaiseWorldSizeEvents();
        Assert.That(fake.Starts, Is.EqualTo(1));

        fake.Finish(Canned("Filth 31 %", "Plants 22 %", "Corpses 9 %"));
        Drain();

        var e = events.Events.Single(x => x.Kind == "world.audit");
        Assert.That(e.Text, Is.EqualTo("World audit: the three largest kinds are Filth 31 %, Plants 22 %, Corpses 9 %. See audit/last.txt."));
        Assert.That(e.Data["percent"], Is.EqualTo("77"));
        Assert.That((e.Data["top1"], e.Data["top2"], e.Data["top3"]), Is.EqualTo(("Filth 31 %", "Plants 22 %", "Corpses 9 %")));
        Assert.That(e.Data["bytes"], Is.EqualTo("1234"));
    }

    [Test]
    public void ASizeStepThatFindsAnAuditRunning_LogsThatItStartedNone()
    {
        var fake = new FakeAuditor { IsRunning = true };
        server.auditor = fake;
        server.worldData.mapData.Clear();
        Fill(25L << 20);

        server.worldData.RaiseWorldSizeEvents();

        Assert.That(fake.Starts, Is.EqualTo(0));
        Assert.That(info, Does.Contain("World audit: none started at the 75 percent step. A world audit is already running."));
    }

    [Test]
    public void AFailedAudit_RaisesNoEvent_AndLogsTheReason()
    {
        var fake = new FakeAuditor();
        server.auditor = fake;
        server.worldData.mapData.Clear();
        Fill(25L << 20);
        server.worldData.RaiseWorldSizeEvents();

        fake.Finish(new AuditResult(false, "the world is too large to audit (x)", [], [], 1, 78));
        Drain();

        Assert.That(events.Kinds, Does.Not.Contain("world.audit"));
        Assert.That(errors, Does.Contain("World audit failed: the world is too large to audit (x)."));
    }

    [Test]
    public void WithNoAuditor_TheSizeStepsStillWork()
    {
        server.auditor = null;
        server.worldData.mapData.Clear();
        Fill(25L << 20);
        Assert.DoesNotThrow(() => server.worldData.RaiseWorldSizeEvents());
        Assert.That(events.Kinds, Does.Contain("world.size"));
    }
}
