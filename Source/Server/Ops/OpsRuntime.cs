using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Modules;

namespace Multiplayer.Server.Ops;

/// <summary>
/// The state of the operations module on one standalone server. F0's static OpsModule forwards its phases here. Each
/// feature of the plan fills one marked region per phase; a region runs inside its own guard, so a fault in one region
/// skips no other region.
/// </summary>
public sealed class OpsRuntime
{
    private readonly MultiplayerServer server;
    private readonly string dataDir;
    private readonly OpsLog log;
    private readonly CancellationTokenSource stop = new();
    private Stopwatch stoppedSince = new();

    #region control (Task 5)
    private Thread? controlThread;
    #endregion
    #region status (Task 11)
    private ServerStatusTracker? tracker;
    private StatusCadence? cadence;
    private StatusFileWriter? writer;
    private DateTime startedUtc;
    private DateTime? baseSaveUtc;
    private bool baseSaveRead;
    private int? previousTick;
    private Thread? statusThread;

    public ServerStatusTracker? Tracker => tracker;
    public StatusFileWriter? StatusWriter => writer;

    private StatusSnapshot CaptureStatus(string state) =>
        ServerStatus.Capture(server, tracker!,
            new StatusInputs(state, startedUtc, baseSaveUtc, previousTick, cadence!.NextUpdateSeconds,
                WebhookStatus()));

    /// <summary>
    /// The time of the join point the world started from, null when it is not known. A base generation that a join
    /// point or a restore point made gives its CreatedUtc (a start that rewrote Saved/ from it makes the file's time
    /// newer than the world). An adopted base generation was made at a start from the Saved/ it found, so its
    /// CreatedUtc is that start's time and says nothing about the world (F-6 of the round 1 final review): the time of
    /// Saved/world.dat is the world's, as spec P3's status table gives it, unless the file is newer than the
    /// generation, which means a start wrote Saved/ from it (a rollback to it); the world's time is then unknown.
    /// Without a base generation, the time of Saved/world.dat. The history is the server thread's, so this runs there
    /// (F-9).
    /// </summary>
    private DateTime? BaseSaveUtc()
    {
        var world = Path.Combine(dataDir, "Saved", "world.dat");
        DateTime? fileUtc = File.Exists(world) ? File.GetLastWriteTimeUtc(world) : null;

        var history = server.history;
        var id = history?.BaseGeneration;
        var g = history != null && id != null ? history.List().FirstOrDefault(i => i.Id == id) : null;
        if (g == null) return fileUtc;
        if (g.Kind != "adopted") return g.CreatedUtc;

        // CreatedUtc has whole seconds, and a world seeded from save.zip at this start is adopted within the second.
        return fileUtc is { } t && t <= g.CreatedUtc.ToUniversalTime().AddSeconds(1) ? fileUtc : null;
    }

    private void PostSnapshot()
    {
        if (!baseSaveRead)
        {
            baseSaveUtc = BaseSaveUtc();
            baseSaveRead = true;
        }

        var snapshot = CaptureStatus(server.BootstrapMode ? "bootstrap" : "running");
        previousTick = server.gameTimer;
        writer!.Post(snapshot);
    }

    private void OnStatusSecond()
    {
        var busy = server.playerManager.Players.Count > 0 || server.shutdown?.Active == true;
        if (cadence!.OnSecond(busy, server.UtcNow(), tracker!.LastEventUtc)) PostSnapshot();
    }
    #endregion
    #region shutdown (Task 12)
    private ShutdownCountdown? countdown;

    private void Register(string name, IChatCommand command, string description, string usage)
    {
        if (server.chatCmdManager.TryGetCommandInfo(name, out _))
            ServerLog.Error($"Command {name} is already registered; the operations module left it in place.");
        else
            server.RegisterChatCommand(new[] { name }, command, description, usage, requiresHost: true);
    }
    #endregion
    #region webhook (Task 13)
    private WebhookQueue? webhookQueue;
    private WebhookSender? sender;
    private Thread? webhookThread;
    private DiscordStatusMessage? statusMessage;
    private Thread? statusMessageThread;
    private volatile StatusBoardSnapshot? statusBoard;

