using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The literal English of the visit link's strip and messages (addendum 3.7, Task 23). Plain declarative sentences,
/// no em dash. The strings are not translated: the fork's other visit link texts are English too.
/// </summary>
public static class VisitLinkTexts
{
    public const string BothMapsKeepTheirSpeed = "Both maps keep their speed.";

    /// <summary>"Linked with Ben's colony", and "Linked with Ben's colony and 2 more" for three others.</summary>
    public static string Title(IReadOnlyList<string> otherColonyNames)
    {
        if (otherColonyNames.Count == 0) return "Linked";
        var first = $"Linked with {otherColonyNames[0]}'s colony";
        return otherColonyNames.Count == 1 ? first : $"{first} and {otherColonyNames.Count - 1} more";
    }

    /// <summary>A negative visitor count means the census has not counted yet, so the count is left out.</summary>
    public static string Detail(string visitorName, int visitors, int minutesLeft)
    {
        var who = visitors < 0 ? visitorName : $"{visitorName} ({visitors})";
        return $"One speed and one pause. Visitors: {who}. About {minutesLeft} min left.";
    }

    /// <summary>The card's short detail line, which fits the 192 px label in GameFont.Tiny without wrapping.</summary>
    public static string CardDetail(string visitorName, int visitors, int minutesLeft)
    {
        var who = visitors < 0 ? visitorName : $"{visitorName} ({visitors})";
        return $"{who}. About {minutesLeft} min left.";
    }

    /// <summary>The text up to and including the first full stop that ends a sentence; the whole text without one.</summary>
    public static string FirstSentence(string text)
    {
        var end = text.IndexOf(". ", System.StringComparison.Ordinal);
        return end < 0 ? text : text.Substring(0, end + 1);
    }

    public static int MinutesLeft(int runningTicks, int maxRunningTicks)
    {
        var left = maxRunningTicks - runningTicks;
        return left <= 0 ? 0 : (left + 3599) / 3600;
    }

    public static bool Warn(int runningTicks, int maxRunningTicks, int warnTicks) =>
        maxRunningTicks - runningTicks <= warnTicks;

    public static string StartMessage(string otherColony, string visitorColony, bool paused) =>
        paused
            ? "Both colonies are paused. Press play to continue together."
            : $"Linked with {otherColony}. {visitorColony}'s colonists are visiting. The colonies share one speed " +
              "and one pause for up to 20 minutes of play.";

    /// <summary>An empty otherColony (the host faction is unknown, as when the host map is gone) leaves the name out.</summary>
    public static string EndMessage(string otherColony, string reason, string hostName, string visitorName,
        bool underLowestWins)
    {
        var why = reason switch
        {
            VisitLinkRules.ReasonVisitorsLeft => "the visitors left",
            VisitLinkRules.ReasonTimeLimit => "the 20 minute limit of running play passed",
            VisitLinkRules.ReasonEndedByHost => $"{hostName} ended it",
            VisitLinkRules.ReasonEndedByVisitor => $"{visitorName} ended it",
            VisitLinkRules.ReasonWar => "the colonies are at war",
            VisitLinkRules.ReasonSwitchedOff => "visit links are switched off",
            VisitLinkRules.ReasonMapGone => string.IsNullOrEmpty(otherColony) ? "the host map is gone" : "the map is gone",
            _ => reason,
        };
        var text = string.IsNullOrEmpty(otherColony)
            ? $"The link ended: {why}."
            : $"The link with {otherColony} ended: {why}.";
        return underLowestWins ? text : $"{text} {BothMapsKeepTheirSpeed}";
    }

    public static string LinkAgainLine(string visitorName) =>
        $"{visitorName}'s colonists are on your map. Your colonies are not linked.";

    public static string SuspendedLine(bool hostOffline, string hostName, string visitorName) =>
        hostOffline
            ? $"Link paused: {hostName} is offline. Your pawns on {hostName}'s map wait until {hostName} returns."
            : $"Link paused: {visitorName} is offline.";

    public static string AdminSwitchLine(bool on) =>
        on
            ? "Visit links: on. Click to switch them off for this world."
            : "Visit links: off. Click to switch them on for this world.";

    /// <summary>A message about a link is for the two end colonies only.</summary>
    public static bool ShownTo(int viewerFactionId, int hostFactionId, int visitorFactionId) =>
        viewerFactionId == hostFactionId || viewerFactionId == visitorFactionId;
}
