using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class OpsRuntimeWebhookTest
{
    private const string UrlToml = "[webhook]\nurl = \"http://127.0.0.1:9/hook/X\"\n";

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private string dir = null!;
    private OpsRuntime? runtime;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        runtime = null;
    }

    [TearDown]
    public void TearDown()
    {
        runtime?.Stopped();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private OpsRuntime Runtime(string? toml)
    {
        var server = TestServers.Standalone();
        if (toml != null) OpsToml.Apply(server, toml);
        runtime = new OpsRuntime(server, dir, Path.Combine(dir, "run", "ctl.sock"));
        runtime.AfterLoad();
        return runtime;
    }

    [Test]
    public void Started_WithoutUrl_LogsL310()
    {
        Runtime(null).Started();
        Assert.That(info.Snapshot(), Does.Contain("Webhook: off, no url in [webhook]."));
    }

    [Test]
    public void Started_WithUrl_LogsL309()
    {
        Runtime(UrlToml).Started();
        Assert.That(info.Snapshot(), Does.Contain("Webhook: json notifications to 127.0.0.1 for 12 event kinds."));
    }

    [Test]
    public void SettingsReloaded_Reconfigures_AndLogsL309()
    {
        var server = TestServers.Standalone();
        runtime = new OpsRuntime(server, dir, Path.Combine(dir, "run", "ctl.sock"));
        runtime.AfterLoad();
        OpsToml.Apply(server, UrlToml);
        server.events.Raise("settings.reloaded", "Settings reloaded.");
        Assert.That(info.Snapshot(), Does.Contain("Webhook: json notifications to 127.0.0.1 for 12 event kinds."));
        Assert.That(runtime.Webhook!.Settings.WebhookHost, Is.EqualTo("127.0.0.1"));
    }
}
