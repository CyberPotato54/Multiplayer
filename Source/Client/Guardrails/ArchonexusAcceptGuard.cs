using System.Linq;
using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Guardrails
{
    /// <summary>
    /// ARCHON-MOVE (IDEO-2): the Accept button of an Archonexus quest that founds a new colony. Decompile 1.6.4871:
    /// MainTabWindow_Quests greys the button and shows the reason of QuestUtility.CanAcceptQuest(Quest) (:603-609), and a
    /// click on a refused quest shows the vanilla message and accepts nothing (AcceptQuestByInterface, :1362-1365). The
    /// quest that founds a colony holds a QuestPart_NewColony (QuestNode_Root_ArchonexusVictory_Cycle.PickNewColony). The
    /// colony move is not synced yet, so the accept is refused with the guard's tooltip; a reason that vanilla already gave
    /// stays. The simulation also asks CanAcceptQuest (QuestPart_Filter_CanAcceptQuest) and is not changed: the postfix
    /// returns first outside the interface. The cancel of the accept command is ArchonexusAcceptCancel; the two are one pair (ArchonexusPair).
    /// </summary>
    [HarmonyPatch(typeof(QuestUtility), nameof(QuestUtility.CanAcceptQuest))]
    static class ArchonexusAcceptGuard
    {
        public const string Id = "ARCHON-MOVE";

        static bool Prepare() => ArchonexusPair.Whole;

        static void Postfix(Quest quest, ref AcceptanceReport __result)
        {
            if (!Multiplayer.InInterface) return;
            if (UnsafeActions.Allowed || !__result.Accepted) return;
            if (!quest.PartsListForReading.Any(part => part is QuestPart_NewColony)) return;
            __result = new AcceptanceReport(UnsafeActionTable.TooltipOf(Id));
        }
    }
}
