using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

// OD2-QUEST-1 (design 4.13): StorytellerComp_ImportantQuest.BeenGivenQuest is "any quest in the one quest manager with
// this root" (decompile RimWorld/StorytellerComp_ImportantQuest.cs:12), read by MakeIntervalIncidents (:14-24). The
// MechanoidSignal comp targets Map_PlayerHome after day 6, so it runs in each colony's storyteller in that colony's map
// tick, where StorytellerTargetsPatch makes the map context the only target. The first colony's grav engine quest then
// blocked every other colony for ever. In a multifaction game the getter answers for the colony whose map ticks: a quest
// of the root counts only when its colony is that colony. A quest generated since 5707 carries its colony in the owner
// record (W3); an older MechanoidSignal is found through its spawn parts' colonist (QuestOwners.ColonyOf); an
// unattributed quest blocks nobody. Outside a colony's map tick the vanilla getter runs.
[HarmonyPatch(typeof(StorytellerComp_ImportantQuest), nameof(StorytellerComp_ImportantQuest.BeenGivenQuest), MethodType.Getter)]
static class ImportantQuestPerColony
{
    // The getter is short; Mono could inline it into MakeIntervalIncidents' iterator and bypass the prefix.
    static bool Prepare(MethodBase original)
    {
        if (original != null) MpUtil.MarkNoInlining(original);
        return true;
    }

    static bool Prefix(StorytellerComp_ImportantQuest __instance, ref bool __result)
    {
        if (Multiplayer.Client == null) return true;
        if (Multiplayer.game?.gameComp is not { multifaction: true }) return true;
        if (Multiplayer.MapContext is not { } map || MapRouting.OwnerOf(map) is not { } colony) return true;

        var root = __instance.Props.questDef;
        __result = QuestGatingRule.BeenGivenTo(colony.loadID,
            Find.QuestManager.QuestsListForReading.Where(q => q.root == root).Select(QuestOwners.ColonyOf));
        return false;
    }
}
