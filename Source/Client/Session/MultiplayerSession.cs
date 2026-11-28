using System.Collections.Generic;
using System.Diagnostics;
using LudeonTK;
using Multiplayer.Client.Networking;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Multiplayer.Client
{
    public class MultiplayerSession : IConnectionStatusListener
    {
        public string gameName;
        public int playerId;
        // "Server: <build> · You: <build>", set when the join data arrives. Null before. Shown by the connecting window.
        public string buildsLine;
        // The server's build, cleaned, set when the join data arrives. Null before. Read by Make a report.
        public string serverBuild;

        public int receivedCmds;
        public int remoteTickUntil;
        public int remoteSentCmds;

        public ConnectionBase client;
        public PacketLogWindow writerLog = new(true);
        public PacketLogWindow readerLog = new(false);
        public int myFactionId;
        public List<PlayerInfo> players = new();
        public GameDataSnapshot dataSnapshot;
        public LocationPings locationPings = new();
        public PlayerCursors playerCursors = new();
        public int autosaveCounter;
        public float? lastSaveAt;

        public bool replay;
        public int replayTimerStart = -1;
        public int replayTimerEnd = -1;
        public bool showTimeline;

        public bool desynced;

        public List<CSteamID> pendingSteam = new();
        public List<CSteamID> knownUsers = new();

        public const int MaxMessages = 200;
        public List<ChatMsg> messages = new();
        public bool hasUnread;
        public bool ghostModeCheckbox;

        public Process arbiter;
        public bool ArbiterPlaying => players.Any(p => p.type == PlayerType.Arbiter && p.status == PlayerStatus.Playing);

        public IConnector connector;
        public bool isStandaloneServer;
        public float autosaveInterval;
        public AutosaveUnit autosaveUnit;
        // From Server_ProtocolOk. Kept for compatibility; the client no longer reads it. The shared value is
        // MultiplayerGameComp.unsafeActionsAllowed.
        public bool allowUnsafeActions;
        public bool ConnectedToStandaloneServer => client != null && isStandaloneServer;

        public void Stop()
        {
            if (client != null)
            {
                client.Close(MpDisconnectReason.Internal);
                client.ChangeState(ConnectionStateEnum.Disconnected);
            }

            if (arbiter != null)
            {
                arbiter.TryKill();
                arbiter = null;
            }
        }

        public PlayerInfo GetPlayerInfo(int id) => players.FirstOrDefault(p => p.id == id);

        public void AddMsg(string msg, bool notify = true, bool rawMessage = false)
        {
            AddMsg(new ChatMsg_Text(msg, rawMessage), notify);
        }

        public void AddMsg(ChatMsg msg, bool notify = true)
        {
            var window = ChatWindow.Opened;

            if (window != null)
                window.OnChatReceived();
            else if (notify)
                NotifyChat();

            messages.Add(msg);

            if (messages.Count > MaxMessages)
                messages.RemoveAt(0);
        }

        public void NotifyChat()
        {
            hasUnread = true;
            SoundDefOf.PageChange.PlayOneShotOnCamera();
        }

        public void Reconnect(string username)
        {
            Multiplayer.username = username;
            ClientUtil.TryConnectWithWindow(connector);
        }

        public void Connected()
        {
        }

        public void Disconnected(SessionDisconnectInfo info)
        {
            var offer = Reconnector.Offer(ref info, this);
            // Built while the session still exists: the window shows after the session is gone.
            var report = ReportFactsOf(info);

            MpUI.ClearWindowStack();

            Find.WindowStack.Add(new DisconnectedWindow(info)
            {
                reconnect = offer,
                report = report,
                reportConnect = connector?.GetConnectionString(),
                pinWait = PinWaitRetrier.Offer(info, this),
                returnToServerBrowser = Multiplayer.Client?.State != ConnectionStateEnum.ClientPlaying
            });
        }

        // The facts of Make a report for a disconnect. The text is the server's own text for a keyed refusal and the
        // window's title and description otherwise; ProblemReport cleans it.
        private ReportFacts ReportFactsOf(SessionDisconnectInfo info)
        {
            var text = info.keyedText ?? $"{info.titleTranslated} {info.descTranslated}".Trim();

            return new ReportFacts(
                System.DateTime.UtcNow,
                ReportKind.Disconnect,
                MpVersion.Version,
                serverBuild ?? info.serverBuild,
                info.reason?.ToString(),
                text,
                Current.ProgramState == ProgramState.Playing ? TickPatch.Timer : null,
                ConnectionText.HostOf(connector?.GetConnectionString()));
        }

        public void ReapplyPrefs()
        {
            Application.runInBackground = true;
        }

        public void ProcessTimeControl()
        {
            if (receivedCmds >= remoteSentCmds)
                TickPatch.tickUntil = remoteTickUntil;
        }

        // The number the next held command takes in the send order (ScheduledCommand.order). It only grows, across
        // sessions too, so a command that arrives is always numbered after every command the client already holds,
        // also after the ones of a log it numbered on loading (CommandQueues.NumberInSendOrder).
        public static long nextCmdOrder;

        // Debug only. Off, a live client queues map commands on their maps, while a loading client still runs every
        // command from the world queue in send order (Loader.PostLoad), so live and loaded clients can run apart.
        [TweakValue("Multiplayer")] public static bool consistentCommandOrder = true;
        public void ScheduleCommand(ScheduledCommand cmd)
        {
            MpLog.Debug(cmd.ToString());
            cmd.order = nextCmdOrder++;
            dataSnapshot.MapCmds.GetOrAddNew(cmd.mapId).Add(cmd);

            if (Current.ProgramState != ProgramState.Playing) return;

            // Minimal code impact fix for #733. Having all the commands be added to a single queue gets rid of the
            // out-of-order execution problem.
            if (cmd.mapId == ScheduledCommand.Global || consistentCommandOrder)
                Multiplayer.AsyncWorldTime.Cmds.Enqueue(cmd);
            else
                cmd.GetMap()?.AsyncTime().Cmds.Enqueue(cmd);
        }

        public void Update()
        {
            locationPings.UpdatePing();
        }
    }
}
