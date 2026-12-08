using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-10 (P1): the psychic ritual cooldown is a colony's, on the world clock. GameComponent_PsychicRitualManager holds one
// dictionary ritualCooldowns for the whole game, stamped with the clock in force when the ritual starts (the fork's
// PsychicRitualSession.Start, a synced method that runs in the ritual spot's map context, calls RegisterCooldown), judged by
// CanInvoke on whatever clock the gizmo is drawn under and swept by GameComponentTick on the world clock. One colony's cast blocked
// every other colony, and the length of the wait depended on which clock read it.
//
// Now a cooldown is a row of the colony stamp table, key "psychic:<defName>", value the world-clock tick the ritual can be cast
// again. Registered and cleared for the acting colony (ColonyContext.Actor(): the map's owner in the session's command or in the
// lord's tick, null in the interface), read for the colony of the ritual spot's map (ColonyContext.OfMap), swept in the world tick,
// where the "can be cast again" message is raised under the colony that owns the row, so its archive holds it. The game's own
// dictionary stays in the save, is never written by a client game (the vanilla bodies only read it, so they see it empty), and is
// emptied by the old world step (PsychicCooldownRepair).
//
// Fail cases. All five targets must exist or none of the patches applies (one error from Prepare): a table that is written and not
// read, or read and not swept, would be a worse state than the game's own. With no client, or no colony to act for (a map nobody
// owns in the spectator's tick), RegisterCooldown and ClearCooldown run the original, and CanInvoke keeps the original's answer, so
// the game's own dictionary is used as it was in 0.1.2.
internal static class PsychicCooldownColony
{
    private static bool reported;

    private static readonly string[] Names =
        ["RegisterCooldown", "ClearCooldown", "ClearAllCooldowns", "CanInvoke", "GameComponentTick"];

    // All five targets exist, so the five patches apply (Prepare). The load repair asks it: while it is false the game's readers use the game's
    // dictionary, so the repair must leave it.
    internal static bool TargetsPresent => Names.All(name => Target(name) != null);

    internal static MethodBase Target(string name) => AccessTools.Method(typeof(GameComponent_PsychicRitualManager), name);

    // One error for the whole set when a name is missing; each present target is kept out of inlining (RegisterCooldown and
    // ClearCooldown are short).
    internal static bool Prepare()
    {
        foreach (var name in Names)
        {
            if (Target(name) != null) continue;

            if (!reported)
                Log.Error($"PsychicCooldownColony: GameComponent_PsychicRitualManager has no {name}. Was the game changed? " +
                          "The five patches are off, so the cooldown stays the game's.");
            reported = true;
            return false;
        }

        foreach (var name in Names)
            MpUtil.MarkNoInlining(Target(name));
        return true;
    }

    internal static string Key(PsychicRitualDef def) => ColonyStampKeys.Psychic(def.defName);

    // True when the cooldown went into the acting colony's row.
    internal static bool Register(PsychicRitualDef def)
    {
        if (Multiplayer.Client == null) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Actor();
        if (table == null || colony == null) return false;

        table.Set(colony.loadID, Key(def), PsychicCooldownRule.Available(ClockStamps.WorldClock(), def.cooldownHours));
        return true;
    }

    // True when the acting colony's row was cleared (or had none).
    internal static bool Clear(PsychicRitualDef def)
    {
        if (Multiplayer.Client == null) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Actor();
        if (table == null || colony == null) return false;

        table.Remove(colony.loadID, Key(def));
        return true;
    }

    // The dev reset means "all". ClearAllCooldowns is a synced debug method: its sync prefix skips the original in the interface and
    // the command runs it later, so the postfix runs twice and must act only in the command.
    internal static void ClearAll()
    {
        if (Multiplayer.Client == null || Multiplayer.InInterface) return;

        ColonyStamps.Table?.RemoveWhereKey(PsychicCooldownRule.IsCooldownKey);
    }

