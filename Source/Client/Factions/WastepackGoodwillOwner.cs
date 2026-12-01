using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

// BIO-4: toxic wastepacks that dissolve near another faction's settlement cost goodwill and can bring a retaliation.
// The game files each dissolution as a pending event (CompDissolutionEffect_Goodwill.pendingGoodwillEvents) and
// settles them in WorldUpdate with Faction.OfPlayer. The client calls WorldUpdate only in the world tick
// (AsyncWorldTimeComp.Tick, Determinism.UpdateWorldStateWhenTickingOnly), where a multifaction game runs under the
// spectator, so the goodwill loss and the retaliation were the spectator's.
// The patches below keep the dumping colony with each event (WastepackOwnerRule) and settle each colony's events under
// a push of that colony, so the goodwill loss, the message and the retaliation are that colony's. Every owner is read
// from synced state only: the map's routing owner, the holder chain, and the faction of the context the event was
// added in.
// Join points: the game does not save pendingGoodwillEvents (a static list without ExposeData, decompile
// RimWorld/CompDissolutionEffect_Goodwill.cs:36, no other file reads it), and the owners here are not saved either. An
// event waits from its map tick or command until the next world tick. A join point taken in between leaves the event
// and its owner on the clients that were already playing, and a joiner starts without it. That gap is the game's own and
// is older than these patches. MultiplayerGame.OnDestroy forgets the owners, so no owner outlives its game.
static class WastepackGoodwillOwner
{
    public struct OwnedEvent
    {
        public CompDissolutionEffect_Goodwill.GoodwillPollutionEvent ev;
        public Faction owner;
    }

    // The events that have a real player owner, in the order they were added. They leave the game's list when added
    // and return to it one colony at a time in SettleByOwner. Events without an owner stay in the game's list.
    public static readonly List<OwnedEvent> owned = new();

    // The holder of the pack that DoDissolutionEffectWorld is dissolving, read by AddWorldDissolutionEvent
    public static Faction holderHint;

    // Set while SettleByOwner calls WorldUpdate for one owner
    static bool settling;

    public static bool Settling => settling;

    public static bool Active => WorldTickOwnerContext.Active;

    public static void Clear()
    {
        owned.Clear();
        holderHint = null;
    }

    // The owner for an event added now: the first real one of the map owner, the holder and Faction.OfPlayer
    public static Faction OwnerOf(Faction mapOwner, Faction holder)
    {
        var context = Faction.OfPlayer;
        var real = new List<int>();
        foreach (var f in new[] { mapOwner, holder, context })
            if (PlayerFactions.IsReal(f))
                real.Add(f.loadID);

        var id = WastepackOwnerRule.Owner(mapOwner?.loadID, holder?.loadID, context?.loadID, real);
        if (id == mapOwner?.loadID) return mapOwner;
        if (id == holder?.loadID) return holder;
        if (id == context?.loadID) return context;
        return null;
    }

    // The first caravan or pawn of a real player faction that holds the thing, directly or through inventories. A
    // holder of another faction (a prisoner or a guest carrying the pack) is passed over, so a colony's caravan is
    // found above it.
    public static Faction HolderFaction(Thing thing)
    {
        var holder = thing?.ParentHolder;
        for (int depth = 0; holder != null && depth < 16; depth++, holder = holder.ParentHolder)
        {
            if (holder is Caravan caravan && PlayerFactions.IsReal(caravan.Faction)) return caravan.Faction;
            if (holder is Pawn pawn && PlayerFactions.IsReal(pawn.Faction)) return pawn.Faction;
        }

        return null;
    }

    // Moves the events the game added after countBefore into the owned list, when they have an owner
    public static void Keep(int countBefore, Faction owner)
    {
        var pending = CompDissolutionEffect_Goodwill.pendingGoodwillEvents;
        if (owner == null || pending.Count <= countBefore) return;

        for (int i = countBefore; i < pending.Count; i++)
            owned.Add(new OwnedEvent { ev = pending[i], owner = owner });
        pending.RemoveRange(countBefore, pending.Count - countBefore);
    }

