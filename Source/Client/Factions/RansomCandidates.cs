using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions
{
    // RANSOM-1. IncidentWorker_RansomDemand.RandomKidnappedColonist leaves out every kidnapped pawn whose
    // ChoiceLetter_RansomDemand is in Find.LetterStack.LettersListForReading (decompile
    // RimWorld/IncidentWorker_RansomDemand.cs:64, the only read of the stack there; called from CanFireNowSub and
    // TryExecuteWorker). The letter stack is each PC's own: in a multifaction game the fork drops other factions' letters
    // from it (MultifactionPatches), and vanilla drops a timed-out letter in the frame update (Verse/LetterStack.cs via
    // LetterWithTimeout.CanShowInLetterStack). The candidates, and the storyteller's Rand draws after them, differed by PC.
    //
    // In a multifaction game the transpiler reads the open ransom letters of every colony's saved archive instead. W5
    // keeps an unanswered ransom letter in its archive on every PC (LetterAnswers.HeldOpen), including after it times
    // out, so the timeout is tested here too (IsOpen): vanilla lets a timed-out letter's pawn be demanded again. Without
    // a client and in a game without multifaction the stack's own list is returned, as vanilla reads it; there the
    // stack still differs by PC (the frame-timed timeout cull, a right-click dismiss), which this fix leaves as before.
    [HarmonyPatch(typeof(IncidentWorker_RansomDemand), nameof(IncidentWorker_RansomDemand.RandomKidnappedColonist))]
    static class RansomCandidates
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
        {
            var stackLetters = AccessTools.PropertyGetter(typeof(LetterStack), nameof(LetterStack.LettersListForReading));
            var replacement = AccessTools.Method(typeof(RansomCandidates), nameof(OpenRansomLetters));

            var patched = 0;

            foreach (var inst in insts)
            {
                // The LetterStack on the stack becomes OpenRansomLetters' argument
                if (inst.Calls(stackLetters))
                {
                    inst.opcode = OpCodes.Call;
                    inst.operand = replacement;
                    patched++;
                }

                yield return inst;
            }

            const int expectedPatches = 1;
            if (patched != expectedPatches)
                Log.Error($"Patching ransom candidates failed. Expected patches: {expectedPatches}, actual patches: {patched}.");
        }

        // The colonies' archives in faction id order (factionData is a SortedDictionary), so the list is the same on
        // every PC. A new list each call: the storyteller asks rarely, and the caller only reads it.
        internal static List<Letter> OpenRansomLetters(LetterStack stack)
        {
            if (!LetterAnswers.Applies) return stack.LettersListForReading;

            var open = new List<Letter>();
            var factionData = Multiplayer.game?.worldComp?.factionData;
            if (factionData == null) return open;

            foreach (var data in factionData.Values)
            {
                var archivables = data.history?.archive?.ArchivablesListForReading;
                if (archivables == null) continue;

                foreach (var item in archivables)
                    if (item is ChoiceLetter_RansomDemand letter && IsOpen(letter))
                        open.Add(letter);
            }

            return open;
        }

        // Vanilla's TimeoutPassed reads the running context's TicksGame. With async time a colony's maps keep their own
        // clocks, and the incident may run in the tick of another map of the colony than the one whose tick started the
        // letter's timeout (TryExecuteWorker, StartTimeout(60000) in that map's tick). The letter's own map clock is
        // read instead; it is synced state, and maps tick in the same order on every PC. A letter whose map is gone, or
        // has no clock, reads the running context's clock as vanilla does.
        internal static bool IsOpen(ChoiceLetter_RansomDemand letter)
        {
            if (!LetterAnswers.HeldOpen(letter)) return false;
            if (letter.disappearAtTick < 0) return true;

            var clock = letter.map?.AsyncTime()?.mapTicks ?? Find.TickManager.TicksGame;
            return clock < letter.disappearAtTick;
        }
    }
}
