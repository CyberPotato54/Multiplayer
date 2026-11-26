using System.Reflection;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// A server with no world tells the client the world rules of its settings and stores an uploaded world only when it has
// them (the owner's first upload of 2026-11-20 came with async time and multifaction off). The handlers run through a
// configurator connection that keeps what the server sends, with the data directory in a temp dir.
[TestFixture]
public class BootstrapRulesStateTest
{
    private static readonly BootstrapWorldRules Live = new(true, true, TimeControl.EveryoneControls);

    private string tempDir = null!;
    private List<string> logs = null!;
    private string settingsPath = null!, savePath = null!;
    private (string, string, string) previousPaths;
    private MultiplayerServer server = null!;
    private CapturingConnection conn = null!;

    private static FieldInfo Configurator =>
        typeof(ServerBootstrapState).GetField("configuratorUsername", BindingFlags.NonPublic | BindingFlags.Static)!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-rules-").FullName;
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;

        previousPaths = (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath, ServerBootstrapState.SavedWorldPath);
        ServerBootstrapState.SettingsPath = settingsPath = Path.Combine(tempDir, "settings.toml");
        ServerBootstrapState.SavePath = savePath = Path.Combine(tempDir, "save.zip");
        ServerBootstrapState.SavedWorldPath = Path.Combine(tempDir, "Saved", "world.dat");
        Configurator.SetValue(null, null);

        server = TestServers.Standalone();
        server.BootstrapMode = true;
        server.running = true;
        conn = new CapturingConnection("cfg");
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

    private void UseSettings(BootstrapWorldRules rules, bool withFile = true)
    {
        rules.ApplyTo(server.settings);
        if (withFile) File.WriteAllText(settingsPath, "gameName = \"x\"\n");
    }

    private ServerBootstrapState StartAsConfigurator()
    {
        conn.ChangeState(ConnectionStateEnum.ServerBootstrap);
        conn.Sent.Clear();
        return (ServerBootstrapState)conn.StateObj!;
    }

    private List<ServerBootstrapPacket> BootstrapPackets() => conn.Sent
        .Where(p => p.Id == Packets.Server_Bootstrap)
        .Select(p =>
        {
            var packet = new ServerBootstrapPacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return packet;
        })
        .ToList();

    private void AssertNothingStored()
    {
        Assert.That(File.Exists(savePath), Is.False, "save.zip");
        Assert.That(File.Exists(savePath + ".tmp"), Is.False, "save.zip.tmp");
        Assert.That(Directory.GetFileSystemEntries(tempDir).Select(Path.GetFileName), Is.EquivalentTo(new[] { "settings.toml" }));
        Assert.That(server.running, Is.True, "the server keeps running");
        Assert.That(server.BootstrapMode, Is.True, "the server stays in bootstrap");
        Assert.That(MultiplayerServer.instance, Is.SameAs(server));
        Assert.That(conn.State, Is.EqualTo(ConnectionStateEnum.ServerBootstrap), "the configurator stays connected");
        Assert.That(Configurator.GetValue(null), Is.EqualTo("cfg"));
    }

    [Test]
    public void StartState_SendsTheRulesOfTheServersSettings()
    {
        UseSettings(new BootstrapWorldRules(true, true, TimeControl.LowestWins));

        conn.ChangeState(ConnectionStateEnum.ServerBootstrap);

        var packet = BootstrapPackets().Single();
        Assert.That((packet.bootstrap, packet.settingsMissing, packet.saveMissing), Is.EqualTo((true, false, true)));
        Assert.That(packet.rules, Is.EqualTo(new BootstrapWorldRules(true, true, TimeControl.LowestWins)));
        Assert.That(packet.refusal, Is.Empty);
    }

    // The client reads the bootstrap state before its login window opens, so the first packet carries the rules too.
    [Test]
    public void Protocol_OnAServerWithNoWorld_SendsTheRules()
    {
        UseSettings(Live);
        conn.ChangeState(ConnectionStateEnum.ServerJoining);

        var hello = ClientProtocolPacket.Current().Serialize();
        conn.HandleReceiveRaw(new ByteReader([(byte)hello.id, ..hello.data]), true);

        Assert.That(conn.Sent.Select(p => p.Id), Is.EqualTo(new[] { Packets.Server_ProtocolOk, Packets.Server_Bootstrap }));
        var packet = BootstrapPackets().Single();
        Assert.That((packet.bootstrap, packet.settingsMissing, packet.saveMissing), Is.EqualTo((true, false, true)));
        Assert.That(packet.rules, Is.EqualTo(Live));
    }

