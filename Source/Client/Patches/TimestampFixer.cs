using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace Multiplayer.Client.Patches;

public static class TimestampFixer
{
    delegate ref int FieldGetter<in T>(T obj) where T : IExposable;

    // firstStamp is the lowest value that is a real stamp; a field below it holds "never set" and is left alone
    private record StampField(FieldGetter<IExposable> Getter, int FirstStamp);

    private static Dictionary<Type, List<StampField>> timestampFields = new();

    private static void Add<T>(FieldGetter<T> t, int firstStamp = int.MinValue) where T : IExposable
    {
        AddFor(typeof(T), obj => ref t((T)obj), firstStamp);
    }

    private static void AddFor(Type type, FieldGetter<IExposable> getter, int firstStamp)
    {
        timestampFields.GetOrAddNew(type).Add(new StampField(getter, firstStamp));
    }

    static TimestampFixer()
    {
        Add((Pawn_MindState mind) => ref mind.canSleepTick);
        Add((Pawn_MindState mind) => ref mind.canLovinTick);
        Add((Pawn_GuestTracker guest) => ref guest.ticksWhenAllowedToEscapeAgain);
        Add((Pawn_GuestTracker guest) => ref guest.lastPrisonBreakTicks);
        Add((Pawn_SkillTracker skills) => ref skills.lastXpSinceMidnightResetTimestamp,
            TimestampShift.SkillResetFirstStamp);

        // The lookup is by exact type, so each concrete ability class (Psycast among them) is registered itself. The
        // cooldown end and the last cast are ticks on the clock of the map the ability was used on and move with the
        // pawn's clock like the fields above; the cooldown therefore keeps its remaining ticks and does not run on
        // another map's clock. lastCastTick is -99999 until the first cast, so a stamp from 0 on is a real one.
        foreach (var type in TypeCache.AllSubclassesNonAbstractOrdered(typeof(Ability)).Append(typeof(Ability)))
        {
            AddFor(type, obj => ref ((Ability)obj).cooldownEndTick, TimestampShift.CooldownFirstStamp);
            AddFor(type, obj => ref ((Ability)obj).lastCastTick, TimestampShift.LastCastFirstStamp);
        }
    }

    public static int? currentOffset;

    public static void FixPawn(Pawn p, Map oldMap, Map newMap)
    {
        // A destroyed pawn is skipped on purpose: the method reads the pawn's data by saving it, and the game warns
        // when a save touches a destroyed thing. Every kill on a map passes through here, so that was one warning per
        // dead squirrel.
        //
        // The fields shifted are the mind stamps (canSleepTick, canLovinTick), the guest stamps
        // (ticksWhenAllowedToEscapeAgain, lastPrisonBreakTicks), the ability stamps (cooldownEndTick and lastCastTick,
        // role abilities included) and the skill stamp (lastXpSinceMidnightResetTimestamp).
        //
        // A pawn that is resurrected after dying on a map gets only the world-to-map leg: the death leg was skipped
        // here, so its stamps still hold the clock of the map it died on (backlog item, ledger A109 and A118).
        if (p.Destroyed)
            return;

        var oldTime = oldMap?.AsyncTime().mapTicks ?? Multiplayer.AsyncWorldTime.worldTicks;
        var newTime = newMap?.AsyncTime().mapTicks ?? Multiplayer.AsyncWorldTime.worldTicks;
        currentOffset = StampRebaseRule.Offset(oldTime, newTime);

        MpLog.Debug($"Fixing pawn timestamps for {p} moving from {oldMap?.ToString() ?? "World"}:{oldTime} to {newMap?.ToString() ?? "World"}:{newTime}");

        try
        {
            // Auxiliary save which is used to visit the pawn's data
            Scribe.saver.DebugOutputFor(p);

            // The abilities of an Ideology role belong to the role precept, which the pawn saves by reference, so the
            // visit above never reaches them. They are not saved under the pawn, so this shifts each one once.
            if (ModsConfig.IdeologyActive)
            {
                var roleAbilities = p.Ideo?.GetRole(p)?.AbilitiesFor(p);
                if (roleAbilities != null)
                    foreach (var ability in roleAbilities)
                        ProcessExposable(ability);
            }
        }
        finally
        {
            currentOffset = null;
        }
    }

    public static void ProcessExposable(IExposable exposable)
    {
        if (timestampFields.TryGetValue(exposable.GetType(), out var fieldGetters))
            foreach (var field in fieldGetters)
            {
                ref var stamp = ref field.Getter(exposable);
                stamp = TimestampShift.Apply(stamp, currentOffset!.Value, field.FirstStamp);
            }
    }
}

[HarmonyPatch(typeof(DebugLoadIDsSavingErrorsChecker), nameof(DebugLoadIDsSavingErrorsChecker.RegisterDeepSaved))]
static class RegisterDeepSaved_ProcessExposable
{
    static void Prefix(object obj)
    {
        if (TimestampFixer.currentOffset != null && obj is IExposable exposable)
            TimestampFixer.ProcessExposable(exposable);
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
static class PawnDespawn_RememberMap
{
    static void Prefix(Pawn __instance)
    {
        if (Multiplayer.Client == null) return;
        __instance.GetComp<MultiplayerPawnComp>().lastMap = __instance.Map.uniqueID;
    }
}

[HarmonyPatch(typeof(WorldPawns), nameof(WorldPawns.RemovePawn))]
static class WorldPawnsRemovePawn_RememberTick
{
    static void Prefix(Pawn p)
    {
        if (Multiplayer.Client == null) return;
        p.GetComp<MultiplayerPawnComp>().worldPawnRemoveTick = Multiplayer.AsyncWorldTime.worldTicks;
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
static class PawnSpawn_FixTimestamp
{
    static void Postfix(Pawn __instance, bool respawningAfterLoad)
    {
        if (Multiplayer.Client == null) return;
        // A respawn after load is the game restoring a spawned pawn: nothing moved, and the flags it holds are cleared
        // by the spawn that made it spawned.
        if (respawningAfterLoad) return;
        if (__instance.Map == null) return;

        var comp = __instance.GetComp<MultiplayerPawnComp>();
        // The old map is looked up in Find.Maps: map ids are never reused, so a missing one is gone for good.
        var oldMap = comp.lastMap == -1 ? null : Find.Maps.FirstOrDefault(m => m.uniqueID == comp.lastMap);

        switch (StampRebaseRule.Decide(respawningAfterLoad, comp.worldPawnRemoveTick != -1, comp.lastMap,
                    __instance.Map.uniqueID, oldMap != null))
        {
            case StampLeg.FromWorld:
                TimestampFixer.FixPawn(__instance, null, __instance.Map);
                break;
            case StampLeg.FromMap:
                TimestampFixer.FixPawn(__instance, oldMap, __instance.Map);
                break;
        }

        // Cleared on every spawn that is not a load, so a flag never outlives the move it belongs to.
        comp.lastMap = -1;
        comp.worldPawnRemoveTick = -1;
    }
}

[HarmonyPatch(typeof(WorldPawns), nameof(WorldPawns.AddPawn))]
static class WorldPawnsAddPawn_FixTimestamp
{
    static void Prefix(Pawn p)
    {
        if (Multiplayer.Client == null) return;

        var comp = p.GetComp<MultiplayerPawnComp>();
        if (comp.lastMap == -1) return;

        // A map that is gone leaves the stamps as they are: its clock is unknown.
        var oldMap = Find.Maps.FirstOrDefault(m => m.uniqueID == comp.lastMap);
        if (oldMap != null)
            TimestampFixer.FixPawn(p, oldMap, null);
        comp.lastMap = -1;
    }
}
