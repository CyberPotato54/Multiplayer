namespace Multiplayer.Common.Presence;

/// <summary>The words of the While you were away window.</summary>
public static class AwayTexts
{
    public const string Title = "While you were away";
    public const string BlockServer = "From the server";
    public const string BlockOwn = "Your colony";
    public const string BlockOthers = "Other colonies";
    public const string Held = "Your colony is held.";
    public const string Playing = "playing now";
    public const string HeldShort = "held";
    public const string NotOnline = "nobody is on";
    public const string NewColony = "New since your last visit";
    public const string GoneColony = "No longer in the world";
    public const string NoChange = "No change since your visit.";
    public const string ShowAgainButton = "While you were away";
    public const string NeverTick = "Do not open this window at a join";
    public const string CloseButton = "Close";
    public const string NoEarlierVisit = "No earlier visit on this PC.";
    public const string HistoryButton = "History";

    // The lines of the summary page (the social stream's per-colony page) in a colony's card and in the server block.
    public const string ModsChangedLine = "The mod list changed since your visit.";

    public static string LastSeenLine(string ago) => $"Last seen {ago}.";

    public static string JoinsLine(int n) => n == 1 ? "Joined 1 time since your visit." : $"Joined {n} times since your visit.";

    public static string DistressLine(int n, string kind) =>
        kind.Length == 0 ? $"Distress calls: {n}." : $"Distress calls: {n} (last: {kind}).";

    public static string RolledBackLine(int n) =>
        n == 1 ? "The server rolled the world back 1 time since your visit." : $"The server rolled the world back {n} times since your visit.";

    public static string NewBuildLine(string build) => $"The server moved to build {build} since your visit.";

    public static string LastHere(string ago) => $"You were last here {ago}.";

    public static string Choices(int n) => $"Choice letters waiting: {n}";

    public static string Colonists(int now, int was) =>
        now == was ? $"Colonists: {now} (no change)" : $"Colonists: {now} (was {was})";

    public static string Graves(int now, int added) => added > 0 ? $"Graves: {now} ({added} new)" : $"Graves: {now}";

    public static string Age(int day, int older) => older <= 0
        ? $"Colony age: day {day}"
        : $"Colony age: day {day} ({older} {(older == 1 ? "day" : "days")} older)";

    public static string History(int n) => n == 1 ? "History: 1 new entry" : $"History: {n} new entries";
}
