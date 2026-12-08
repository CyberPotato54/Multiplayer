using System.Globalization;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Harness.Shared;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The read keys of the rare quest cooldowns (v0.1.3 quest owner plan,
    // Stage 3, task T6, the rows R-QCD1 to R-QCD4). All five only read: they send nothing, write nothing of the game's state and draw no random
    // number. quest-weight and epic-open push the colony for the length of one read, as a storyteller turn does.
    internal static partial class Mp
    {
        // The table of the colony stamps, or null without the world comp.
        private static ColonyStampTable QuestCooldownTable() => MP.game?.worldComp?.colonyStamps?.Table;

        /// <summary>The days left of a colony's stamp for a quest script, on the world clock, rounded down; `0` when the colony has no stamp,
        /// the stamp ran out, or the script is unknown (so a control build without the writers reads `0`). The subject is
        /// &lt;factionId&gt;:&lt;QuestScriptDef&gt;. It reads the table directly.</summary>
        public static string QuestCooldownText(string subject)
        {
            var (factionId, root) = DlcChecks.ParseIdDef("quest-cooldown", subject);
            var def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(root);
            var stamp = QuestCooldownTable()?.Get(factionId, QuestCooldownKeys.Quest(root));
            if (def == null || stamp == null)
                return "0";
            var left = (long)stamp.Value + (long)(QuestCooldownRule.TicksPerDay * def.minRefireDays) - ClockStamps.WorldClock();
            return left <= 0 ? "0" : ((long)(left / (long)QuestCooldownRule.TicksPerDay)).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>`zero` or `positive`: vanilla's own weight function for the root at 600 points against the world's story state, judged
        /// under the colony as its storyteller turn is. It uses the game's public method, so a control build reads the shared gate: `zero` for
        /// both colonies once one has a quest of the root. `none` for an unknown root or colony.</summary>
        public static string QuestWeightText(string subject)
        {
            var (factionId, root) = DlcChecks.ParseIdDef("quest-weight", subject);
            var def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(root);
            var faction = FactionById(factionId);
            if (def == null || faction == null)
                return "none";
            float weight;
            using (MpScope.PushFaction(faction))
                weight = NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight(def, 600f, Find.World.StoryState);
            return weight > 0f ? "positive" : "zero";
        }

        /// <summary>How many open epic quests (not yet accepted or ongoing) the colony's epic gate shows, as `EpicQuestGate.OpenEpicQuests`
        /// returns them under the colony. The helper's telemetry is put back as it was, so `epic-gate-last` still tells what the comp's own
        /// scan showed. `none` when the colony names no faction.</summary>
        public static string EpicOpenText(string subject)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            var shown = EpicQuestGate.Shown;
            var had = shown.TryGetValue(faction.loadID, out var before);
            var count = 0;
            using (MpScope.PushFaction(faction))
                foreach (var quest in EpicQuestGate.OpenEpicQuests(Find.QuestManager))
                    if (quest.State == QuestState.NotYetAccepted || quest.State == QuestState.Ongoing)
                        count++;
            if (had)
                shown[faction.loadID] = before;
            else
                shown.Remove(faction.loadID);
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>How many epic quests the epic gate showed the colony at the comp's last scan (telemetry of the gate, never read by the
        /// simulation); `none` before the comp ran or on a build without the gate.</summary>
        public static string EpicGateLastText(string subject)
        {
            var faction = ColonyFaction(subject);
            return faction != null && EpicQuestGate.Shown.TryGetValue(faction.loadID, out var count)
                ? count.ToString(CultureInfo.InvariantCulture)
                : "none";
        }

        /// <summary>The raw value of a colony's row in the stamp table, or `none`. The subject is &lt;factionId&gt;:quest:&lt;QuestScriptDef&gt; or
        /// &lt;factionId&gt;:incident:&lt;IncidentDef&gt;.</summary>
        public static string ColonyStampText(string subject)
        {
            var parts = subject.Split(':');
            if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var factionId))
                throw new System.ArgumentException("colony-stamp: the subject must be <id>:quest:<Def> or <id>:incident:<Def>, got '" + subject + "'");
            var key = parts[1] == "quest" ? QuestCooldownKeys.Quest(parts[2]) : QuestCooldownKeys.Incident(parts[2]);
            var value = QuestCooldownTable()?.Get(factionId, key);
            return value == null ? "none" : value.Value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
