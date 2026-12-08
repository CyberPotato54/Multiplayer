using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// BIO-1 (B2): a boss on its way blocks only the colony that called it. CallBossgroupUtility.GetPendingBossgroup scans the one quest manager
// for an ongoing boss quest whose bosses have not arrived and the summon (BossgroupWorker.CanResolve and the gizmo) is then refused with
// "BossgroupIncoming", so any colony's boss quest blocked every colony until its bosses spawned (up to two days).
//
// The one read of QuestManager.QuestsListForReading becomes ColonyContext.QuestsOfColony: in a multifaction game the colony's own quests
// (QuestOwners.ColonyOf; the boss quest is stamped with the context colony at generation, in the job tick or the command), in any other game
// the manager's own list. A quest nobody owns counts for no colony. The IL of game 1.6.4871 holds exactly that one read.
//
// Fail case: any other count logs one error naming the patch and changes nothing, so the scan stays the game's shared one. A missing
// target logs one error in Prepare and the patch is not applied. The method is static and short; it is kept out of inlining.
[HarmonyPatch]
static class BossgroupPending
{
    const string Name = "BossgroupPending (CallBossgroupUtility.GetPendingBossgroup)";

    static MethodBase TargetMethod() => AccessTools.Method(typeof(CallBossgroupUtility), "GetPendingBossgroup");

    static bool Prepare()
    {
        var target = TargetMethod();
        if (target == null)
        {
            Log.Error($"{Name}: the game method was not found. Was the game changed? The patch is not applied.");
            return false;
        }

        MpUtil.MarkNoInlining(target);
        return true;
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ColonyQuestView.ReplaceQuestsList(insts, Name, 1);
}
