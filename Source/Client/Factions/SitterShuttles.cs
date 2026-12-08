#nullable enable
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Multiplayer.Client.Factions;

/// <summary>
/// D7: loading into a quest shuttle. A shuttle of a quest can leave from the tick by itself (the wait job's
/// leaveImmediatelyWhenSatisfied, the ShipJob_WaitTime timeout, sendAwayIfAllDespawned), with no launch command to judge, so
/// what a sitter loads into it can be gone for good. A quest shuttle here is a transporter that has a CompShuttle which is
/// not the player's own shuttle (CompShuttle.IsPlayerShuttle, Odyssey): the player's shuttle leaves only by its launch, which
/// the launch rule judges, and transport pods likewise. A sitter's loading into one is refused: the loading session's accept,
/// the autoload toggle (registered with the flag) and the order to board (the job EnterTransporter). Each reads the command's
/// own arguments and synced state; with an empty sitter table each returns before reading anything.
/// </summary>
public static class SitterShuttles
{
    public static bool IsQuestShuttle(Thing? thing) => thing?.TryGetComp<CompShuttle>() is { IsPlayerShuttle: false };

    /// <summary>Whether the group being loaded holds a quest shuttle and the executing command is a sitter's.</summary>
    public static bool LoadingRefused(IEnumerable<CompTransporter>? transporters)
    {
        if (!SitterGuard.Active || transporters == null) return false;

        foreach (var transporter in transporters)
            if (IsQuestShuttle(transporter.parent))
                return SitterGuard.Refuses("Loading a quest shuttle");

        return false;
    }

    /// <summary>
    /// Whether the ordered job is a pawn entering a quest shuttle and the executing command is a sitter's. The arguments are
    /// those of Pawn_JobTracker.TryTakeOrderedJob: the job comes first. Pure: it is the <c>when</c> of the registration's
    /// RefusedForSitters, and SyncMethod.Handle asks <see cref="SitterGuard.Refuses"/> once after it says yes, so the refusal
    /// is logged and shown once. A non-sitter's order passes there, whatever this says.
    /// </summary>
    public static bool BoardingRefused(object[] args)
    {
        if (!SitterGuard.Active) return false;
        if (args.Length == 0 || args[0] is not Job job) return false;

        return job.def == JobDefOf.EnterTransporter && IsQuestShuttle(job.targetA.Thing);
    }
}