    [Test]
    public void HandleSettings_AnswersWithTheRulesOfTheUploadedSettings()
    {
        var state = StartAsConfigurator();

        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings
        {
            asyncTime = true, multifaction = true, timeControl = TimeControl.HostOnly
        }));

        var packet = BootstrapPackets().Single();
        Assert.That((packet.bootstrap, packet.settingsMissing, packet.saveMissing), Is.EqualTo((true, false, true)));
        Assert.That(packet.rules, Is.EqualTo(new BootstrapWorldRules(true, true, TimeControl.HostOnly)));
    }

    // The server runs on its start-up settings until the restart, so a world that follows an uploaded settings.toml is
    // held to that file.
    [Test]
    public void HandleSaveData_AfterAnUploadedSettingsFile_HoldsTheWorldToIt()
    {
        var state = StartAsConfigurator();
        state.HandleSettings(new ClientBootstrapSettingsPacket(new ServerSettings { asyncTime = true, multifaction = true }));
        conn.Sent.Clear();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(false, false), []));

        AssertNothingStored();
        Assert.That(BootstrapPackets().Single().refusal, Does.StartWith("The world has async time off"));

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(Live), []));

        Assert.That(File.Exists(savePath), Is.True);
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void HandleSaveData_WithOtherRules_StoresNothingAndSaysWhy()
    {
        UseSettings(Live);
        var state = StartAsConfigurator();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(false, false), []));

        const string reason = "The world has async time off and this server's settings say on. " +
                              "The world has multifaction off and this server's settings say on.";
        AssertNothingStored();
        var packet = BootstrapPackets().Single();
        Assert.That((packet.bootstrap, packet.settingsMissing, packet.saveMissing), Is.EqualTo((true, false, true)));
        Assert.That(packet.rules, Is.EqualTo(Live));
        Assert.That(packet.refusal, Is.EqualTo(reason));
        Assert.That(logs, Does.Contain($"Bootstrap: refused a save.zip upload: {reason} Nothing was stored."));
        Assert.That(logs, Has.None.StartsWith("Bootstrap: wrote save.zip"));
    }

    [TestCase(false, true, TimeControl.EveryoneControls, "async time")]
    [TestCase(true, false, TimeControl.EveryoneControls, "multifaction")]
    [TestCase(true, true, TimeControl.LowestWins, "time control")]
    public void HandleSaveData_WithOneOtherRule_StoresNothing(bool asyncTime, bool multifaction, TimeControl timeControl,
        string named)
    {
        UseSettings(Live);
        var state = StartAsConfigurator();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(asyncTime, multifaction, timeControl), []));

        AssertNothingStored();
        Assert.That(BootstrapPackets().Single().refusal, Does.Contain(named));
    }

    [Test]
    public void HandleSaveData_WithBytesThatAreNoSave_StoresNothing()
    {
        UseSettings(Live);
        var state = StartAsConfigurator();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket([9, 9, 9], []));

        AssertNothingStored();
        Assert.That(BootstrapPackets().Single().refusal, Is.EqualTo(BootstrapUploadCheck.NotASave));
        // The log names the type of the exception that stopped the reading, and nothing of its message.
        Assert.That(logs, Does.Contain($"Bootstrap: refused a save.zip upload: {BootstrapUploadCheck.NotASave} Nothing was " +
                                       "stored. The reading stopped on System.IO.InvalidDataException."));
        Assert.That(logs.Count(l => l.StartsWith("Bootstrap: refused")), Is.EqualTo(1));
    }

    [Test]
    public void HandleSaveData_WithTheServersRules_WritesTheSaveAndStops()
    {
        UseSettings(Live);
        var state = StartAsConfigurator();
        var save = BootstrapSaves.With(Live);

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(save, []));

        Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(save));
        Assert.That(File.Exists(savePath + ".tmp"), Is.False);
        Assert.That(logs, Does.Contain("Bootstrap: wrote save.zip. Configuration complete; stopping server."));
        Assert.That(server.running, Is.False);
        Assert.That(BootstrapPackets().Select(p => p.refusal), Is.All.Empty);
    }

    [Test]
    public void HandleSaveData_AfterARefusal_TakesTheNextUpload()
    {
        UseSettings(Live);
        var state = StartAsConfigurator();
        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(false, false), []));
        AssertNothingStored();
        var save = BootstrapSaves.With(Live);

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(save, []));

        Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(save));
        Assert.That(server.running, Is.False);
    }

    // After a refusal the configurator may leave to create the world again. The next connection configures.
    [Test]
    public void HandleSaveData_AfterARefusalAndAReconnect_TakesTheNextUpload()
    {
        UseSettings(Live);
        var state = StartAsConfigurator();
        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(false, false), []));
        state.OnDisconnect();

        var again = new CapturingConnection("cfg");
        server.playerManager.OnConnected(again);
        again.ChangeState(ConnectionStateEnum.ServerBootstrap);
        var save = BootstrapSaves.With(Live);
        ((ServerBootstrapState)again.StateObj!).HandleSaveData(new ClientBootstrapSaveDataPacket(save, []));

        Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(save));
        Assert.That(server.running, Is.False);
    }

    [Test]
    public void HandleSaveData_WhenAWorldExists_SaysSo()
    {
        UseSettings(Live);
        File.WriteAllBytes(savePath, [1, 2, 3]);
        var state = StartAsConfigurator();

        state.HandleSaveData(new ClientBootstrapSaveDataPacket(BootstrapSaves.With(Live), []));

        Assert.That(File.ReadAllBytes(savePath), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(server.running, Is.True);
        var packet = BootstrapPackets().Single();
        Assert.That(packet.saveMissing, Is.False);
        Assert.That(packet.refusal, Is.EqualTo("The server already holds a world."));
    }
}
