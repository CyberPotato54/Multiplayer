using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Server.Modules;

namespace Tests;

/// <summary>
/// A standalone test server with the notes module loaded, a clock the test moves and the console as a private source.
/// </summary>
public sealed class NotesRig : IDisposable
{
    public readonly TempDataDir Dir = new();
    public readonly List<string> Info = [];
    public readonly List<string> Errors = [];
    public readonly PrivateRecordingChatSource Console = new();
    public DateTime Now = new(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
    public MultiplayerServer Server = null!;
    public EventRecorder Events = null!;
    private readonly string? settingsText;
    private readonly Action<string>? oldRestrict;

    public NotesRig(string? settingsText = null)
    {
        this.settingsText = settingsText;
        ServerLog.info = Info.Add;
        ServerLog.error = Errors.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
    }

    public string FilePath => Dir.File("mailbox.toml");

    /// <summary>A new server on the same data directory, as after a restart: the module loads the file.</summary>
    public void Start()
    {
        Server = TestServers.Standalone(Dir.Path);
        if (settingsText != null) Server.standaloneSettings = SettingsFile.Read(settingsText).Tables;
        Server.UtcNow = () => Now;
        Events = new EventRecorder(Server);
        NotesModule.AfterLoad(new ServerHost(Server, Dir.Path, []));
    }

    /// <summary>What a stop does: the Stopped phase of the module, then a new server.</summary>
    public void Restart()
    {
        NotesModule.Stopped(new ServerHost(Server, Dir.Path, []));
        Info.Clear();
        Errors.Clear();
        Start();
    }

    public ServerPlayer Join(string name, bool admin = false) =>
        AccountTestPlayers.AddPlaying(Server, name, admin: admin);

    /// <summary>
    /// A joiner whose world has been sent but not loaded: the connection is in ServerPlaying and the status is still
    /// Simulating, as in the game until the client says it is ready.
    /// </summary>
    public ServerPlayer JoinLoading(string name)
    {
        var player = AccountTestPlayers.AddPlaying(Server, name);
        player.status = PlayerStatus.Simulating;
        return player;
    }

    /// <summary>What Client_WorldReady does to the status.</summary>
    public static void WorldReady(ServerPlayer player) => player.status = PlayerStatus.Playing;

    public void Leave(ServerPlayer player) =>
        Server.playerManager.SetDisconnected(player.conn, MpDisconnectReason.ClientLeft);

    /// <summary>Counts n seconds: the clock moves and the server raises EverySecond each time.</summary>
    public void Second(int n = 1)
    {
        for (var i = 0; i < n; i++)
        {
            Now = Now.AddSeconds(1);
            Server.RaiseEverySecond();
        }
    }

    public void Say(IChatSource source, string line) => Server.HandleChatCommand(source, line);

    public static IReadOnlyList<(string Msg, bool Raw)> Lines(ServerPlayer player) =>
        ((CapturingConnection)player.conn).Sent
        .Where(p => p.Id == Packets.Server_Chat)
        .Select(p =>
        {
            var packet = new ServerChatPacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return (packet.msg, packet.rawMessage);
        })
        .ToList();

    public static string LastText(ServerPlayer player) => Lines(player).Last().Msg;

    public void Dispose()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        Dir.Dispose();
    }
}

/// <summary>A server-side connection whose sends throw while Break is set.</summary>
public sealed class BreakableConnection : ConnectionBase
{
    public bool Break;
    public bool Closed;

    public BreakableConnection(string username)
    {
        this.username = username;
    }

    public override int Latency { get => 0; set { } }

    protected override void SendRaw(byte[] raw, bool reliable)
    {
        if (Break) throw new InvalidOperationException("the link is broken");
    }

    protected override void OnClose(ServerDisconnectPacket? goodbye) => Closed = true;
}