    // Settles each owner's events under a push of the owner, in ascending faction id. The game's list holds only that
    // owner's events during its turn. Afterwards it holds the events without an owner again, which the caller's
    // original WorldUpdate settles last, under the spectator as before.
    public static void SettleByOwner()
    {
        var pending = CompDissolutionEffect_Goodwill.pendingGoodwillEvents;
        var unowned = new List<CompDissolutionEffect_Goodwill.GoodwillPollutionEvent>(pending);
        var events = new List<OwnedEvent>(owned);
        owned.Clear();

        var owners = new List<Faction>();
        foreach (var e in events)
            if (!owners.Contains(e.owner))
                owners.Add(e.owner);
        owners.Sort((a, b) => a.loadID.CompareTo(b.loadID));

        try
        {
            foreach (var owner in owners)
            {
                pending.Clear();
                foreach (var e in events)
                    if (e.owner == owner)
                        pending.Add(e.ev);

                var pushed = false;
                settling = true;
                try
                {
                    pushed = WorldTickOwnerContext.TryPush(owner);
                    CompDissolutionEffect_Goodwill.WorldUpdate();
                }
                catch (Exception e)
                {
                    // The world tick logs the game's own exceptions here too; the next colonies still settle
                    Log.Error($"Multiplayer: the wastepack goodwill of faction {owner.loadID} failed: {e}");
                }
                finally
                {
                    settling = false;
                    if (pushed) FactionExtensions.PopFaction();
                }
            }
        }
        finally
        {
            pending.Clear();
            pending.AddRange(unowned);
        }
    }
}

[HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.DoDissolutionEffectMap))]
static class WastepackGoodwillMapEvent
{
    static void Prefix(ref int __state) =>
        __state = WastepackGoodwillOwner.Active ? CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Count : -1;

    static void Postfix(CompDissolutionEffect_Goodwill __instance, int __state)
    {
        if (__state < 0 || CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Count <= __state) return;

        // The game adds the event only for a spawned pack on a map that is not a colony
        var mapOwner = MapRouting.OwnerOf(__instance.parent?.Map);
        WastepackGoodwillOwner.Keep(__state, WastepackGoodwillOwner.OwnerOf(mapOwner, null));
    }
}

[HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.DoDissolutionEffectWorld))]
static class WastepackGoodwillWorldHolder
{
    static void Prefix(CompDissolutionEffect_Goodwill __instance, ref Faction __state)
    {
        __state = WastepackGoodwillOwner.holderHint;
        if (WastepackGoodwillOwner.Active)
            WastepackGoodwillOwner.holderHint = WastepackGoodwillOwner.HolderFaction(__instance.parent);
    }

    static void Finalizer(Faction __state) => WastepackGoodwillOwner.holderHint = __state;
}

// Called by DoDissolutionEffectWorld (with the holder hint) and by PollutionInfo.MapRemoved (without one)
[HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.AddWorldDissolutionEvent))]
static class WastepackGoodwillWorldEvent
{
    static void Prefix(ref int __state) =>
        __state = WastepackGoodwillOwner.Active ? CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Count : -1;

    static void Postfix(int __state)
    {
        if (__state < 0 || CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Count <= __state) return;

        WastepackGoodwillOwner.Keep(__state, WastepackGoodwillOwner.OwnerOf(null, WastepackGoodwillOwner.holderHint));
    }
}

// Runs after Determinism.UpdateWorldStateWhenTickingOnly (default priority), which lets WorldUpdate run in the world
// tick only. Harmony skips the later prefixes once one returns false, so outside the world tick this prefix does not run
// and the owned events wait. Run first, it would settle them and the guard would then stop each owner's call. The call
// back into WorldUpdate for each owner passes the guard again and the original runs, since this prefix lets it through
// while settling.
[HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.WorldUpdate))]
[HarmonyPriority(Priority.Low)]
static class WastepackGoodwillWorldUpdate
{
    static bool Prefix()
    {
        if (!WastepackGoodwillOwner.Active || WastepackGoodwillOwner.Settling || WastepackGoodwillOwner.owned.Count == 0)
            return true;

        WastepackGoodwillOwner.SettleByOwner();
        return true;
    }
}

