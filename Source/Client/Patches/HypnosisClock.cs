using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-9 (A3): GameComponent_Anomaly.Hypnotize (called from JobDriver_RevenantAttack and JobDriver_UnnaturalCorpseAttack, in
// the attacker's job tick, which is the victim's map tick) stamps hypnotisedPawns[pawn] = GenTicks.TicksGame + ticks, so the
// stamp is the clock of the victim's map. GameComponent_Anomaly.UpdateHypnotized judges it in the world tick with
// GenTicks.TicksGame > stamp, the world's clock. A victim on a map behind the world was released at the next world tick (the
// attack looped), one on a map ahead stayed hypnotised for the gap on top of the hour.
//
// The stamp is already on the right clock, so Hypnotize is not patched (the audit's world clock would shorten the hour whenever
// the world runs faster than the victim's map, which it does when another map is faster). The judge changes: this prefix
// replaces UpdateHypnotized in a game with async time and judges each entry on the clock of the map the pawn is on
// (HypnosisRule.Expired), in dictionary order as the game does. A pawn that is on no map is released at once. The game's
// scratch list toRemove is shared with two other methods, so the prefix keeps its own. A victim who is moved to another map in the middle of
// a hypnosis is judged on that map's clock for the rest of it (the stamp stays the clock of the map where the hypnosis began), so a move
// to a map with a different clock lengthens or shortens what is left by the gap between the two maps' clocks, once. A saved 0.1.2 stamp is a map clock too,
// so an old world needs no repair. Without async time or without a client the original runs, so those games are unchanged.
//
// Fail case: when UpdateHypnotized or hypnotisedPawns is missing, Prepare logs one error and the patch is not applied, which is
// 0.1.2's behavior. The stamp site is untouched either way, so nothing is left half done.
[HarmonyPatch]
static class HypnosisClock
{
    static readonly List<Pawn> released = new();

    static MethodBase TargetMethod() => AccessTools.Method(typeof(GameComponent_Anomaly), "UpdateHypnotized");

    // The method is called once from GameComponentTick, which is big, but Mono may inline a short callee; keep it out.
    static bool Prepare()
    {
        var target = TargetMethod();
        if (target == null || AccessTools.Field(typeof(GameComponent_Anomaly), "hypnotisedPawns") == null)
        {
            Log.Error("HypnosisClock: GameComponent_Anomaly has no UpdateHypnotized or no hypnotisedPawns. Was the game changed? The patch is off.");
            return false;
        }

        MpUtil.MarkNoInlining(target);
        return true;
    }

    static bool Prefix(GameComponent_Anomaly __instance)
    {
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { asyncTime: true }) return true;

        var hypnotised = __instance.hypnotisedPawns;
        try
        {
            foreach (var entry in hypnotised)
                if (HypnosisRule.Expired(entry.Value, VictimClock(entry.Key)))
                    released.Add(entry.Key);

            foreach (var pawn in released)
                hypnotised.Remove(pawn);
        }
        finally
        {
            // The list is static: an exception in the loop must not leave a pawn in it for the next world tick to release.
            released.Clear();
        }

        return false;
    }

    // The clock of the map the pawn is on (carried or in a container counts), null for no map or a map with no clock.
    static int? VictimClock(Pawn pawn)
    {
        var map = pawn.MapHeld;
        var comp = map == null ? null : map.AsyncTime();
        return comp == null ? null : comp.mapTicks;
    }
}
