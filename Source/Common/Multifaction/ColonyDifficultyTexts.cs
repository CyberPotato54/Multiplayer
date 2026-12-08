#nullable enable
using System;
using System.Globalization;
using Multiplayer.Common.Exchange;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The player texts of colony difficulty. Languages/ is an upstream submodule that the fork cannot add keys to, so the texts
/// live here, in English. Names and summaries are typed or built from player-typed text, so every helper runs them through
/// <see cref="GiftNoteRule.CleanName"/> before they go into a message. The vanilla dial labels inside the picker stay the game's
/// own and translated.
/// </summary>
public static class ColonyDifficultyTexts
{
    public const string Title = "Colony difficulty";

    public const string Intro =
        "These dials belong to your colony. Raids, quests and events on your map follow them. Other colonies keep their own.";

    /// <summary>{0} is the storyteller label, {1} the difficulty label.</summary>
    public const string LineFormat = "Storyteller: {0}. Difficulty: {1}.";

    /// <summary>{0} is the threat scale as a percent, for example 150%.</summary>
    public const string CustomFormat = "Custom, threat {0}";

    /// <summary>{0} is the colony.</summary>
    public const string LineTip = "Raids and quests on the map of {0} follow these dials. Other colonies keep their own.";

    public const string OpenButton = "Colony difficulty";

    public const string AdminOpenButton = "Admin: change";

    /// <summary>{0} is the colony.</summary>
    public const string ApplyFormat = "Apply to {0}";

    public const string ResetButton = "Reset my changes";

    public const string PinnedNote =
        "Classic mortars follows the world and cannot differ between colonies. The Anomaly playstyle is fixed when the colony is made.";

    public const string WorldDefaultButton = "Edit the world default";

    /// <summary>{0} is the world default's summary.</summary>
    public const string WorldDefaultNote =
        "New colonies start from the world default: {0}. Temporary maps (sites, quest maps, ambushes) follow it too.";

    public const string LockCheckbox = "Lock colony difficulty";

    public const string LockTip = "While locked, only an admin can change the dials of a colony.";

    // Refusals: the tooltip of the greyed button, and the logged reason of a refused command.
    public const string NotYours = "That colony is not yours.";

    public const string SitterRefused =
        "A colony sitter cannot change the colony's storyteller or difficulty. The owner can when they are back.";

    public const string NotAColony = "Only a colony can have its own difficulty. Create or join a colony first.";

    public const string Locked = "The server admin has locked colony difficulty. Ask an admin to change it.";

    /// <summary>{0} is the time left, such as 1 day 3 hours.</summary>
    public const string CooldownFormat = "You changed the dials recently. You can change them again in {0}.";

    /// <summary>{0} is the field.</summary>
    public const string OutOfRange = "A value is out of range: {0}.";

    public const string NothingChanged = "Nothing changed.";

    /// <summary>The refusal of a command in a game without colonies, where colony difficulty does not exist.</summary>
    public const string NotMultifaction = "Colony difficulty only exists in a game with colonies (multifaction).";

    public const string ChangedElsewhere =
        "This colony's storyteller or difficulty was changed by someone else since you opened this window. Press Reset to see the current values.";

    /// <summary>Shown on the vanilla Options storyteller page in a multifaction game, where the colony window replaces its picker.</summary>
    public const string RedirectNote = "Colony difficulty has its own window. Close this page when you are done.";

    /// <summary>{0} is the word on or off.</summary>
    public const string WorldWideLineFormat = "World-wide, changed only by an admin: classic mortars {0}.";

    public const string OnWord = "on";

    public const string OffWord = "off";

    /// <summary>The two modes in the first-run window and the bootstrap rules.</summary>
    public const string ModeFreeText = "Colonies choose";

    public const string ModeLockedText = "Admin only";

    /// <summary>{0} is the mode text.</summary>
    public const string RuleLineFormat = "Colony difficulty: {0}";

    public const string DayWord = "day";

    public const string HourWord = "hour";

    public const string MinuteWord = "minute";

    public const string PluralSuffix = "s";

    /// <summary>{0} is the field names.</summary>
    public const string UnknownFieldsFormat =
        "Colony difficulty: the game's Difficulty has fields this build does not know or would share by reference: {0}. " +
        "Update the field lists in DifficultyRanges before using colony difficulty.";

    /// <summary>"1 day", "3 hours": the count and the word, plural from two on.</summary>
    public static string Count(int n, string word) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + word + (n == 1 ? "" : PluralSuffix);

    public static string UnknownFields(string names) => string.Format(CultureInfo.InvariantCulture, UnknownFieldsFormat, names);

    public const string IncompleteCommand = "The command is missing its colony, storyteller, difficulty or dials.";

    public const string StorytellerNotListed = "That storyteller is not one a player can pick.";

    public const string UnknownDef = "That storyteller or difficulty is not one this game knows.";

    /// <summary>{0} is the player, {1} the colony, {2} the summary without its final period.</summary>
    public const string ChangedByFormat = "{0} changed the difficulty of {1}: {2}.";

    /// <summary>The name of a player who is not known any more (left the game) in the announcement.</summary>
    public const string UnknownPlayer = "A player";