// The game picks the settlement that takes the loss among the settlements whose faction is not Faction.OfPlayer
// (decompile RimWorld/CompDissolutionEffect_Goodwill.cs:127 and :151). In single player that leaves out every player
// settlement. Under a colony's push it would leave out only that colony's, so another colony's settlement could take
// the loss: player factions have goodwill with each other in this fork (PlayerFactionsHaveGoodwill), the loss could
// turn two colonies hostile, and TriggerRetaliationEvent could then send a pollution raid of a player faction. While
// multifaction is active both picks also leave out every real player faction's settlement, so the nearest other
// settlement takes the loss. The loops, their order and the random pick stay the game's. Each comparison
// item.Faction != Faction.OfPlayer (get_OfPlayer, then beq to the loop's next step) becomes
// Skips(item.Faction, Faction.OfPlayer), then brtrue to the same step.
[HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.TryGetAffectedSettlement))]
static class WastepackGoodwillSkipsPlayerSettlements
{
    const int Comparisons = 2;

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var ofPlayer = AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer));

        var compares = new List<int>();
        var strangeOperands = 0;
        for (int i = 0; i + 1 < codes.Count; i++)
        {
            if (!codes[i].Calls(ofPlayer) || codes[i + 1].opcode != OpCodes.Beq && codes[i + 1].opcode != OpCodes.Beq_S)
                continue;

            if (i == 0 || PushesNoFaction(codes[i - 1]))
                strangeOperands++;
            else
                compares.Add(i);
        }

        if (strangeOperands > 0)
        {
            Log.Error("Multiplayer: WastepackGoodwillSkipsPlayerSettlements found a Faction.OfPlayer comparison in " +
                      "CompDissolutionEffect_Goodwill.TryGetAffectedSettlement whose other operand is not a Faction. " +
                      "The game changed. Wastepack goodwill can fall on another colony's settlement.");
            return codes;
        }

        if (compares.Count != Comparisons)
        {
            Log.Error("Multiplayer: WastepackGoodwillSkipsPlayerSettlements expects two Faction.OfPlayer comparisons in " +
                      $"CompDissolutionEffect_Goodwill.TryGetAffectedSettlement, found {compares.Count}. Wastepack " +
                      "goodwill can fall on another colony's settlement.");
            return codes;
        }

        var skips = AccessTools.Method(typeof(WastepackGoodwillSkipsPlayerSettlements), nameof(Skips));
        for (int k = compares.Count - 1; k >= 0; k--)
        {
            var at = compares[k];
            codes[at + 1].opcode = OpCodes.Brtrue; // same target, same labels
            codes.Insert(at + 1, new CodeInstruction(OpCodes.Call, skips));
        }

        return codes;
    }

    /// <summary>
    /// Whether the instruction provably pushes something that is not a Faction: a call or callvirt that returns a type
    /// unrelated to Faction, a field load of such a type, or a local load of such a type. Skips takes two Factions, so
    /// the transpiler would otherwise write invalid IL. An instruction whose type cannot be read here (ldloc.0, ldarg.1)
    /// passes, so the patch is refused only on proof.
    /// </summary>
    internal static bool PushesNoFaction(CodeInstruction pushed)
    {
        Type type = pushed.operand switch
        {
            MethodInfo method when pushed.opcode == OpCodes.Call || pushed.opcode == OpCodes.Callvirt => method.ReturnType,
            FieldInfo field when pushed.opcode == OpCodes.Ldfld || pushed.opcode == OpCodes.Ldsfld => field.FieldType,
            LocalBuilder local => local.LocalType,
            _ => null
        };

        return type != null && !typeof(Faction).IsAssignableFrom(type) && !type.IsAssignableFrom(typeof(Faction));
    }

    /// <summary>
    /// Whether the pick passes over a settlement of this faction: the game's own test, and while multifaction is active
    /// also any real player faction. It reads only synced state.
    /// </summary>
    public static bool Skips(Faction settlementFaction, Faction ofPlayer) =>
        settlementFaction == ofPlayer || WastepackGoodwillOwner.Active && PlayerFactions.IsReal(settlementFaction);
}