    public WebhookSender? Webhook => sender;
    public DiscordStatusMessage? StatusMessage => statusMessage;

    /// <summary>A test replaces the HTTP handler of the Discord status message. Set before <see cref="Started"/>.</summary>
    public HttpMessageHandler? StatusMessageHandler { get; set; }

    private StatusWebhook? WebhookStatus()
    {
        if (sender == null) return null;
        var status = ToStatus(sender.Counters);
        return statusMessage is { IsOn: true } m ? status with { StatusMessage = m.LastResult } : status;
    }

    /// <summary>
    /// Once a second on the server thread, while the Discord status message is on: the immutable snapshot that its
    /// thread reads. The thread never touches the server.
    /// </summary>
    private void CaptureStatusBoard()
    {
        var settings = server.standaloneSettings;
        if (!settings.Social.StatusMessage || settings.Ops.WebhookUrl == null)
        {
            statusBoard = null;
            return;
        }

        var spectators = server.worldData.spectatorFactionId;
        var labels = new Dictionary<int, string>();
        var players = new List<StatusBoardPlayer>();
        foreach (var p in server.PlayingPlayers)
        {
            if (p.IsArbiter) continue;
            string? colony = null;
            if (p.FactionId != spectators)
            {
                if (!labels.TryGetValue(p.FactionId, out colony))
                    labels[p.FactionId] = colony = ColonyLabel.Of(server, p.FactionId).Colony;
            }

            players.Add(new StatusBoardPlayer(p.Username, colony));
        }

        statusBoard = new StatusBoardSnapshot(server.settings.gameName, startedUtc, server.UtcNow(), MpVersion.Version,
            players);
    }

    /// <summary>The one mapping from the sender's counters to the status file's webhook object.</summary>
    public static StatusWebhook ToStatus(WebhookCounters c) =>
        new(c.Enabled, c.Queued, c.Sent, c.Failed, c.Dropped, c.LastResult, c.LastUtc);

    private void OnWebhookEvent(ServerEvent e)
    {
        if (e.Kind == "settings.reloaded")
        {
            sender!.Reconfigure(server.standaloneSettings.Ops);
            LogWebhookState();
        }

        sender!.OnEvent(e, server.settings.gameName, server.Stopping, SocialModule.For(server) is { } social ? social.Mentions : null);
    }

    private void LogWebhookState()
    {
        var c = sender!.Counters;
        ServerLog.Log(c.Enabled
            ? $"Webhook: {c.Format} notifications to {c.Host} for {c.Kinds} event kinds."
            : "Webhook: off, no url in [webhook].");
    }
    #endregion

    public OpsRuntime(MultiplayerServer server, string dataDir, string socketPath, OpsLog? log = null)
    {
        if (!server.IsStandaloneServer)
            throw new ArgumentException("OpsRuntime runs on a standalone server only.");

        this.server = server;
        this.dataDir = dataDir;
        this.log = log ?? new OpsLog(() => server.UtcNow());
        Control = new ControlListener(server, socketPath, this.log);
    }

    public ControlListener Control { get; }

