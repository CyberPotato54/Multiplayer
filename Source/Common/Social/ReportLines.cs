using System;

namespace Multiplayer.Common.Social;

/// <summary>
/// The chat lines a colony's machines send to the server when something happens (see ColonyReports in the client), and
/// the mapping from an incident to a <see cref="ColonyReportKind"/>. The kind comes from the def names, never from a
/// translated label, so every machine of every language sends the same word. Pure.
/// </summary>
public static class ReportLines
{
    /// <summary>
    /// A raid def (its name starts with Raid) with the Siege strategy is a siege, any other raid is a raid;
    /// ManhunterPack, MechCluster and Infestation have their own words; any other big threat is other.
    /// </summary>
    public static ColonyReportKind KindOf(string? defName, string? strategyName)
    {
        if (defName == null) return ColonyReportKind.Other;
        if (defName.StartsWith("Raid", StringComparison.Ordinal))
            return string.Equals(strategyName, "Siege", StringComparison.Ordinal) ? ColonyReportKind.Siege : ColonyReportKind.Raid;
        switch (defName)
        {
            case "ManhunterPack": return ColonyReportKind.Manhunters;
            case "MechCluster": return ColonyReportKind.Mechs;
            case "Infestation": return ColonyReportKind.Infestation;
            default: return ColonyReportKind.Other;
        }
    }

    /// <summary>The line for a big threat: <c>/distress {kind} {mapTick}</c>.</summary>
    public static string Distress(ColonyReportKind kind, int mapTick) =>
        "/distress " + ColonyReportKinds.Word(ColonyReportKinds.IsThreat(kind) ? kind : ColonyReportKind.Other) + " " + mapTick;

    /// <summary>The line for a fallen colonist: <c>/report death {pawnId}</c>. The number is the dedupe key.</summary>
    public static string Death(int pawnId) => "/report death " + pawnId;
}
