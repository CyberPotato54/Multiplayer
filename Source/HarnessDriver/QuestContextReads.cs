using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Client;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld.QuestGen;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The reads and the notes of the quest generation recorder
    // (QuestContextVerbs.cs, R-QCTX1). They send nothing, write nothing of the game and draw no random number.
    internal static partial class Mp
    {
        private sealed class QuestGenNote
        {
            public string Faction;
            public string Mode;
        }

        private static readonly Dictionary<string, QuestGenNote> questGenByRoot = new Dictionary<string, QuestGenNote>();
        private static int questGenSpectator, questGenStory, questGenStorySpectator;

        /// <summary>Notes one generation and returns the fields of its `quest-gen` event (null for a quest without a root).
        /// The faction is the one in force (Faction.OfPlayer: the colony, the spectator, or none); the mode is story-world
        /// (a storyteller turn inside the world tick), story-map (inside a map's tick), world, map, or cmd (neither tick:
        /// a command, a load, anything else). A tick generation under the spectator counts in quest-gen-spectator; when it
        /// came from the world tick's storyteller turn it counts in quest-gen-story-spectator too, which is the number the
        /// plan's premise is about.</summary>
        public static (string Key, string Value)[] RecordQuestGen(Quest quest, bool inStoryteller)
        {
            var root = quest?.root?.defName;
            if (root == null)
                return null;
            var inWorld = AsyncWorldTimeComp.tickingWorld;
            var inMap = AsyncTimeComp.tickingMap != null;
            var tick = inWorld || inMap;
            var mode = inStoryteller && inWorld ? "story-world" : inStoryteller && inMap ? "story-map"
                : inWorld ? "world" : inMap ? "map" : "cmd";
            var player = Faction.OfPlayer;
            var spectator = player != null && player == MP.game?.worldComp?.spectatorFaction;
            var faction = player == null ? "none" : player.loadID.ToString(CultureInfo.InvariantCulture);
            questGenByRoot[root] = new QuestGenNote { Faction = faction, Mode = mode };
            if (mode == "story-world")
            {
                questGenStory++;
                if (spectator)
                    questGenStorySpectator++;
            }

            if (!tick)
                return null;
            if (spectator)
                questGenSpectator++;
            return new[]
            {
                ("root", root), ("quest", quest.id.ToString(CultureInfo.InvariantCulture)), ("faction", faction),
                ("mode", mode), ("spectator", spectator ? "true" : "false"),
                ("tick", Find.TickManager == null ? "-1" : Find.TickManager.TicksGame.ToString(CultureInfo.InvariantCulture)),
            };
        }

        /// <summary>The faction in force when the newest quest of the root was generated on this PC, or none.</summary>
        public static string QuestGenFactionText(string root) =>
            questGenByRoot.TryGetValue(root, out var note) ? note.Faction : "none";

        /// <summary>The kind of generation of the newest quest of the root (see RecordQuestGen), or none.</summary>
        public static string QuestGenModeText(string root) =>
            questGenByRoot.TryGetValue(root, out var note) ? note.Mode : "none";

        /// <summary>How many quests this process generated in a world or map tick under the spectator's context.</summary>
        public static string QuestGenSpectatorText() => questGenSpectator.ToString(CultureInfo.InvariantCulture);

        /// <summary>How many quests this process generated in a storyteller turn of the world tick, under any faction.</summary>
        public static string QuestGenStoryText() => questGenStory.ToString(CultureInfo.InvariantCulture);

        /// <summary>How many of those were under the spectator's context.</summary>
        public static string QuestGenStorySpectatorText() => questGenStorySpectator.ToString(CultureInfo.InvariantCulture);
    
        // ---- quest-subquest (route E of the quest owner plan, at the generation entry) ----

        private static string subquestParent, subquestChild;

        /// <summary>The label of the debug action HarnessSpectatorSubquest.</summary>
        public const string SpectatorSubquestLabel = "harnessspectatorsubquest";

        /// <summary>Keeps the roots the action will use on this PC (it runs on every PC, with no arguments of its own).</summary>
        public static void StoreSubquestRoots(string parent, string child)
        {
            subquestParent = parent;
            subquestChild = child;
        }

        /// <summary>Whether an open quest of the root exists that the local colony owns.</summary>
        public static bool OwnsOpenQuest(string root)
        {
            var quest = FirstQuestOfRoot(root);
            return quest != null && QuestOwners.OwnerOf(quest) is { } owner && owner == MP.RealPlayerFaction?.loadID;
        }

        /// <summary>The debug action that quest-subquest sends; it runs inside the debug command on every PC. It opens the spectator's context,
        /// opens the parent's scope the way the part patches do (QuestGenContext.EnterParent), generates the first child with a `points` slate
        /// and leaves both, the scope in a finally. It does not run the part patches.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessspectatorsubquest", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessSpectatorSubquest()
        {
            var spectator = MP.WorldComp?.spectatorFaction;
            var parent = subquestParent == null ? null : FirstQuestOfRoot(subquestParent);
            var child = subquestChild == null ? null : DefDatabase<QuestScriptDef>.GetNamedSilentFail(subquestChild);
            if (spectator == null || parent == null || child == null)
            {
                Log.Error("[harness] harnessspectatorsubquest: spectator " + (spectator != null) + ", parent " + subquestParent +
                          " found " + (parent != null) + ", child " + subquestChild + " found " + (child != null));
                return;
            }

            var slate = new Slate();
            slate.Set("points", 500f);
            var context = AccessTools.TypeByName("Multiplayer.Client.Factions.QuestGenContext");
            var enter = context == null ? null : AccessTools.Method(context, "EnterParent");
            var leave = context == null ? null : AccessTools.Method(context, "LeaveParent");
            using (MpScope.PushFaction(spectator))
            {
                object scope = null;
                try
                {
                    if (enter != null && leave != null)
                        scope = enter.Invoke(null, new object[] { parent });
                    QuestUtility.GenerateQuestAndMakeAvailable(child, slate);
                }
                finally
                {
                    if (scope != null)
                        leave.Invoke(null, new[] { scope });
                }
            }
        }
}
}