    /// <summary>Command and handler registration only. No file, socket or thread.</summary>
    public void AfterLoad()
    {
        #region status (Task 11)
        Run("module", () =>
        {
            tracker = new ServerStatusTracker();
            cadence = new StatusCadence();
            writer = new StatusFileWriter(Path.Combine(dataDir, "status.json"), log);
            server.events.Raised += log.Guard<ServerEvent>("tracker", tracker.OnEvent);
            startedUtc = server.UtcNow();
            server.EverySecond += log.Guard("capture", OnStatusSecond);
        });
        #endregion
        #region shutdown (Task 12)
        Run("module", () =>
        {
            countdown = new ShutdownCountdown(server, () => server.standaloneSettings.Ops.JoinPointLeadSeconds);
            server.shutdown = countdown;
            server.EverySecond += log.Guard("countdown", countdown.Tick);
            Register("shutdown", new ShutdownCommand(countdown), "Stop the server after a countdown with notice to the players.",
                "shutdown <time> [reason] | shutdown warn <time> [reason] | shutdown cancel | shutdown status");
        });
        #endregion
        #region webhook (Task 13)
        Run("module", () =>
        {
            webhookQueue = new WebhookQueue();
            sender = new WebhookSender(webhookQueue, server.standaloneSettings.Ops, log, utcNow: server.UtcNow);
            server.events.Raised += log.Guard<ServerEvent>("sink", OnWebhookEvent);
            statusMessage = new DiscordStatusMessage(dataDir, () => server.standaloneSettings.Ops,
                () => server.standaloneSettings.Social, () => statusBoard, log, server.UtcNow, handler: StatusMessageHandler);
            server.EverySecond += log.Guard("status-message", CaptureStatusBoard);
            Register("webhook", new WebhookCommand(server, sender)
                {
                    StatusMessageResult = () => statusMessage is { IsOn: true } m ? m.LastResult : null
                }, "Show the webhook's state or send a test notification.", "webhook status | webhook test");
            server.hostStatusExtras = () =>
            {
                var c = sender!.Counters;
                return new HostStatusExtras(startedUtc, tracker?.LastJoinPointUtc ?? baseSaveUtc, c.Host,
                    c.Enabled ? WebhookCommand.LastText(c, server.UtcNow()) : "off");
            };
        });
        #endregion
    }

    public void Started()
    {
        Run("module", () => ServerLog.Log(
            $"Build {MpVersion.Version}, protocol {MpVersion.Protocol}. Clients with sameBuildOnly join with this build only."));
        #region control (Task 5)
        Run("module", () =>
        {
            if (Control.Prepare()) controlThread = OpsThread.Start("control", Control.Step, stop.Token, log);
        });
        #endregion
        #region status (Task 11)
        Run("module", () =>
        {
            // The base save time is read by the first snapshot, on the server thread (F-9).
            writer!.Start();
            statusThread = OpsThread.Start("status", writer.Step, stop.Token, log);
            server.Enqueue(log.Guard("capture", PostSnapshot));
        });
        #endregion
        #region webhook (Task 13)
        Run("module", () =>
        {
            LogWebhookState();
            webhookThread = OpsThread.Start("webhook", sender!.Step, stop.Token, log);
        });
        Run("module", () =>
        {
            // The ids of the last run are read here, off the registration phase. With the message off the thread only
            // waits: it makes no HTTP call and writes no file.
            statusMessage!.Load();
            statusMessageThread = OpsThread.Start("status-message", statusMessage.Step, stop.Token, log);
        });
        #endregion
    }

    /// <summary>Runs on the main thread after the server thread ended.</summary>
    public void Stopped()
    {
        stoppedSince = Stopwatch.StartNew();
        stop.Cancel();
        #region control (Task 5)
        Run("module", () =>
        {
            Control.Stop();
            controlThread?.Join(TimeSpan.FromMilliseconds(100));
        });
        #endregion
        #region status (Task 11)
        Run("module", () =>
        {
            statusThread?.Join(TimeSpan.FromMilliseconds(100));
            if (writer != null && tracker != null && cadence != null) writer.WriteFinal(CaptureStatus("stopped"));
        });
        #endregion
        #region webhook (Task 13)
        Run("module", () =>
        {
            if (sender == null) return;
            var budget = TimeSpan.FromSeconds(1.5) - stoppedSince.Elapsed;
            sender.Stop(budget < TimeSpan.Zero ? TimeSpan.Zero : budget);
            webhookThread?.Join(TimeSpan.FromMilliseconds(100));
        });
        Run("module", () =>
        {
            // The stopped text goes out inside what is left of the same budget, and never past a second.
            if (statusMessage == null) return;
            var left = TimeSpan.FromSeconds(1.5) - stoppedSince.Elapsed;
            if (left > TimeSpan.FromSeconds(1)) left = TimeSpan.FromSeconds(1);
            statusMessage.Stop(left < TimeSpan.Zero ? TimeSpan.Zero : left);
            statusMessageThread?.Join(TimeSpan.FromMilliseconds(100));
        });
        #endregion
    }

    private void Run(string name, Action body) => log.Guard(name, body)();
}
