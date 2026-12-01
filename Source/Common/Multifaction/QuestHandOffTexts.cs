namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The player texts of the quest hand-off (G5). Languages/ is an upstream submodule that the fork cannot add keys to, so
/// the texts live here, in English, and every client makes the same letter text from them.
/// </summary>
public static class QuestHandOffTexts
{
    public const string Button = "Give to another colony";

    /// <summary>{0} is the quest name.</summary>
    public const string WindowTitle = "Give \"{0}\" to another colony";

    public const string GiveButton = "Give";

    public const string ButtonTooltip =
        "The colony you pick gets this offer with the time it has left. You cannot take it back.";

    public const string RefusalNotOpen = "Only an open offer can be given.";

    public const string RefusalPublic = "This quest is open to every colony, so nobody needs it handed over.";

    public const string RefusalOtherColony = "This quest belongs to another colony.";

    public const string RefusalAlreadyHanded = "This quest was already handed over once.";

    public const string RefusalLinkedQuest = "This quest is linked to other quests, so it cannot move.";

    /// <summary>{0} is the part type of the timer that already runs.</summary>
    public const string RefusalStarted = "This quest has a timer that already runs ({0}), so it cannot move.";

    /// <summary>{0} is the first part type that ties the quest to the colony.</summary>
    public const string RefusalTied = "This quest is tied to your colony ({0}), so it cannot move.";

    /// <summary>{0} is the recipient colony.</summary>
    public const string RefusalRecipientFull = "{0} already has 3 handed-over offers waiting.";

    /// <summary>{0} is the recipient colony.</summary>
    public const string RefusalRecipientCannot = "{0} cannot receive quests now.";

    /// <summary>{0} is the recipient colony.</summary>
    public const string RefusalUnsuitable = "{0} has no place where this quest can happen.";

    public const string RefusalNothingToMove = "This quest has no reward or target that could move.";

    /// <summary>Shown in the window of a quest that has a site that is not on the map yet.</summary>
    public const string SiteNote =
        "The site of this offer is already placed, near the colony that holds it now, and its threat was sized for that colony. It may be far from the colony you give it to.";

    /// <summary>{0} is the giving colony.</summary>
    public const string LetterLabel = "{0} gave you a quest";

    /// <summary>{0} is the giving colony, {1} the quest name, {2} the time left.</summary>
    public const string LetterText =
        "{0} handed over the quest \"{1}\". It is an open offer with {2} left. Open the Quests tab to accept it.";

    /// <summary>The {2} of the letter text for an offer that never expires.</summary>
    public const string UnlimitedTime = "unlimited time";

    /// <summary>{0} is the giving colony.</summary>
    public const string RowTooltip = "Handed over by {0}";

    /// <summary>{0} is the colony the offer was handed to.</summary>
    public const string AcceptRefusal = "This offer was handed to {0}.";

    /// <summary>{0} is the faction id of the command, {1} the refusal text.</summary>
    public const string RefusedLog = "Quest hand-off: refused a command from faction {0}: {1}";

    /// <summary>Every text, for the tests.</summary>
    public static readonly string[] All =
    {
        Button, WindowTitle, GiveButton, ButtonTooltip, RefusalNotOpen, RefusalPublic, RefusalOtherColony,
        RefusalAlreadyHanded, RefusalLinkedQuest, RefusalStarted, RefusalTied, RefusalRecipientFull, RefusalRecipientCannot, RefusalNothingToMove, RefusalUnsuitable, SiteNote,
        LetterLabel, LetterText, UnlimitedTime, RowTooltip, AcceptRefusal, RefusedLog,
    };
}
