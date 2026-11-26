using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class EvidenceCommandTest
{
    private static readonly DateTime Base = new(2026, 11, 14, 20, 33, 22, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        server.running = true;
        server.evidence = new EvidencePolicy(server);
        console = new PrivateRecordingChatSource();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Incidents(int count)
    {
        var list = new List<IncidentInfo>();
        for (var seq = count; seq >= 1; seq--)
            list.Add(new IncidentInfo(GenerationId.Format(seq, Base.AddMinutes(seq)), seq, Base.AddMinutes(seq),
                1000 + seq, "anna", "dylan", "Wrong random state", 1024 * 1024 / 2));
        server.evidence!.SetIncidents(list);
    }

    [Test]
    public void Evidence_ListsNewestFirst_TenPerPage()
    {
        Incidents(12);

        server.HandleChatCommand(console, "evidence");

        Assert.That(console.Messages, Has.Count.EqualTo(11));
        Assert.That(console.Messages[0], Is.EqualTo("Evidence: 12 incidents, 6.0 MiB of 128 MiB. Page 1 of 2."));
        Assert.That(console.Messages[1],
            Is.EqualTo("12  2026-11-14 20:45 UTC  tick 1012  anna differs from dylan: Wrong random state  0.5 MiB"));
        Assert.That(console.Messages[10], Does.StartWith("3  "));

        console.Messages.Clear();
        server.HandleChatCommand(console, "evidence 2");
        Assert.That(console.Messages, Has.Count.EqualTo(3));
        Assert.That(console.Messages[1], Does.StartWith("2  "));
    }

    [Test]
    public void Evidence_BadPage_FailsWithUsageOrRange()
    {
        Incidents(12);

        server.HandleChatCommand(console, "evidence x");
        server.HandleChatCommand(console, "evidence 3");
        server.HandleChatCommand(console, "evidence 0");

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Usage: evidence [page]",
            "Page 3 is out of range. Last page is 2.",
            "Page 0 is out of range. Last page is 2."
        }));
    }

    [Test]
    public void Evidence_ForANonAdmin_IsNoPermission()
    {
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);

        server.HandleChatCommand(anna, "evidence");

        Assert.That(AccountTestPlayers.Conn(anna).ChatMessages.Count(m => m.Contains("No permission")), Is.EqualTo(1));
    }

    [Test]
    public void Evidence_OnAHostedServer_IsClosed()
    {
        TestServers.Hosted("host");
        var source = new PrivateRecordingChatSource();

        MultiplayerServer.instance!.HandleChatCommand(source, "evidence");

        Assert.That(source.Messages, Is.EqualTo(new[] { "No permission" }));
    }
}
