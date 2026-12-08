#nullable enable
using Multiplayer.Common.Multifaction;
using RimWorld;

namespace Multiplayer.Client.Factions;

public static partial class ColonyDifficulty
{
    /// <summary>The saved mode, for the admin checkbox of the Factions window.</summary>
    public static ColonyDifficultyMode ModeNow() => Mode();

    /// <summary>
    /// What the colony difficulty window shows as the state of its Apply button: the same <see cref="ColonyDifficultyRule.Check"/>
    /// the command body runs, with its facts read from synced state (the saved table, the saved mode, the world clock) and the
    /// viewer's own colony as the issuer. An admin's window sends the admin command, which checks none of the rule, so it is
    /// allowed for any colony or the world default that has data. Display only: the command body decides again on every client.
    /// </summary>
    public static ChangeVerdict ViewerVerdict(Faction? target, bool admin)
    {
        var world = Multiplayer.WorldComp;
        if (admin)
        {
            var known = target != null && target.IsPlayer && world.factionData.ContainsKey(target.loadID);
            return known ? new ChangeVerdict(true, "") : new ChangeVerdict(false, ColonyDifficultyTexts.NotAColony);
        }

        // A sitter of the colony: the command refuses him, so the button says so first (saved table and local player, display only).
        if (SitterGuard.LocalIsSitterOf(target))
            return new ChangeVerdict(false, ColonyDifficultyTexts.SitterRefused);

        var real = PlayerFactions.IsReal(target);
        var viewerOwns = real && Multiplayer.RealPlayerFaction == target;
        var last = real ? world.colonyDifficulty.Table.Get(target!.loadID) : null;
        return ColonyDifficultyRule.Check(new ChangeFacts(real, viewerOwns, Mode(), last, Multiplayer.AsyncWorldTime.worldTicks));
    }
}

/// <summary>
/// The cancel of the host-only dial paths of 0.1.2 (the three Storyteller fields and Difficulty.CopyFrom). In a game with
/// colonies they would edit the executing faction's live difficulty in place, bypassing the rule, the normaliser and the
/// cooldown, so a command that still arrives (a modified host) is dropped on every client. The flag is saved world state.
/// </summary>
public static class HostOnlyDialGuard
{
    public static bool Refuses(object target, object value) => ColonyDifficulty.MultifactionOn();
}
