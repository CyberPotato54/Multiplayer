using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

/// <summary>
/// The transpiler step that gives a reader of the quest manager's list the colony's own quests (v0.1.3 DLC clocks, BIO-1 and BIO-2):
/// each call of QuestManager.QuestsListForReading becomes ColonyContext.QuestsOfColony(QuestManager), same stack shape. All or nothing: for
/// any other count than expected, one error names the patch and the instructions come back as they were, so the reader keeps the game's
/// shared view. A caller that wants to see the list it hands out passes its own static method of the same shape (QuestManager in, List of
/// Quest out) as <paramref name="replacement"/>.
/// </summary>
internal static class ColonyQuestView
{
    internal static IEnumerable<CodeInstruction> ReplaceQuestsList(IEnumerable<CodeInstruction> insts, string patchName, int expected,
        MethodInfo replacement = null)
    {
        var getter = AccessTools.PropertyGetter(typeof(QuestManager), nameof(QuestManager.QuestsListForReading));
        var view = replacement ?? AccessTools.Method(typeof(ColonyContext), nameof(ColonyContext.QuestsOfColony));

        var result = CallReplacement.Replace(insts, i => i.Calls(getter),
            i =>
            {
                // in place, so the labels and blocks of the original call stay
                i.opcode = OpCodes.Call;
                i.operand = view;
                return i;
            }, expected, out var found);

        if (found != expected)
            Log.Error($"{patchName}: expected {expected} QuestsListForReading reads, found {found}. Was the game changed? The patch changed nothing.");
        return result;
    }
}
