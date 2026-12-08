#nullable enable
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The saved once-only record of the world (Stage 2): which colony was already offered which opening quest.
/// MultiplayerWorldComp.ExposeData saves it after the colony stamps, under the label "colonyOnce". A save without the node
/// loads an empty table.
/// </summary>
public class ColonyOnceComp
{
    public ColonyOnceTable Table = new();

    // The saved strings. The list holds values only while Expose runs.
    private List<string>? saved;

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit.
    // A list reads empty there, so only Saving writes the record and only LoadingVars reads it (QuestOwnerComp's shape).
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            saved = Table.ToSaved();

        Scribe_Collections.Look(ref saved, "colonyOnce", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Table = ColonyOnceTable.FromSaved(saved);

        saved = null;
    }
}

/// <summary>
/// The once-only offer of Royalty's opening quests to each colony (Stage 2). The vanilla comp
/// (<c>StorytellerComp_SingleOnceFixed</c>) fires in one exact world interval and records the firing in the world's one
/// story state, so in a multifaction game the first colony's turn used it up for all. For the World target of a
/// multifaction game and the defs of <see cref="ColonyOnceRule.Incidents"/> the prefix replaces the comp's whole answer
/// (the original never runs, so the vanilla path cannot also fire); every other call keeps the vanilla comp. Every fact
/// is the colony's own, read in its storyteller turn (the repeater pushes the colony): <c>Faction.OfPlayer</c>, its home
/// map's own clock, its colonists, the saved record and the quest owner record. No random number, no viewer state.
/// </summary>
public static class ColonyOnce
{
    private static ColonyOnceTable? TableOrNull() => Multiplayer.game?.worldComp?.colonyOnce?.Table;

    private static bool Multifaction => Multiplayer.game?.gameComp is { multifaction: true };

    private const int NoAge = -1;

    /// <summary>
    /// The prefix of <c>StorytellerComp_SingleOnceFixed.MakeIntervalIncidents</c>. Answers true (the vanilla comp runs)
    /// when the rule says NotMine; otherwise sets the result (nothing, or the one incident for this colony) and answers
    /// false. A quest of the incident's script that the colony already owns counts as fired and is recorded (the old
    /// save's backfill: a world that already gave the quest to a colony does not give it again).
    /// </summary>
    public static bool Intercept(StorytellerComp_SingleOnceFixed comp, IIncidentTarget target,
        ref IEnumerable<FiringIncident> __result)
    {
        var props = comp.props as StorytellerCompProperties_SingleOnceFixed;
        var incident = props?.incident;
        var table = TableOrNull();
        var colony = Faction.OfPlayer;
        var multifaction = Multiplayer.Client != null && Multifaction && table != null;

        // The cheap answer first: a call that is not the rule's reads no fact.
        var first = ColonyOnceRule.Decide(new ColonyOnceFacts
        {
            Multifaction = multifaction, TargetIsWorld = target is World, IncidentDefName = incident?.defName,
        });
        if (first == ColonyOnceDecision.NotMine || props == null || incident == null || table == null) return true;

        var real = PlayerFactions.IsReal(colony);
        var alreadyFired = real && table.Has(colony.loadID, incident.defName);
        if (real && !alreadyFired && OwnsQuestOf(incident, colony))
        {
            // The record is written only inside the world tick (the colonies' storyteller turns), where every PC runs the same
            // turn. The interface and the dev "future incidents" simulation also reach this method on one PC or on a simulated
            // state; they read the answer and never write it.
            if (AsyncWorldTimeComp.tickingWorld)
                table.Mark(colony.loadID, incident.defName);
            alreadyFired = true;
        }

        var home = real ? HomeMapOf(colony) : null;
        var age = home == null ? NoAge : home.AsyncTime()?.mapTicks ?? Find.TickManager.TicksGame;

        var colonists = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists;
        var decision = ColonyOnceRule.Decide(new ColonyOnceFacts
        {
            Multifaction = multifaction, TargetIsWorld = true, IncidentDefName = incident.defName,
            AlreadyFired = alreadyFired, HasUnheldHomeMap = home != null, AgeTicks = age,
            FireAfterDays = props.fireAfterDaysPassed, MinColonistCount = props.minColonistCount,
            FreeColonists = colonists.Count,
            TitleHolderPresent = TitleHolderPresent(colonists, props.skipIfColonistHasMinTitle),
            SkipOnExtremeBiome = props.skipIfOnExtremeBiome, HomeBiomeExtreme = home != null && home.Biome.isExtremeBiome,
        });

        if (decision == ColonyOnceDecision.NotMine) return true;

        __result = Enumerable.Empty<FiringIncident>();
        if (decision == ColonyOnceDecision.Fire && incident.TargetAllowed(target))
            __result = new[] { new FiringIncident(incident, comp, comp.GenerateParms(incident.category, target)) };

        return false;
    }