    // The reason a ritual cannot be cast now in the colony of the map, or null. The colony of the map is its routing owner; a map nobody
    // owns falls back to the context's colony.
    internal static string CooldownReason(PsychicRitualDef def, Map map)
    {
        if (Multiplayer.Client == null) return null;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.OfMap(map) ?? ColonyContext.Current();
        if (table == null || colony == null) return null;

        var available = table.Get(colony.loadID, Key(def));
        if (available == null) return null;

        var now = ClockStamps.WorldClock();
        if (PsychicCooldownRule.Remaining(now, available.Value) == 0) return null;

        return "PsychicRitualOnCooldown".Translate(PsychicCooldownRule.Remaining(now, available.Value).ToStringTicksToPeriod()).Resolve();
    }

    // The world tick's sweep: each due cooldown is removed and its message raised under the colony that owned it.
    internal static void Sweep()
    {
        if (Multiplayer.Client == null || !AsyncWorldTimeComp.tickingWorld || !ModsConfig.AnomalyActive) return;

        var table = ColonyStamps.Table;
        if (table == null || table.Count == 0) return;

        foreach (var (colony, defName) in PsychicCooldownRule.Sweep(table, ClockStamps.WorldClock()))
        {
            var def = DefDatabase<PsychicRitualDef>.GetNamedSilentFail(defName);
            if (def == null) continue;

            var faction = Find.FactionManager.GetById(colony);
            var pushed = WorldTickOwnerContext.Active && WorldTickOwnerContext.TryPush(faction);
            try
            {
                if (def.researchPrerequisite != null && def.researchPrerequisite.IsFinished)
                    Messages.Message("PsychicRitualCanBeCastAgain".Translate(def.label), MessageTypeDefOf.PositiveEvent);
            }
            finally
            {
                if (pushed) FactionExtensions.PopFaction();
            }
        }
    }
}

[HarmonyPatch]
static class PsychicRegisterCooldownColony
{
    static MethodBase TargetMethod() => PsychicCooldownColony.Target("RegisterCooldown");

    static bool Prepare() => PsychicCooldownColony.Prepare();

    static bool Prefix(PsychicRitualDef psychicRitualDef) => !PsychicCooldownColony.Register(psychicRitualDef);
}

[HarmonyPatch]
static class PsychicClearCooldownColony
{
    static MethodBase TargetMethod() => PsychicCooldownColony.Target("ClearCooldown");

    static bool Prepare() => PsychicCooldownColony.Prepare();

    static bool Prefix(PsychicRitualDef psychicRitualDef) => !PsychicCooldownColony.Clear(psychicRitualDef);
}

[HarmonyPatch]
static class PsychicClearAllCooldownsColony
{
    static MethodBase TargetMethod() => PsychicCooldownColony.Target("ClearAllCooldowns");

    static bool Prepare() => PsychicCooldownColony.Prepare();

    static void Postfix() => PsychicCooldownColony.ClearAll();
}

[HarmonyPatch]
static class PsychicCanInvokeColony
{
    static MethodBase TargetMethod() => PsychicCooldownColony.Target("CanInvoke");

    static bool Prepare() => PsychicCooldownColony.Prepare();

    // The original answers the pocket map and layer reasons; the cooldown is added only when it accepted.
    static void Postfix(PsychicRitualDef psychicRitualDef, Map map, ref AcceptanceReport __result)
    {
        if (!__result.Accepted) return;

        var reason = PsychicCooldownColony.CooldownReason(psychicRitualDef, map);
        if (reason != null) __result = new AcceptanceReport(reason);
    }
}

[HarmonyPatch]
static class PsychicCooldownSweepColony
{
    static MethodBase TargetMethod() => PsychicCooldownColony.Target("GameComponentTick");

    static bool Prepare() => PsychicCooldownColony.Prepare();

    static void Postfix() => PsychicCooldownColony.Sweep();
}
