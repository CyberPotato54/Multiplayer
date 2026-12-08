using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// IDEO-3: a funeral (RitualObligationTrigger_MemberDied) or corpse (MemberCorpseDestroyed) obligation is made from
// Pawn.Kill or a corpse's destruction, in a map's tick or a command, so the constructor's TicksGame is that map's clock;
// Precept_Ritual.Tick judges the nine days (StillValid) on the world clock. A map more than nine days behind the world
// lost the funeral at the next ideo tick, and a map ahead kept it longer. The stamp takes the world clock. The other
// constructors chain to this one; the parameterless one (the save reader) has no read. ClockStamps.WorldClock is the clock
// the judge reads: in the world tick that is the game's TicksGame (one more than the comp's worldTicks, which is counted
// after the tick), so a festival obligation is stamped as vanilla stamps it, and a stamp made in a map's tick is the
// world's value between ticks. Either way an obligation is valid for nine days of world time, on a map behind or ahead.
//
// Fail case: when the constructor does not hold exactly one read, the transpiler logs one error and changes nothing, and
// the stamp is the game's own, which is 0.1.2's behavior. No other patch depends on this one, so nothing is left half done.
[HarmonyPatch(typeof(RitualObligation), MethodType.Constructor,
    new[] { typeof(Precept_Ritual), typeof(TargetInfo), typeof(TargetInfo), typeof(TargetInfo) })]
static class RitualObligationClock
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts) =>
        ClockStamps.ReplaceTicksGame(insts, "RitualObligationClock (RitualObligation constructor)", 1);
}
