using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// Two vanilla reads ask whether a Dialog_ConfigureIdeo window is open on this PC, and answer differently when it is:
// Ideo.RecacheColonistBelieverCount returns 0 without caching (decompile Ideo.cs:1501) and
// FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns returns without recalculating (FactionIdeosTracker.cs:135). That is
// interface state in the simulation: the colony's start and the daily repair (Ideo.Notify_GameStarted reaches the believer
// count through Ideo.ObligationsActive) and the game's own ticks would then differ between PCs.
//
// Dialog_ConfigureIdeo is opened in exactly one place, QuestPart_NewColony.cs:78 (the Archonexus colony move, which
// ARCHON-MOVE blocks unless allowUnsafeActions is on). It derives from Window and has no subclass. Dialog_ReformIdeo, the
// dialog that reforms an ideoligion, is another Window and is not the one these reads ask about, and the creation pages use
// Page_ConfigureIdeo, a Page; neither is involved. So the window can be open only after an Archonexus accept that the server
// allowed.
//
// In every multiplayer game both reads answer "closed", whatever window any PC has open, so both reads give the same result
// on every PC and vanilla's own ticks are covered as well. Single player keeps the game's answer. The patch is a
// transpiler on each method that replaces the one read. It counts the reads first: any other count logs one error, leaves
// the method as the game wrote it and the matching flag false. The two callers of Notify_GameStarted (the new colony's
// start and the daily repair) run only when both flags are true, so they are off together (0.1.2's behavior) rather than
// reading a window.
//
// RecacheColonistBelieverCountPatch (MultifactionPatches.cs) also transpiles Ideo.RecacheColonistBelieverCount, and swaps the
// call that lists the free colonists; the two patches touch different instructions and compose in either order. Harmony
// runs every transpiler of a method again on the original body whenever another patch lands on it, so each run counts
// afresh and sets its flag to what that run found.
internal static class IdeoDialogBlind
{
    /// <summary>True when the last transpiler run of Ideo.RecacheColonistBelieverCount replaced the read.</summary>
    internal static bool RecacheApplied;

    /// <summary>True when the last transpiler run of FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns replaced the read.</summary>
    internal static bool TrackerApplied;

    /// <summary>Both reads are replaced. The callers of NotifyGameStarted read it.</summary>
    internal static bool Applied => RecacheApplied && TrackerApplied;

    /// <summary>The replacement of the dialog read: closed in a multiplayer game, the game's answer in single player.</summary>
    internal static bool DialogOpen(WindowStack windows) => Multiplayer.Client == null && windows.IsOpen<Dialog_ConfigureIdeo>();

    /// <summary>Calls Ideo.Notify_GameStarted. Does nothing, and says so, when a read is not replaced.</summary>
    internal static bool NotifyGameStarted(Ideo ideo)
    {
        if (!Applied) return false;

        ideo.Notify_GameStarted();
        return true;
    }

    /// <summary>
    /// All or nothing: exactly one read is replaced, else the list comes back as it was and the flag of this method is false.
    /// forRecache picks the method and the flag: Ideo.RecacheColonistBelieverCount, else FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns.
    /// </summary>
    internal static IEnumerable<CodeInstruction> ReplaceDialogRead(IEnumerable<CodeInstruction> insts, bool forRecache)
    {
        var read = AccessTools.Method(typeof(WindowStack), nameof(WindowStack.IsOpen), null, new[] { typeof(Dialog_ConfigureIdeo) });
        var blind = AccessTools.Method(typeof(IdeoDialogBlind), nameof(DialogOpen));
        var original = new List<CodeInstruction>(insts);

        int found = 0;
        foreach (var inst in original)
            if (inst.Calls(read))
                found++;

        if (found != 1)
        {
            var method = forRecache ? "Ideo.RecacheColonistBelieverCount" : "FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns";
            Log.Error($"IdeoDialogBlind ({method}): expected 1 read of the ideo dialog, found {found}. " +
                      "Was the game changed? The patch changed nothing, and the ritual obligation repair and the new colony's start are off.");
            if (forRecache) RecacheApplied = false;
            else TrackerApplied = false;
            return original;
        }

        foreach (var inst in original)
        {
            if (!inst.Calls(read)) continue;
            inst.opcode = System.Reflection.Emit.OpCodes.Call;
            inst.operand = blind;
        }

        if (forRecache) RecacheApplied = true;
        else TrackerApplied = true;
        return original;
    }
}

[HarmonyPatch(typeof(Ideo), nameof(Ideo.RecacheColonistBelieverCount))]
static class IdeoRecacheDialogBlind
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) => IdeoDialogBlind.ReplaceDialogRead(insts, true);
}

[HarmonyPatch(typeof(FactionIdeosTracker), nameof(FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns))]
static class IdeoTrackerDialogBlind
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) => IdeoDialogBlind.ReplaceDialogRead(insts, false);
}
