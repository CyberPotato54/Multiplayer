using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.API;
using Multiplayer.Client.Saving;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.Comp
{
    public class MultiplayerGameComp : IExposable, IHasSessionData
    {
        public bool asyncTime;
        public bool multifaction;
        public bool debugMode;
        public bool logDesyncTraces;
        public PauseOnLetter pauseOnLetter;
        public TimeControl timeControl;
        public bool visitLink = true; // the admin switch of the visit link
        public Dictionary<int, PlayerData> playerData = new(); // player id to player data
        public int nextSessionId;
        // The server's allowUnsafeActions, set by its UnsafeActions command. Shared state: the guards and cancels read it.
        public bool unsafeActionsAllowed;

        public string idBlockBase64;

        // Which rule the saved incident queues' map fire ticks follow. 0 is a save from before the own map tick rule
        // (protocol 5708 and earlier), whose fire ticks may count on another clock; the load moves them once
        // (IncidentQueueOldSaveClocks). A new game starts on the current rule.
        public const int IncidentQueueClocksNow = 1;
        public int incidentQueueClocks = IncidentQueueClocksNow;

        public bool IsLowestWins => timeControl == TimeControl.LowestWins;

        public PlayerData LocalPlayerDataOrNull => playerData.GetValueOrDefault(Multiplayer.session.playerId);

        public void ExposeData()
        {
            Scribe_Values.Look(ref asyncTime, "asyncTime", true, true);
            Scribe_Values.Look(ref multifaction, "multifaction", false, true);
            Scribe_Values.Look(ref debugMode, "debugMode");
            Scribe_Values.Look(ref logDesyncTraces, "logDesyncTraces");
            Scribe_Values.Look(ref pauseOnLetter, "pauseOnLetter");
            Scribe_Values.Look(ref timeControl, "timeControl");
            Scribe_Values.Look(ref nextSessionId, "nextSessionId");
            Scribe_Values.Look(ref unsafeActionsAllowed, "unsafeActionsAllowed");
            Scribe_Values.Look(ref visitLink, "visitLink", true, true);
            Scribe_Values.Look(ref incidentQueueClocks, "incidentQueueClocks", 0, true);

            // Store for back-compat conversion in GameExposeComponentsPatch
            if (Scribe.mode == LoadSaveMode.LoadingVars)
                Scribe_Values.Look(ref idBlockBase64, "globalIdBlock");
        }

        public void WriteSessionData(ByteWriter writer)
        {
            SyncSerialization.WriteSync(writer, playerData);
        }

        public void ReadSessionData(ByteReader reader)
        {
            playerData = SyncSerialization.ReadSync<Dictionary<int, PlayerData>>(reader);
            DebugSettings.godMode = LocalPlayerDataOrNull?.godMode ?? false;
        }

        [SyncMethod(debugOnly = true)]
        public void SetGodMode(int playerId, bool godMode)
        {
            playerData[playerId].godMode = godMode;
        }

        // Synced and host only: SyncMethods.Init registers it with SetHostOnly, because SyncMethodAttribute has no
        // hostOnly field. The server drops the command from a player who is not an admin.
        public void SetVisitLink(bool on)
        {
            visitLink = on;
        }

        public TimeSpeed GetLowestTimeVote(int tickableId, bool excludePaused = false) =>
            GetLowestTimeVote(new[] { tickableId }, excludePaused);

        // The lowest vote any player stored under any of the ids (a visit link group's ids, Task 22), Paused left out
        // when asked; no vote gives Paused. The minimum is the rules' own, VisitLinkRules.LowestVote.
        public TimeSpeed GetLowestTimeVote(IReadOnlyCollection<int> tickableIds, bool excludePaused = false)
        {
            var votes = new List<KeyValuePair<int, byte>>();
            foreach (var player in playerData.Values)
                foreach (var vote in player.AllTimeVotes)
                    if (!excludePaused || vote.Value != TimeVote.Paused)
                        votes.Add(new KeyValuePair<int, byte>(vote.Key, (byte)vote.Value));
            return (TimeSpeed)VisitLinkRules.LowestVote(votes, tickableIds);
        }

        public void ResetAllTimeVotes(int tickableId)
        {
            playerData.Values.Do(p => p.SetTimeVote(tickableId, TimeVote.PlayerResetTickable));
        }
    }
}