    // The colony's first map by id that is its home and not held by the server (a held map's clock is stopped).
    private static Map? HomeMapOf(Faction colony)
    {
        foreach (var map in Find.Maps.OrderBy(m => m.uniqueID))
            if (MapRouting.IsHomeOf(map, colony) && !HeldMaps.IsHeld(map))
                return map;

        return null;
    }

    // Whether a quest of the incident's script exists that the colony owns. Reads the owner record, as the quest gate does.
    private static bool OwnsQuestOf(IncidentDef incident, Faction colony)
    {
        if (incident.questScriptDef == null) return false;

        foreach (var q in Find.QuestManager.QuestsListForReading)
            if (q != null && q.root == incident.questScriptDef && QuestOwners.ColonyOf(q) == colony.loadID)
                return true;

        return false;
    }

    // The vanilla expression: a colonist with a royal title at or above the comp's minimum.
    private static bool TitleHolderPresent(List<Pawn> colonists, RoyalTitleDef? minTitle)
    {
        if (minTitle == null) return false;

        for (var i = 0; i < colonists.Count; i++)
        {
            var royalty = colonists[i].royalty;
            if (royalty != null && royalty.AllTitlesForReading.Any() && royalty.MainTitle().seniority >= minTitle.seniority)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The postfix of <c>StoryState.Notify_IncidentFired</c>: an incident of the list that the colony's turn really fired
    /// on the World (not a forced one, not one aimed at another target) is recorded for that colony.
    /// </summary>
    public static void NoteFired(StoryState storyState, FiringIncident fi)
    {
        if (Multiplayer.Client == null || !Multifaction) return;
        // Only a firing inside the world tick is a colony's turn. A dev "future incidents" run calls this for simulated
        // incidents (a synced global command), which must not mark a colony.
        if (!AsyncWorldTimeComp.tickingWorld) return;
        if (fi?.def == null || fi.parms == null || fi.parms.forced || fi.parms.target != storyState.Target) return;
        if (storyState.Target is not World) return;
        if (!ColonyOnceRule.Incidents.Contains(fi.def.defName)) return;
        if (!PlayerFactions.IsReal(Faction.OfPlayer)) return;

        var table = TableOrNull();
        if (table == null) return;

        table.Mark(Faction.OfPlayer.loadID, fi.def.defName);
    }

    /// <summary>
    /// The postfix of <c>Game.FinalizeInit</c>. Every PC loads the same save, so every PC drops the same entries: those of
    /// a faction that is not a real colony (a colony that was removed, or an id the spectator holds).
    /// </summary>
    public static void DropOrphans()
    {
        if (Multiplayer.Client == null || !Multifaction) return;

        var table = TableOrNull();
        if (table == null) return;

        table.DropWhere(id => !PlayerFactions.IsReal(Find.FactionManager.GetById(id)));
    }
}

[HarmonyPatch(typeof(Game), nameof(Game.FinalizeInit))]
static class DropOrphanColonyOnceOnLoad
{
    static void Postfix() => ColonyOnce.DropOrphans();
}

[HarmonyPatch(typeof(StorytellerComp_SingleOnceFixed), nameof(StorytellerComp_SingleOnceFixed.MakeIntervalIncidents))]
static class ColonyOnceIntervalPatch
{
    static bool Prefix(StorytellerComp_SingleOnceFixed __instance, IIncidentTarget target,
        ref IEnumerable<FiringIncident> __result) => ColonyOnce.Intercept(__instance, target, ref __result);
}

[HarmonyPatch(typeof(StoryState), nameof(StoryState.Notify_IncidentFired))]
static class ColonyOnceFiredPatch
{
    static void Postfix(StoryState __instance, FiringIncident fi) => ColonyOnce.NoteFired(__instance, fi);
}
