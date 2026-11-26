using Multiplayer.Common;
using Multiplayer.Server;
using static Tests.SyncOpinions;

namespace Tests;

// The evidence writer (Task 18). Tests drive ProcessOne on their own thread; one test starts the thread.
[TestFixture]
public class EvidenceWriterTest
{
    private static readonly DateTime Base = new(2026, 11, 14, 20, 33, 22, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private EventRecorder recorder = null!;
    private EvidenceWriter? writer;
    private readonly ManualResetEventSlim release = new(false);

    // A store whose Write runs a hook first (to throw, to signal or to block) and signals after it.
    private sealed class HookStore(string dataDir) : EvidenceStore(dataDir)
    {
        public Action<DesyncEvidence>? Before;
        public Action? After;

        public override IncidentInfo Write(DesyncEvidence e)
        {
            Before?.Invoke(e);
            var info = base.Write(e);
            After?.Invoke();
            return info;
        }
    }

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        server.evidence = new EvidencePolicy(server);
        recorder = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        release.Set();
        writer?.Stop(TimeSpan.FromSeconds(5));
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private EvidenceWriter Make(EvidenceStore? store = null)
    {
        var made = new EvidenceWriter(server, store ?? new EvidenceStore(dir.Path));
        server.events.Raised += made.OnEvent;
        writer = made;
        return made;
    }

    private static DesyncEvidence Evidence(int seq, string player = "anna") =>
        new(GenerationId.Format(seq, Base.AddMinutes(seq)), Base.AddMinutes(seq), 1230450, 1230512,
            "Wrong random state on map 3", "dylan", player, "Report", "0.11.5", "none", "", "", Opinion(30),
            Opinion(30, world: 2), [(0, [[1, 2, 3]])], 3);

    private void Raise(DesyncEvidence e) =>
        server.events.Raise("desync.detected", "Desync", e.Player,
            new Dictionary<string, string> { ["incident"] = e.Incident }, e);

    private void RunQueue() => server.queue.RunQueue(ServerLog.Error);

    private string Folder(string id) => Path.Combine(dir.Path, "desyncs", id);

    [Test]
    public void AQueuedIncident_IsWrittenByProcessOne_AndReportedThroughTheQueue()
    {
        var w = Make();
        var e = Evidence(1);
        Raise(e);
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "desyncs")), Is.False);

        Assert.That(w.ProcessOne(), Is.True);

        Assert.That(File.Exists(Path.Combine(Folder(e.Incident), "incident.toml")), Is.True);
        Assert.That(recorder.Kinds, Does.Not.Contain("evidence.written"));
        RunQueue();
        Assert.That(logs.Any(l => l.StartsWith($"Evidence: wrote incident {e.Incident} (") &&
                                  l.EndsWith("): anna differs from dylan at tick 1230450.")), Is.True);
        var written = recorder.Events.Single(x => x.Kind == "evidence.written");
        Assert.That(written.Data["incident"], Is.EqualTo(e.Incident));
        Assert.That(server.evidence!.Incidents.Select(i => i.Id), Is.EqualTo(new[] { e.Incident }));
        Assert.That(w.ProcessOne(), Is.False);
    }

    [Test]
    public void StoreAndLoadAtStart_OnADataDirectoryWithoutDesyncs_CreateNothing()
    {
        var store = new EvidenceStore(dir.Path);

        server.evidence!.LoadAtStart(store);

        Assert.That(Directory.Exists(Path.Combine(dir.Path, "desyncs")), Is.False);
        Assert.That(server.evidence.NextSeq, Is.EqualTo(1));
    }

    [Test]
    public void AThirdEntry_DropsTheOldest_AndCountsIt()
    {
        var w = Make();
        Raise(Evidence(1));
        Raise(Evidence(2, "bob"));
        Raise(Evidence(3, "carl"));

        Assert.That(w.Dropped, Is.EqualTo(1));
        Assert.That(w.ProcessOne(), Is.True);
        Assert.That(w.ProcessOne(), Is.True);
        Assert.That(w.ProcessOne(), Is.False);
        Assert.That(Directory.Exists(Folder(Evidence(1).Incident)), Is.False);
        Assert.That(Directory.Exists(Folder(Evidence(2).Incident)), Is.True);
        Assert.That(Directory.Exists(Folder(Evidence(3).Incident)), Is.True);
    }

    [Test]
    public void AThrowingStore_ReportsE4_AndTheNextEntryIsWritten()
    {
        var thrown = false;
        var w = Make(new HookStore(dir.Path)
        {
            Before = _ =>
            {
                if (thrown) return;
                thrown = true;
                throw new InvalidOperationException("boom");
            }
        });
        Raise(Evidence(1));
        Raise(Evidence(2, "bob"));

        Assert.DoesNotThrow(() => w.ProcessOne());
        Assert.That(w.ProcessOne(), Is.True);
        RunQueue();

        var id = Evidence(1).Incident;
        Assert.That(logs, Does.Contain($"Evidence: could not write incident {id}: InvalidOperationException."));
        var failed = recorder.Events.Single(x => x.Kind == "evidence.failed");
        Assert.That(failed.Data["incident"], Is.EqualTo(id));
        Assert.That(failed.Data["reason"], Is.EqualTo("InvalidOperationException"));
        Assert.That(Directory.Exists(Folder(Evidence(2).Incident)), Is.True);
    }

    [Test]
    public void Prune_UsesTheSettingsOfTheEventsMoment()
    {
        var w = Make();
        void MaxIncidents(int n) =>
            HistoryTestSettings.Change(server, s => s with { Evidence = s.Evidence with { MaxIncidents = n } });

        // Each event is raised under a limit of 2 and processed under a limit of 200: the entry carries the first.
        MaxIncidents(2);
        Raise(Evidence(1, "anna"));
        Raise(Evidence(2, "bob"));
        MaxIncidents(200);
        w.ProcessOne();
        w.ProcessOne();
        MaxIncidents(2);
        Raise(Evidence(3, "carl"));
        MaxIncidents(200);
        w.ProcessOne();

        Assert.That(Directory.GetDirectories(Path.Combine(dir.Path, "desyncs")), Has.Length.EqualTo(2));
    }

    [Test]
    public void Traces_AreAddedToTheirIncident()
    {
        var w = Make();
        var e = Evidence(1);
        Raise(e);
        w.ProcessOne();
        server.events.Raise("evidence.traces", "Traces", attachment: new TraceEvidence(e.Incident, "dylan", [1], [2]));

        Assert.That(w.ProcessOne(), Is.True);
        RunQueue();

        Assert.That(File.Exists(Path.Combine(Folder(e.Incident), "traces.gz")), Is.True);
        Assert.That(logs, Does.Contain($"Evidence: added traces from dylan to incident {e.Incident}."));
    }

    [Test]
    public void TheThread_WritesARaisedIncident()
    {
        var written = new ManualResetEventSlim(false);
        var w = Make(new HookStore(dir.Path) { After = written.Set });
        var e = Evidence(1);

        w.Start();
        Raise(e);

        Assert.That(written.Wait(TimeSpan.FromSeconds(10)), Is.True);
        Assert.That(Directory.Exists(Folder(e.Incident)), Is.True);
    }

    [Test]
    public void Stop_DropsWhatIsStillQueued_AndReturns()
    {
        var entered = new ManualResetEventSlim(false);
        var w = Make(new HookStore(dir.Path)
        {
            Before = _ =>
            {
                entered.Set();
                release.Wait();
            }
        });
        w.Start();
        Raise(Evidence(1));
        Assert.That(entered.Wait(TimeSpan.FromSeconds(10)), Is.True);
        Raise(Evidence(2, "bob"));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        w.Stop(TimeSpan.FromSeconds(0.5));

        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        Assert.That(w.Dropped, Is.EqualTo(1));
    }

    [Test]
    public void LoadAtStart_CleansPrunesListsAndLogsE5()
    {
        var store = new EvidenceStore(dir.Path);
        store.Write(Evidence(1));
        store.Write(Evidence(2, "bob"));
        var tmp = Path.Combine(store.Dir, "000009-20261114T210000Z.tmp");
        Directory.CreateDirectory(tmp);

        server.evidence!.LoadAtStart(store);

        Assert.That(Directory.Exists(tmp), Is.False);
        Assert.That(server.evidence.Incidents, Has.Count.EqualTo(2));
        Assert.That(server.evidence.NextSeq, Is.EqualTo(3));
        Assert.That(logs, Does.Contain("Evidence: holds 2 incidents, 0 MiB of 128 MiB."));
    }
}
