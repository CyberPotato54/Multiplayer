#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Held caravans (v0.1.3, item A). A colony is held for its caravans when it has a home map and every one is in the saved
/// hold record (HeldCaravanRule). A caravan, and transport pods or a shuttle in flight, of a held colony do not tick in the
/// world tick, and nor do their pawns and what the pawns carry. Everything is read from synced state at the tick: the home
/// maps by the parent's faction id, the hold from VisitLinkState.HeldMaps, which only map speed commands and the census
/// write. Nothing here draws a random number; the one saved fact is the bypass verdict, which is in the game comp.
/// </summary>
public static class HeldCaravans
{
    /// <summary>
    /// Whether the pawn tick hook is in place and not found bypassed, which is what makes a hold whole. A held caravan is skipped
    /// as an object, and its people only through the hook on the world pawn tick; with the object held and the people ticking,
    /// a caravan starves and bleeds with nobody to feed or tend it. So it is false until the transpiler placed exactly the
    /// expected one call, and while it is false nothing is held (no object, pawn or incident target) and no text promises a
    /// wait. The runtime check in the World.WorldTick finalizer records, in the game's saved state, that another mod took the
    /// world pawn tick over (MultiplayerGameComp.heldPawnTickBypassed), and the hold stays off for that game.
    /// The verdict is saved and synced, not a process static: a joiner loads it with the join point and a second game in the
    /// same process starts clean, so every client of one game agrees at every tick.
    /// </summary>
    public static bool PawnHoldActive => hookPlaced && !SavedBypassed;

    // Whether the transpiler placed the hook: a fact of this process's mods and game build, the same for every client with the
    // same mods. Written once, by PawnHookPlaced.
    private static bool hookPlaced;

    private static bool SavedBypassed => Multiplayer.game?.gameComp?.heldPawnTickBypassed ?? false;

    // The calls of TickUnlessHeld in this world tick; the finalizer's check reads it. Cleared with the set.
    private static int helperCalls;

    // The pawns of the held caravans and pods, valid only inside one world tick (see the World.WorldTick patch).
    internal static readonly HeldPawnSet<Pawn> heldPawns = new();

    // The held caravans and pods, found once per world tick by Rebuild; the WorldObject.DoTick prefix reads it, so the verdict
    // is asked once for each object. Valid only inside one world tick, like heldPawns.
    private static readonly HashSet<WorldObject> heldObjects = new();

    // Scratch for Rebuild, reused so a world tick allocates nothing when nothing is held.
    private static readonly List<Pawn> scratch = new();

    // Scratch for IsHeldFaction: the ids of one colony's home maps. Cleared on each call.
    private static readonly List<int> homeMapIds = new();

    /// <summary>Whether the colony is held for its caravans. False outside a multifaction async game and for any faction that is not a real player faction.</summary>
    public static bool IsHeldFaction(Faction? faction)
    {
        if (faction == null || Multiplayer.Client == null) return false;

        // Read through game?: Multiplayer.GameComp and WorldComp throw while game is null
        var game = Multiplayer.game;
        if (game?.gameComp is not { multifaction: true, asyncTime: true }) return false;
        if (!PawnHoldActive || !PlayerFactions.IsReal(faction)) return false;

        var held = HeldMapIds(game);
        if (held == null || held.Count == 0) return false;

        homeMapIds.Clear();
        foreach (var map in Find.Maps)
            if (MapRouting.IsHomeOf(map, faction))
                homeMapIds.Add(map.uniqueID);

        return HeldCaravanRule.Holds(PawnHoldActive, homeMapIds, held);
    }

    private static ISet<int>? HeldMapIds(MultiplayerGame game) => game.worldComp?.visitLinks?.State.HeldMaps;

    // True when no map is held (or this is not a multifaction async game): then nothing can be held and nothing is walked.
    private static bool NothingHeld()
    {
        if (!PawnHoldActive) return true;

        var game = Multiplayer.game;
        if (game?.gameComp is not { multifaction: true, asyncTime: true }) return true;

        var held = HeldMapIds(game);
        return held == null || held.Count == 0;
    }

    /// <summary>A caravan, or pods and shuttles in flight (when the rule's one switch for pods is on), of a held colony.</summary>
    public static bool IsHeld(WorldObject? o)
    {
        if (o is Caravan) return IsHeldFaction(o.Faction);
        if (o is TravellingTransporters) return HeldCaravanRule.HoldPodsInFlight && IsHeldFaction(o.Faction);
        return false;
    }

    /// <summary>
    /// What WorldPawns.WorldPawnsTick calls for each world pawn (see HeldCaravansWorldPawnsTick): the pawn's own tick, unless
    /// it is a member of a held caravan or pods. The only place that reads the set for a pawn.
    /// </summary>
    public static void TickUnlessHeld(Pawn pawn)
    {
        helperCalls++;
        if (heldPawns.Skips(AsyncWorldTimeComp.tickingWorld, pawn)) return;

        pawn.DoTick();
    }

    /// <summary>Whether the object was found held by this world tick's Rebuild. The one read of that verdict outside Rebuild.</summary>
    internal static bool IsHeldThisTick(WorldObject o) => heldObjects.Count > 0 && heldObjects.Contains(o);

