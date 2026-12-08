using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.API;
using Multiplayer.Client.Patches;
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
        // Who may change a colony's dials: a ColonyDifficultyMode as a byte (0 free, 1 locked). A new world starts on the working default.
        public byte colonyDifficultyMode = (byte)ColonyDifficultyPolicy.DefaultMode;
        public Dictionary<int, PlayerData> playerData = new(); // player id to player data
        public int nextSessionId;
        // The server's allowUnsafeActions, set by its UnsafeActions command. Shared state: the guards and cancels read it.
        public bool unsafeActionsAllowed;

        // Who sits a colony (D7): player id to the faction id of the colony he runs. Simulated state: only the server's Sitters
        // command writes it, and a join point saves it. Empty in a hosted game and a game without multifaction.
        public Dictionary<int, int> sitters = new();

        public string idBlockBase64;

        // Which rules the saved incident queues follow. 0 is a save from before the own map tick rule (protocol 5708
        // and earlier), whose map fire ticks may count on another clock. 1 is a save of 0.1.0 (protocol 5709): its
        // spectator's queue may hold colony map entries that never ran, and a held map's harbinger checks may have
        // piled up. 2 routes those entries to the map's owner and drops piled-up ones. The load brings an older save
        // up once (IncidentQueueOldSaveClocks). A new game starts on the current rules.
        public const int IncidentQueueClocksNow = 2;
        public int incidentQueueClocks = IncidentQueueClocksNow;

        // Which rules the saved colony clocks and tables follow: the highest step of ColonyClockRepair that this world has run.
        // 0 is a save from before the repair (0.1.2, or an unreleased 0.1.3 build without it). The load runs the steps above
        // the saved value once, at the end of Game.LoadGame, and raises the value first, so a later save is not repaired again.
        // A new game starts on the latest rules, which are the highest version in ColonyClockRepair.Steps. The save never
        // lowers it: a world saved by a build with newer rules keeps its marker.
        public int colonyClockRules = ColonyClockRepair.Latest;

        // The harbinger picker's turn (HarbingerTreeColony): the index in the colony roster after the last pick.
        // Saved, so a join point continues the turn.
        public int incidentRouteCursor;

        // The runtime verdict of the held caravans' pawn tick check (HeldCaravans.EndWorldTick): another mod took WorldPawns.WorldPawnsTick
        // over, so the hold stays off for this game. Saved with forceSave, so a join point carries it to a joiner, and a new game
        // starts on false. The hold is on only while the hook is in place and this is false.
        public bool heldPawnTickBypassed;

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
            // A save from before colony difficulty has no node and loads as 0, free: every colony may change its own dials.
            Scribe_Values.Look(ref colonyDifficultyMode, "colonyDifficultyMode", (byte)0, true);
            Scribe_Values.Look(ref incidentQueueClocks, "incidentQueueClocks", 0, true);
            // Saved with forceSave (written even at its default of 0), as incidentQueueClocks is. A save without it reads 0.
            Scribe_Values.Look(ref colonyClockRules, "colonyClockRules", 0, true);
            Scribe_Values.Look(ref incidentRouteCursor, "incidentRouteCursor", 0);
            Scribe_Values.Look(ref heldPawnTickBypassed, "heldPawnTickBypassed", false, true);

            // Two lists, sorted by player id. An empty table writes nothing, so a save without a sit is as it was; a save
            // from before the sitter has no nodes and loads an empty table.
            List<int> players = null, factions = null;
            if (Scribe.mode == LoadSaveMode.Saving)
                SitterSimRules.ToLists(sitters, out players, out factions);
            if (Scribe.mode != LoadSaveMode.Saving || sitters.Count > 0)
            {
                Scribe_Collections.Look(ref players, "sitterPlayers", LookMode.Value);
                Scribe_Collections.Look(ref factions, "sitterFactions", LookMode.Value);
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
                sitters = SitterSimRules.FromLists(players, factions);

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

        // The admin switch of colony difficulty (0 free, 1 locked). Synced and host only like SetVisitLink: SyncMethods.Init
        // registers it with SetHostOnly, so the server drops the command from a player who is not an admin. A byte that is no
        // mode is ignored, so a forged value cannot leave the world in a state the rule does not know.
        public void SetColonyDifficultyMode(byte mode)
        {
            if (ColonyDifficultyModes.FromByte(mode) is { } known)
                colonyDifficultyMode = (byte)known;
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
