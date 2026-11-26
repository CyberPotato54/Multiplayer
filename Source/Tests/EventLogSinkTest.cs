using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class EventLogSinkTest
{
    private List<string> lines = null!;

    [SetUp]
    public void SetUp()
    {
        lines = [];
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void Attach_LogsEveryEventAsOneLine()
    {
        var server = TestServers.Standalone();
        EventLogSink.Attach(server.events);

        server.events.Raise("a.b", "Hello.");

        Assert.That(lines, Is.EqualTo(new[] { "Event a.b: Hello." }));
    }

    [Test]
    public void Attach_IgnoresDataAndAttachment()
    {
        var server = TestServers.Standalone();
        EventLogSink.Attach(server.events);

        server.events.Raise("a.b", "Hello.", "alice", new Dictionary<string, string> { ["k"] = "v" }, new object());

        Assert.That(lines, Is.EqualTo(new[] { "Event a.b: Hello." }));
    }
}
