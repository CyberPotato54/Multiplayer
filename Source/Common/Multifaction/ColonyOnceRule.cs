using System;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>What the once-only rule says about one storyteller comp call for one colony.</summary>
public enum ColonyOnceDecision
{
    /// <summary>The rule does not handle this call: the vanilla comp runs.</summary>
    NotMine,

    /// <summary>The colony was already offered the incident: nothing fires.</summary>
    Done,

    /// <summary>A condition is not met yet: nothing fires now, the next interval asks again.</summary>
    Wait,

    /// <summary>Offer the incident to the colony now.</summary>
    Fire,
}

/// <summary>
/// The facts of one comp call for one colony, by name, so two facts of the same type cannot be swapped in a call.
/// </summary>
public readonly record struct ColonyOnceFacts
{
    public bool Multifaction { get; init; }
    public bool TargetIsWorld { get; init; }
    public string? IncidentDefName { get; init; }
    public bool AlreadyFired { get; init; }
    public bool HasUnheldHomeMap { get; init; }
    public int AgeTicks { get; init; }
    public int FireAfterDays { get; init; }
    public int MinColonistCount { get; init; }
    public int FreeColonists { get; init; }
    public bool TitleHolderPresent { get; init; }
    public bool SkipOnExtremeBiome { get; init; }
    public bool HomeBiomeExtreme { get; init; }
}

/// <summary>
/// The once-only rule for Royalty's two opening quests (Stage 2). The vanilla comp fires them in the exact storyteller
/// interval of one world-wide day count, and records the firing in the one world story state, so in a multifaction game
/// the first colony's firing hides the quest from every other colony and a colony founded later or on a later clock
/// never reaches the exact interval. The rule replaces that for the allow list: each colony is offered the incident
/// once, at the first interval at or after its own home map's day, with the conditions read for that colony.
/// </summary>
public static class ColonyOnceRule
{
    private const int TicksPerDay = 60000;

    /// <summary>The incident defs this rule handles, exactly.</summary>
    public static readonly string[] Incidents = { "GiveQuest_Intro_Wimp", "GiveQuest_Intro_Deserter" };

    public static ColonyOnceDecision Decide(ColonyOnceFacts f) =>
        Decide(f.Multifaction, f.TargetIsWorld, f.IncidentDefName, f.AlreadyFired, f.HasUnheldHomeMap, f.AgeTicks,
            f.FireAfterDays, f.MinColonistCount, f.FreeColonists, f.TitleHolderPresent, f.SkipOnExtremeBiome,
            f.HomeBiomeExtreme);

    public static ColonyOnceDecision Decide(bool multifaction, bool targetIsWorld, string? incidentDefName,
        bool alreadyFired, bool hasUnheldHomeMap, int ageTicks, int fireAfterDays, int minColonistCount,
        int freeColonists, bool titleHolderPresent, bool skipOnExtremeBiome, bool homeBiomeExtreme)
    {
        if (!multifaction || !targetIsWorld || incidentDefName == null || !Incidents.Contains(incidentDefName))
            return ColonyOnceDecision.NotMine;

        if (alreadyFired) return ColonyOnceDecision.Done;
        if (!hasUnheldHomeMap) return ColonyOnceDecision.Wait;
        if (ageTicks < (long)fireAfterDays * TicksPerDay) return ColonyOnceDecision.Wait;
        if (minColonistCount > 0 && freeColonists < minColonistCount) return ColonyOnceDecision.Wait;
        if (titleHolderPresent) return ColonyOnceDecision.Wait;
        if (skipOnExtremeBiome && homeBiomeExtreme) return ColonyOnceDecision.Wait;

        return ColonyOnceDecision.Fire;
    }
}
