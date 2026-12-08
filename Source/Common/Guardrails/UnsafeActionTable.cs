using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// One action the client greys out in a multiplayer game because it is not safe there yet. Findings is the text the
/// tooltip names, GuideLine the title of the friends' guide line, PatchClasses the guard classes in Client/Guardrails.
/// CancelClasses are the client classes that cancel the action inside the simulation while the server forbids it (design
/// S section 4); one class may serve two entries.
/// </summary>
public sealed record UnsafeAction(string Id, string Findings, string GuideLine, IReadOnlyList<string> PatchClasses,
    IReadOnlyList<string> CancelClasses);

/// <summary>
/// The guardrails table (design 7). The server key allowUnsafeActions switches every guard off for tests.
/// </summary>
public static class UnsafeActionTable
{
    public const string TooltipFormat = "Not safe in multiplayer yet ({0}). The server owner can allow it for testing.";

    // Each entry names what the tooltip shows players and its friends' guide line. The finding ids stay here, out of the
    // tooltip: gravships are OD-1 to OD-8, void awakening is ANO-7. The release that fixes a finding deletes the entry, its
    // patch classes and the guide line (design 7.3).
    public static readonly IReadOnlyList<UnsafeAction> All = new[]
    {
        // Its cancels are C3 and C4 in Client/Persistent: RitualPatches.cs and RitualSession.cs.
        new UnsafeAction("GRAV-RITUAL", "gravships", "Gravships and orbit", new[] { "GravshipRitualGuard" },
            new[] { "CancelDialogBeginRitual", "RitualSession" }),
        new UnsafeAction("GRAV-PILOT", "gravships", "Gravships and orbit", new[] { "GravshipPilotGuard" },
            new[] { "OrderedJobCancel", "ChooseDestinationCancel", "LandingConfirmCancel" }),
        // Owner answer 2 (A233): stays until rig row R-MONO-END passes.
        new UnsafeAction("MONO-AWAKEN", "void awakening", "The void monolith",
            new[] { "MonoAwakenGizmoGuard", "MonoAwakenOptionGuard" },
            new[] { "OrderedJobCancel", "MonolithOrderActivationCancel", "MonolithActivateCancel" }),
        // The Archonexus quests that found a new colony (QuestPart_NewColony): the move runs from a dialog's callbacks on
        // the clicking PC only. Stays until a synced colony move exists.
        new UnsafeAction("ARCHON-MOVE", "the Archonexus colony move", "The Archonexus colony move",
            new[] { "ArchonexusAcceptGuard" }, new[] { "ArchonexusAcceptCancel" }),
        // Pods and shuttles to an orbit destination (a space site, an orbit map or a site in orbit): the space map that
        // arrival makes is not safe in multiplayer yet. Stays until the space map is.
        new UnsafeAction("ORBIT-TRAVEL", "orbit travel", "Gravships and orbit",
            new[] { "OrbitTravelGuard", "OrbitTravelSiteGuard", "OrbitTravelAttackGuard", "OrbitTravelMapGuard", "OrbitTravelShuttleMapGuard" },
            new[] { "OrbitTravelCancel" }),
    };

    /// <exception cref="KeyNotFoundException">No entry has this id.</exception>
    public static UnsafeAction Get(string id) =>
        All.FirstOrDefault(a => a.Id == id) ?? throw new KeyNotFoundException($"No unsafe action with the id {id}");

    public static string TooltipOf(string id) => string.Format(TooltipFormat, Get(id).Findings);

    /// <summary>
    /// The client's startup check of the cancel points. A cancel class is in place when one of its methods is an applied
    /// Harmony patch of the client (patchOwners), or when the client holds it as plain code that is no patch class
    /// (plainClasses: RitualSession, whose Start holds C4). Returns every other cancel class once, in table order.
    /// </summary>
    public static IReadOnlyList<string> CancelsNotInPlace(ICollection<string> patchOwners,
        ICollection<string> plainClasses) =>
        All.SelectMany(a => a.CancelClasses).Distinct()
            .Where(name => !patchOwners.Contains(name) && !plainClasses.Contains(name))
            .ToList();

    /// <summary>The one error the client logs for the cancels that are not in place, or null when every one is.</summary>
    public static string? CancelsNotInPlaceError(IReadOnlyList<string> missing) =>
        missing.Count == 0
            ? null
            : $"These unsafe action cancels did not get their Harmony patch: {string.Join(", ", missing)}. While " +
              "allowUnsafeActions is off, this game does not cancel those actions, and a forged order can desync the game.";
}
