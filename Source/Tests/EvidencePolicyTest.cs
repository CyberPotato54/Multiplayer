using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

// The admission rules of desync evidence (Task 15): standalone server, alice the reference, anna and bob playing.
[TestFixture]
public class EvidencePolicyTest
{
    private static readonly DateTime Now = new(2026, 11, 14, 20, 33, 22, DateTimeKind.Utc);

    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, anna = null!, bob = null!;
    private EvidencePolicy policy = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.UtcNow = () => Now;
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        anna = AccountTestPlayers.AddPlaying(server, "anna");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        policy = new EvidencePolicy(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private EvidenceAdmission Admit(ServerPlayer player, int referenceBytes = 100, int playerBytes = 100) =>
        policy.Admit(player, alice, 1230450, "Wrong random state on map 3", Opinion(30), referenceBytes,
            Opinion(30, world: 2), playerBytes);

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) policy.OnSecond();
    }

    private void Configure(string text) => server.standaloneSettings = SettingsFile.Read(text).Tables;

    [Test]
    public void Admits_WithEveryField()
    {
        server.gameTimer = 1230512;
        server.worldData.mapCmds[ScheduledCommand.Global] = [[1, 2]];
        server.worldData.mapCmds[3] = [[3], [4, 5, 6]];
        policy.Base = () => ("000137-20261114T203015Z", "abc");

        var admission = Admit(anna);

        Assert.That(admission.Data, Is.EqualTo("queued"));
        Assert.That(admission.Incident, Is.EqualTo("000001-20261114T203322Z"));
        var e = admission.Evidence!;
        Assert.That(e.Incident, Is.EqualTo(admission.Incident));
        Assert.That(e.CreatedUtc, Is.EqualTo(Now));
        Assert.That(e.Tick, Is.EqualTo(1230450));
        Assert.That(e.GameTick, Is.EqualTo(1230512));
        Assert.That(e.Mismatch, Is.EqualTo("Wrong random state on map 3"));
        Assert.That(e.Reference, Is.EqualTo("alice"));
        Assert.That(e.Player, Is.EqualTo("anna"));
        Assert.That(e.Mode, Is.EqualTo(server.settings.standaloneDesyncCheck.ToString()));
        Assert.That(e.ServerVersion, Is.EqualTo(MpVersion.Version));
        Assert.That(e.Generation, Is.EqualTo("000137-20261114T203015Z"));
        Assert.That(e.WorldSha256, Is.EqualTo("abc"));
        Assert.That(e.ModsHash, Is.EqualTo(""));
        Assert.That(e.ReferenceOpinion.startTick, Is.EqualTo(30));
        Assert.That(e.ReferenceOpinion.worldRandomStates, Is.EqualTo(new List<uint> { 1 }));
        Assert.That(e.PlayerOpinion.worldRandomStates, Is.EqualTo(new List<uint> { 2 }));
        Assert.That(e.CommandBytes, Is.EqualTo(6));
        Assert.That(e.Commands!.Select(c => c.MapId), Is.EqualTo(new[] { -1, 3 }));
        Assert.That(e.Commands![1].Cmds.Select(c => c.Length), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(policy.NextSeq, Is.EqualTo(2));
    }

    [Test]
    public void HourlyLimit()
    {
        var names = new[] { "a1", "a2", "a3", "a4", "a5", "a6", "a7" }
            .Select(n => AccountTestPlayers.AddPlaying(server, n)).ToList();
        for (var i = 0; i < 6; i++)
            Assert.That(Admit(names[i]).Data, Is.EqualTo("queued"));

        var seventh = Admit(names[6]);

        Assert.That(seventh.Data, Is.EqualTo("skipped: 6 incidents were admitted in the last hour"));
        Assert.That(seventh.Evidence, Is.Null);
    }

    [Test]
    public void PerAccountLimit()
    {
        Assert.That(Admit(anna).Data, Is.EqualTo("queued"));
        Assert.That(Admit(anna).Data, Is.EqualTo("queued"));

        Assert.That(Admit(anna).Data, Is.EqualTo("skipped: anna had 2 incidents in the last hour"));
        Assert.That(Admit(bob).Data, Is.EqualTo("queued"));
    }

    [Test]
    public void PairOver8MiB_IsSkipped()
    {
        const int fourMiB = 4 * 1024 * 1024;
        Assert.That(Admit(anna, fourMiB, fourMiB).Data, Is.EqualTo("queued"));

        Assert.That(Admit(bob, fourMiB, fourMiB + 1).Data,
            Is.EqualTo("skipped: the two opinions are 8388609 bytes, over 8 MiB"));
    }

    [Test]
    public void Disabled_SkipsEverything()
    {
        Configure("[evidence]\nenabled = false");

        Assert.That(Admit(anna).Data, Is.EqualTo("skipped: evidence is turned off"));
        Assert.That(policy.NextSeq, Is.EqualTo(1));
    }

    [Test]
    public void Counters_MoveWithOnSecond_AndDropOldEntries()
    {
        Admit(anna);
        Admit(anna);
        Assert.That(Admit(anna).Data, Does.StartWith("skipped"));

        Seconds(3599);
        Assert.That(Admit(anna).Data, Does.StartWith("skipped"));

        Seconds(1);
        Assert.That(Admit(anna).Data, Is.EqualTo("queued"));
    }

    [Test]
    public void CommandLog_IsLeftOutOver4MiB()
    {
        server.worldData.mapCmds[ScheduledCommand.Global] = [new byte[4 * 1024 * 1024], [1]];

        var e = Admit(anna).Evidence!;

        Assert.That(e.Commands, Is.Null);
        Assert.That(e.CommandBytes, Is.EqualTo(4 * 1024 * 1024 + 1));
    }

    [Test]
    public void Traces_AreAdmittedOnceForARememberedIncident()
    {
        var id = Admit(anna).Incident;
        var traces = new byte[] { 1, 2 };
        var jitted = new byte[] { 3 };

        var first = policy.AdmitTraces(anna.id, "alice", traces, jitted);
        Assert.That(first, Is.Not.Null);
        Assert.That(first!.Incident, Is.EqualTo(id));
        Assert.That(first.Reference, Is.EqualTo("alice"));
        Assert.That(first.Traces, Is.SameAs(traces));
        Assert.That(first.Jitted, Is.SameAs(jitted));
        Assert.That(policy.AdmitTraces(anna.id, "alice", traces, jitted), Is.Null);
        Assert.That(policy.AdmitTraces(bob.id, "alice", traces, jitted), Is.Null);

        Admit(bob);
        Assert.That(policy.AdmitTraces(bob.id, "alice", new byte[1024 * 1024], new byte[1]), Is.Null);
        Assert.That(policy.AdmitTraces(bob.id, "alice", new byte[1024 * 1024 - 1], new byte[1]), Is.Not.Null);

        Admit(anna);
        Seconds(600);
        Assert.That(policy.AdmitTraces(anna.id, "alice", traces, jitted), Is.Null);
    }

    [Test]
    public void E2_OncePerReasonPerHour()
    {
        Admit(anna);
        Admit(anna);
        Admit(anna);
        Admit(anna);
        Assert.That(logs.Count(l => l.StartsWith("Evidence: skipped")), Is.EqualTo(1));
        Assert.That(logs.Single(l => l.StartsWith("Evidence: skipped")),
            Is.EqualTo("Evidence: skipped an incident for anna: anna had 2 incidents in the last hour."));

        Seconds(3600);
        Admit(anna);
        Admit(anna);
        Admit(anna);
        Assert.That(logs.Count(l => l.StartsWith("Evidence: skipped")), Is.EqualTo(2));
    }
}