    /// <summary>
    /// The message the player who sent a refused change sees (their window has already closed). {0} is the reason,
    /// one of the refusal texts above.
    /// </summary>
    public const string RefusedMessageFormat = "Colony difficulty was not changed. {0}";

    /// <summary>The log line of a refused command. {0} is the faction id, {1} the reason.</summary>
    public const string RefusedLogFormat = "Colony difficulty: refused a command from faction {0}: {1}";

    /// <summary>The log line of a normal apply. {0} is the colony, {1} the storyteller, {2} the difficulty.</summary>
    public const string AppliedLogFormat = "Colony difficulty: {0} now has {1}, {2}.";

    /// <summary>"Storyteller: Cassandra Classic. Difficulty: Rough."</summary>
    public static string Line(string? storyteller, string? difficulty) =>
        string.Format(CultureInfo.InvariantCulture, LineFormat, GiftNoteRule.CleanName(storyteller),
            GiftNoteRule.CleanName(difficulty));

    /// <summary>"Storyteller: ... Difficulty: ..." without the final period, for a sentence that ends in its own.</summary>
    public static string Summary(string? storyteller, string? difficulty)
    {
        var line = Line(storyteller, difficulty);
        return line.EndsWith(".", StringComparison.Ordinal) ? line.Substring(0, line.Length - 1) : line;
    }

    /// <summary>"Custom, threat 150%".</summary>
    public static string Custom(int percent) =>
        string.Format(CultureInfo.InvariantCulture, CustomFormat, percent.ToString(CultureInfo.InvariantCulture) + "%");

    /// <summary>The threat scale (1.5 is 150%) as a whole percent, halves rounded away from zero.</summary>
    public static int Percent(float threatScale) =>
        (int)Math.Round(threatScale * 100.0, MidpointRounding.AwayFromZero);

    /// <summary>The difficulty label of the line: the def's label, or "Custom, threat N%" for a custom difficulty.</summary>
    public static string DifficultyLabel(bool isCustom, string? defLabel, float threatScale) =>
        isCustom ? Custom(Percent(threatScale)) : GiftNoteRule.CleanName(defLabel);

    /// <summary>The Factions window's line from labels: the storyteller's label, whether the difficulty is custom, its label and the threat scale.</summary>
    public static string LineFor(string? storyteller, bool isCustom, string? difficultyLabel, float threatScale) =>
        Line(storyteller, DifficultyLabel(isCustom, difficultyLabel, threatScale));

    public static string LineTipFor(string? colony) =>
        string.Format(CultureInfo.InvariantCulture, LineTip, GiftNoteRule.ColonyName(colony));

    public static string ApplyLabel(string? colony) =>
        string.Format(CultureInfo.InvariantCulture, ApplyFormat, GiftNoteRule.ColonyName(colony));

    public static string WorldDefaultNoteFor(string? summary) =>
        string.Format(CultureInfo.InvariantCulture, WorldDefaultNote, GiftNoteRule.CleanName(summary));

    public static string ModeName(ColonyDifficultyMode mode) =>
        mode == ColonyDifficultyMode.Locked ? ModeLockedText : ModeFreeText;

    /// <summary>"Colony difficulty: Colonies choose", a line of the bootstrap rules block.</summary>
    public static string RuleLine(ColonyDifficultyMode mode) =>
        string.Format(CultureInfo.InvariantCulture, RuleLineFormat, ModeName(mode));

    /// <summary>The line that shows the world-wide dials of the picker as read only.</summary>
    public static string WorldWideLine(bool classicMortars) =>
        string.Format(CultureInfo.InvariantCulture, WorldWideLineFormat, classicMortars ? OnWord : OffWord);

    public static string Cooldown(string timeLeft) =>
        string.Format(CultureInfo.InvariantCulture, CooldownFormat, timeLeft);

    public static string OutOfRangeFor(string field) =>
        string.Format(CultureInfo.InvariantCulture, OutOfRange, GiftNoteRule.CleanName(field));

    /// <summary>
    /// The chat line of an applied change. The player is the executing command's own player, cut to the claimant length (24
    /// characters); without a usable name it is <see cref="UnknownPlayer"/>. It is display only; the simulation never reads it.
    /// </summary>
    public static string Changed(string? player, string? colony, string? summary)
    {
        var who = PawnClaimRule.CleanName(player);
        if (who.Length == 0)
            who = UnknownPlayer;
        return string.Format(CultureInfo.InvariantCulture, ChangedByFormat, who, GiftNoteRule.ColonyName(colony),
            GiftNoteRule.CleanName(summary));
    }

    public static string RefusedMessage(string reason) =>
        string.Format(CultureInfo.InvariantCulture, RefusedMessageFormat, reason);

    public static string RefusedLog(int factionId, string reason) =>
        string.Format(CultureInfo.InvariantCulture, RefusedLogFormat, factionId, reason);

    public static string AppliedLog(string? colony, string? storyteller, string? difficulty) =>
        string.Format(CultureInfo.InvariantCulture, AppliedLogFormat, GiftNoteRule.ColonyName(colony),
            GiftNoteRule.CleanName(storyteller), GiftNoteRule.CleanName(difficulty));
}
