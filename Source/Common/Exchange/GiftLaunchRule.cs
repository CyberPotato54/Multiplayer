#nullable enable
namespace Multiplayer.Common.Exchange;

/// <summary>What the arrival action of a launch command is.</summary>
public enum LaunchActionKind
{
    /// <summary>Any other action (a caravan, a site, a settlement).</summary>
    Other,

    /// <summary>The vanilla land-in-a-cell action.</summary>
    Plain,

    /// <summary>The gift action that carries a sender and a note.</summary>
    Note,
}

/// <summary>What a launch command does with the action of its payload.</summary>
public enum LaunchOutcome
{
    Keep,
    ToPlain,
    ToNote,
}

/// <summary>The result of <see cref="GiftLaunchRule.ForTryLaunch"/>: the outcome, and for ToNote the sender and the cleaned note.</summary>
public readonly record struct LaunchPlan(LaunchOutcome Outcome, int SenderFactionId, string Note);

/// <summary>
/// S9: what every launch command does with the arrival action of its payload (pure). The payload may be the note action
/// with any sender and any note, so the rule has no parameter for the payload's sender: the sender is the command's own
/// faction, which the server stamps. Only the TryLaunch path makes a note, and only for a launch onto the map of another
/// colony that the sender may exchange with; every other launch path drops a note. The note is cleaned here, so it is cut
/// the same way on every client.
/// </summary>
public static class GiftLaunchRule
{
    public static LaunchPlan ForTryLaunch(LaunchActionKind kind, int? executingFactionId, bool eligible, string? payloadNote)
    {
        if (kind == LaunchActionKind.Other) return new LaunchPlan(LaunchOutcome.Keep, -1, "");

        if (executingFactionId is { } sender && eligible)
            return new LaunchPlan(LaunchOutcome.ToNote, sender,
                kind == LaunchActionKind.Note ? GiftNoteRule.Clean(payloadNote) : "");

        return new LaunchPlan(kind == LaunchActionKind.Note ? LaunchOutcome.ToPlain : LaunchOutcome.Keep, -1, "");
    }

    public static LaunchOutcome ForOtherLaunch(LaunchActionKind kind) =>
        kind == LaunchActionKind.Note ? LaunchOutcome.ToPlain : LaunchOutcome.Keep;
}