    internal static void Rebuild()
    {
        Clear();
        if (Multiplayer.Client == null || NothingHeld()) return;

        try
        {
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (IsHeld(caravan))
                {
                    heldObjects.Add(caravan);
                    scratch.AddRange(caravan.PawnsListForReading);
                }

            foreach (var pods in Find.WorldObjects.TravellingTransporters)
                if (IsHeld(pods))
                {
                    heldObjects.Add(pods);
                    scratch.AddRange(pods.Pawns);
                }

            heldPawns.Rebuild(scratch);
            scratch.Clear();
        }
        catch (Exception e)
        {
            // An empty set is the game's own behaviour: nothing is held this tick.
            Clear();
            Log.Error($"Held caravans could not read the world objects: {e}");
        }
    }

    /// <summary>Set by the transpiler once, when it knows whether it placed the hook.</summary>
    internal static void PawnHookPlaced(bool patched) => hookPlaced = patched;

    /// <summary>
    /// The end of a world tick (the World.WorldTick finalizer): checks that the world pawn tick ran through the hook, then
    /// clears the set. Vanilla calls the hook once for every living world pawn, held or not, and a held caravan's members are
    /// world pawns, so with held pawns a count of zero means the call was removed or the method skipped by another mod.
    /// Everything read is synced game state, so every client turns the hold off at the same tick, and a joiner loads the verdict. A world
    /// tick that threw is not judged: the method may not have been reached.
    /// </summary>
    internal static void EndWorldTick(Exception? exception)
    {
        var bypassed = exception == null && PawnHoldActive &&
                       HeldCaravanRule.PawnTickBypassed(heldPawns.Count, helperCalls);
        Clear();
        if (!bypassed) return;

        // Synced state, written at the same world tick on every client, and saved with the game
        if (Multiplayer.game?.gameComp is { } comp)
            comp.heldPawnTickBypassed = true;
        Log.Error("Held caravans: the world pawn tick did not run through this mod's hook, probably because another mod " +
                  "replaced WorldPawns.WorldPawnsTick. Held caravans are off for the rest of this game.");
    }

    internal static void Clear()
    {
        helperCalls = 0;
        heldPawns.Clear();
        heldObjects.Clear();
        scratch.Clear();
    }
}

// The set is built once per world tick and cleared in a finalizer, so a tick that throws cannot leave it behind. The
// World.WorldTick caller (TickManager.DoSingleTick) catches and logs a throw, and the finalizer has run by then.
[HarmonyPatch(typeof(World), nameof(World.WorldTick))]
static class HeldCaravansWorldTick
{
    static void Prefix() => HeldCaravans.Rebuild();

    static void Finalizer(Exception? __exception) => HeldCaravans.EndWorldTick(__exception);
}

// A held caravan, and held pods and shuttles in flight, do not tick: no path, no food, no arrival. tickDelta does not
// advance either, so the interval ticks resume without a lost or a doubled step. The type test comes first, so the
// other world objects pay a type test only.
[HarmonyPatch(typeof(WorldObject), nameof(WorldObject.DoTick))]
static class HeldCaravansWorldObjectTick
{
    [HarmonyPriority(MpPriority.MpFirst + 1)]
    static bool Prefix(WorldObject __instance)
    {
        if (Multiplayer.Client == null) return true;
        return !HeldCaravans.IsHeldThisTick(__instance);
    }
}

// The pawn ticks of a held member. WorldPawns.WorldPawnsTick is the one caller that ticks a world pawn (a caravan member, or
// a pawn in pods in flight): it calls Thing.DoTick on each, which runs Tick, the interval tick and everything the pawn
// carries (inventory, apparel, equipment, so the rot of the cargo too). The one call is swapped for
// HeldCaravans.TickUnlessHeld, so no patch sits on a method that runs for every thing on every map. If a game update
// changes the number of such calls, one error is logged, the method is left as the game wrote it and no caravan is held.
[HarmonyPatch(typeof(WorldPawns), nameof(WorldPawns.WorldPawnsTick))]
static class HeldCaravansWorldPawnsTick
{
    internal const int ExpectedCalls = 1;

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var target = AccessTools.Method(typeof(Thing), nameof(Thing.DoTick));
        var helper = AccessTools.Method(typeof(HeldCaravans), nameof(HeldCaravans.TickUnlessHeld));

        var result = CallReplacement.Replace(insts, i => i.Calls(target),
            i =>
            {
                // in place, so the labels and blocks of the original call stay
                i.opcode = OpCodes.Call;
                i.operand = helper;
                return i;
            }, ExpectedCalls, out var found);

        // All or nothing: the flag turns every hold off when the hook is not in place, so a caravan is never held as an
        // object while its people keep ticking. Another mod that replaces the whole method (a prefix that returns false)
        // leaves the count at one; the check in EndWorldTick catches that at run time.
        HeldCaravans.PawnHookPlaced(found == ExpectedCalls);
        if (found != ExpectedCalls)
            Log.Error($"Held caravans: found {found} calls of Thing.DoTick in WorldPawns.WorldPawnsTick, expected {ExpectedCalls}. " +
                      "Was the game changed? Held caravans are off for this session.");

        return result;
    }
}
