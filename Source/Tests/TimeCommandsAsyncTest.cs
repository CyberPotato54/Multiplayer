using Multiplayer.Common;

namespace Tests;

// Plan 4, Task 9: pause, unpause and speed on a world with async time (spec 3.5, H8).
[TestFixture]
public class TimeCommandsAsyncTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        dir = new TempDataDir();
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

    private void Standalone(bool? async)
    {
        server = TestServers.Standalone(dir.Path);
        server.settings.timeControl = TimeControl.EveryoneControls;
        LagFixtures.Attach(server);
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        server.factionMemory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        var owners = MapOwnership.Load(saved, () => DateTime.UtcNow, () => 8);
        LagFixtures.AttachOffline(server, owners, async);
    }

    private ScheduledCommand? Last()
    {
        if (!server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var list) || list.Count == 0)
            return null;
        return ScheduledCommand.Deserialize(new ByteReader(list[^1]));
    }

    private int Count() =>
        server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var l) ? l.Count : 0;

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    [Test]
    public void Pause_FromAnAdminAndTheConsole_SendsPauseAll()
    {
        Standalone(true);
        var anna = AccountTestPlayers.AddPlaying(server, "anna", admin: true);

        server.HandleChatCommand(anna, "pause");
        Assert.That(Count(), Is.EqualTo(1));
        Assert.That(Last()!.type, Is.EqualTo(CommandType.PauseAll));
        Assert.That(Chat(anna), Does.Contain("Speed set to Paused."));

        server.HandleChatCommand(console, "pause");
        Assert.That(Count(), Is.EqualTo(2));
        Assert.That(Last()!.type, Is.EqualTo(CommandType.PauseAll));
        Assert.That(console.Messages, Does.Contain("Speed set to Paused."));
    }

    [Test]
    public void Pause_FromAPlayer_SendsNothing_R23()
    {
        Standalone(true);
        var ann = AccountTestPlayers.AddPlaying(server, "ann");
        server.HandleChatCommand(ann, "pause");
        Assert.That(Count(), Is.EqualTo(0));
        Assert.That(Chat(ann), Does.Contain(OfflineTexts.R23));
    }

    [Test]
    public void UnpauseAndSpeed_R23ForEveryone()
    {
        Standalone(true);
        var anna = AccountTestPlayers.AddPlaying(server, "anna", admin: true);
        server.HandleChatCommand(anna, "unpause");
        server.HandleChatCommand(anna, "speed 2");
        server.HandleChatCommand(console, "unpause");
        server.HandleChatCommand(console, "speed 2");

        Assert.That(Count(), Is.EqualTo(0));
        Assert.That(Chat(anna).Count(m => m == OfflineTexts.R23), Is.EqualTo(2));
        Assert.That(console.Messages.Count(m => m == OfflineTexts.R23), Is.EqualTo(2));
        Assert.That(console.Failures, Has.Count.EqualTo(2));
    }

    [Test]
    public void Pause_LowestWins_SendsTheResetVote()
    {
        Standalone(true);
        server.settings.timeControl = TimeControl.LowestWins;
        server.HandleChatCommand(console, "pause");
        var cmd = Last()!;
        Assert.That(cmd.type, Is.EqualTo(CommandType.TimeSpeedVote));
        Assert.That(cmd.data[0], Is.EqualTo((byte)TimeVote.ResetGlobal));
    }

    [Test]
    public void NoAsync_AndHosted_AsToday()
    {
        Standalone(false);
        var ann = AccountTestPlayers.AddPlaying(server, "ann");
        server.HandleChatCommand(ann, "pause");
        Assert.That(Last()!.type, Is.EqualTo(CommandType.GlobalTimeSpeed));
        Assert.That(Last()!.data, Is.EqualTo(new[] { (byte)TimeVote.Paused }));
        Assert.That(Chat(ann), Does.Contain("Speed set to Paused."));

        server = TestServers.Hosted("host");
        var guest = AccountTestPlayers.AddPlaying(server, "guest");
        server.HandleChatCommand(guest, "pause");
        Assert.That(Last()!.type, Is.EqualTo(CommandType.GlobalTimeSpeed));
        Assert.That(Last()!.data, Is.EqualTo(new[] { (byte)TimeVote.Paused }));
        Assert.That(Chat(guest), Does.Contain("Speed set to Paused."));
    }
}
