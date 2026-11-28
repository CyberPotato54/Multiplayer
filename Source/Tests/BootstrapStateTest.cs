using System.Reflection;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// ServerBootstrapState's handlers driven through a configurator connection, with the data directory in a temp dir.
[TestFixture]
public class BootstrapStateTest
{
    private string tempDir = null!;
    private List<string> logs = null!;
    private string settingsPath = null!, savePath = null!, savedWorldPath = null!;
    private (string, string, string) previousPaths;
    private MultiplayerServer server = null!;
    private RecordingConnection conn = null!;

    private static FieldInfo Configurator =>
        typeof(ServerBootstrapState).GetField("configuratorUsername", BindingFlags.NonPublic | BindingFlags.Static)!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-state-").FullName;
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        previousPaths = (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath, ServerBootstrapState.SavedWorldPath);
        ServerBootstrapState.SettingsPath = settingsPath = Path.Combine(tempDir, "settings.toml");
        ServerBootstrapState.SavePath = savePath = Path.Combine(tempDir, "save.zip");
        ServerBootstrapState.SavedWorldPath = savedWorldPath = Path.Combine(tempDir, "Saved", "world.dat");
        Configurator.SetValue(null, null);

        server = TestServers.Standalone();
        server.BootstrapMode = true;
        server.running = true;
        conn = new RecordingConnection("cfg");
        server.playerManager.OnConnected(conn);
    }

    [TearDown]
    public void TearDown()
    {
        (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath, ServerBootstrapState.SavedWorldPath) = previousPaths;
        Configurator.SetValue(null, null);
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    private ServerBootstrapState StartAsConfigurator()
    {
        conn.ChangeState(ConnectionStateEnum.ServerBootstrap);
        conn.SentPackets.Clear();
        return (ServerBootstrapState)conn.StateObj!;
    }

    [Test]
    public void HandleSettings_WhenSettingsExist_LeavesTheFileAndAnswersNothing()
    {
        File.WriteAllText(settingsPath, "hasPassword = true\n");
        var state = StartAsConfigurator();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings { hasPassword = false }));

        Assert.That(File.ReadAllText(settingsPath), Is.EqualTo("hasPassword = true\n"));
        Assert.That(logs, Does.Contain("Bootstrap: refused a settings.toml upload because settings.toml already exists."));
        Assert.That(conn.SentPackets, Does.Not.Contain(Packets.Server_Bootstrap));
    }

    [Test]
    public void HandleSettings_WithAnUndefinedFlagValue_WritesNoSettingsFile()
    {
        var state = StartAsConfigurator();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings { autoJoinPoint = (AutoJoinPointFlags)8 }));

        Assert.That(File.Exists(settingsPath), Is.False);
        Assert.That(File.Exists(settingsPath + ".tmp"), Is.False);
        Assert.That(logs.Any(l => l.StartsWith("Bootstrap: refused a settings.toml upload: settings.toml, autoJoinPoint: value not allowed")),
            Is.True);
        Assert.That(conn.SentPackets, Does.Not.Contain(Packets.Server_Bootstrap));
    }

    [Test]
    public void HandleSettings_WithAPasswordAndNoVerifier_WritesNothingAndLogsNoPassword()
    {
        var state = StartAsConfigurator();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings
        {
            hasPassword = true, password = "made-up phrase 1"
        }));

        Assert.That(File.Exists(settingsPath), Is.False);
        Assert.That(File.Exists(settingsPath + ".tmp"), Is.False);
        Assert.That(logs, Does.Contain("Bootstrap: refused a settings.toml upload: the server password must arrive as a verifier"));
        Assert.That(logs, Has.None.Contains("made-up phrase 1"));
        Assert.That(conn.SentPackets, Does.Not.Contain(Packets.Server_Bootstrap));
    }

    [Test]
    public void HandleSettings_WithAVerifier_WritesIt()
    {
        var state = StartAsConfigurator();
        var verifier = TestLogin.Verifier("made-up phrase 1").Format();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings
        {
            hasPassword = true, passwordVerifier = verifier
        }));

        Assert.That(File.ReadAllText(settingsPath), Does.Contain("passwordVerifier = \"" + verifier + "\""));
        Assert.That(logs, Has.None.Contains(verifier));
        Assert.That(conn.SentPackets, Does.Contain(Packets.Server_Bootstrap));
    }

    [Test]
    public void HandleSettings_WithValidSettings_WritesThemAndAsksForTheSave()
    {
        var state = StartAsConfigurator();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings { gameName = "Bootstrap Test" }));

        Assert.That(File.ReadAllText(settingsPath), Does.Contain("gameName = \"Bootstrap Test\""));
        Assert.That(conn.SentPackets, Does.Contain(Packets.Server_Bootstrap));
    }

    [TestCase("save.zip")]
    [TestCase("Saved/world.dat")]
    public void HandleSaveData_WhenAWorldExists_LeavesItAndKeepsRunning(string existing)
    {
        File.WriteAllText(settingsPath, "gameName = \"x\"\n");
        var path = Path.Combine(tempDir, existing);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1, 2, 3]);
        var state = StartAsConfigurator();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket([9], []));

        Assert.That(File.ReadAllBytes(path), Is.EqualTo(new byte[] { 1, 2, 3 }));
        if (existing != "save.zip") Assert.That(File.Exists(savePath), Is.False);
        Assert.That(logs, Does.Contain("Bootstrap: refused a save.zip upload because save.zip or Saved/world.dat already exists."));
        Assert.That(server.running, Is.True);
    }
}
