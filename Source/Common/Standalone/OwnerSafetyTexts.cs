using System;
using System.Globalization;

namespace Multiplayer.Common;

/// <summary>The words of the owner safety work: keeps, the heal-storm breaker, the rollback preview. Plain English.</summary>
public static class OwnerSafetyTexts
{
    /// <summary>What a keep was made for, as the words of the log line: heal, pin or upgrade.</summary>
    public static string KeepWhy(string why) => why switch
    {
        "heal" => "a heal",
        "pin" => "a mod re-pin",
        "upgrade" => "an upgrade",
        _ => "a change",
    };

    public static string Kept(int seq, string label, string why, int tick) =>
        $"Kept generation {seq.ToString(CultureInfo.InvariantCulture)} as \"{label}\" before {KeepWhy(why)} " +
        $"(tick {tick.ToString(CultureInfo.InvariantCulture)}).";

    public static string NowCheckpoint(int seq, string label) =>
        $"Generation {seq.ToString(CultureInfo.InvariantCulture)} is now the checkpoint \"{label}\".";

    public const string NoGenerationToName = "There is no generation to name.";

    public static string KeptForServer(string label) =>
        $"The label \"{label}\" is kept for the server. Pick another label.";

    public static string KeepHeld(string label, int minutes) =>
        $"The label \"{label}\" was set less than {minutes.ToString(CultureInfo.InvariantCulture)} minutes ago and stays where it is.";

    // ---- the heal-storm breaker ----

    public static string StormReasonText(StormReason reason, int reloads, int windowMinutes, string reference) => reason switch
    {
        StormReason.Reloads =>
            $"{reloads.ToString(CultureInfo.InvariantCulture)} reloads in the last {windowMinutes.ToString(CultureInfo.InvariantCulture)} minutes.",
        StormReason.Returned =>
            $"A reloaded game differed again within 10 minutes, 2 times in the last {windowMinutes.ToString(CultureInfo.InvariantCulture)} " +
            "minutes. The reference may be the game that drifted.",
        _ => $"Most players differ from reference {reference}, so the reference may be the game that drifted.",
    };

    public static string StormStopped(int pauseMinutes, string reason) =>
        $"Desync heal: stopped for {pauseMinutes.ToString(CultureInfo.InvariantCulture)} minutes. {reason}";

    /// <summary>To each held player at the trip, once. It starts with the server prefix of the chat tabs.</summary>
    public const string StormHeld = ChatPrefixes.Server +
        "The server is not reloading games for a while, because games keep drifting. The owner has been told.";

    public const string HealOn = "Desync heal: on.";
    public const string HealOffInSettings = "Desync heal: off in settings.";
    public const string HealResumed = "Desync heal: healing is on again.";
    public const string HealNotStopped = "Desync heal is not stopped.";
    public const string HealUsage = "Usage: heal [status|resume]";

    public static string HealStoppedFor(int minutes, string reason) =>
        $"Desync heal: stopped for {minutes.ToString(CultureInfo.InvariantCulture)} more minutes. {reason}";

    public static string ReloadsLine(int windowMinutes, int reloads, int limit) => limit <= 0
        ? $"Reloads in the last {windowMinutes.ToString(CultureInfo.InvariantCulture)} minutes: {reloads.ToString(CultureInfo.InvariantCulture)}. " +
          "The breaker is off (stormHeals is 0)."
        : $"Reloads in the last {windowMinutes.ToString(CultureInfo.InvariantCulture)} minutes: {reloads.ToString(CultureInfo.InvariantCulture)} of " +
          $"{limit.ToString(CultureInfo.InvariantCulture)}.";

    public const string CountStands =
        "The count of reloads in the window still stands, so a new reload stops healing again. Raise stormHeals or wait.";

    public static string ResumedBy(string name) => $"Desync heal: resumed by {name}.";

    // ---- the rollback preview and announcements ----

    public const long TicksPerDay = 60_000, TicksPerHour = 2_500;

    /// <summary>"3 game days 4 hours": a game day is 60,000 ticks, an hour 2,500. A negative count reads as its size.</summary>
    public static string GameSpan(long ticks, string joiner = " ")
    {
        var t = Math.Abs(ticks);
        return $"{(t / TicksPerDay).ToString(CultureInfo.InvariantCulture)} game days{joiner}" +
               $"{(t % TicksPerDay / TicksPerHour).ToString(CultureInfo.InvariantCulture)} hours";
    }

    public static string PreviewBack(string utc, long ticks, long realHours) => ticks >= 0
        ? $"Back to the save of {utc}, {GameSpan(ticks, " and ")} of play before now " +
          $"({realHours.ToString(CultureInfo.InvariantCulture)} hours of real time)."
        : $"Forward to the save of {utc}, {GameSpan(ticks, " and ")} of play after now " +
          $"({realHours.ToString(CultureInfo.InvariantCulture)} hours of real time).";

    public static string ColonyLoses(string colony, long ticks) => $"{colony}: loses {GameSpan(ticks)}.";
    public static string ColonyForward(string colony, long ticks) => $"{colony}: moves forward {GameSpan(ticks)}.";
    public static string ColonyNoChange(string colony) => $"{colony}: no change.";
    public static string ColonyUnreadable(string colony) => $"{colony}: cannot be read.";
    public const string SharedClock = "All colonies share the world clock, so each loses the same time.";

    public static string JoinedSince(string names) => $"Players who joined since that save: {names}.";
    public const string NotRolledBack = "Accounts, notes and mail are not rolled back.";
    public const string ModsChanged = "The mod reference has changed since this generation was written.";
    public const string PreviewUsage = "Usage: rollback <id, number or label> [confirm | --preview]";

    // A negative count is a rollback to a newer state: the world moves forward.
    private static string Moves(long lostTicks) =>
        lostTicks >= 0 ? $"The world goes back {GameSpan(lostTicks)}." : $"The world moves forward {GameSpan(lostTicks)}.";

    public static string RollbackChat(string utc, string name, long lostTicks) =>
        ChatPrefixes.Server + $"rolling back to the save of {utc}, asked by {name}. {Moves(lostTicks)} The server restarts now.";

    public static string RollbackRequested(string utc, string name, long lostTicks) =>
        $"Rolling back to the save of {utc}, asked by {name}. {Moves(lostTicks)} The server restarts now.";

    public static string RollbackApplied(string id, int tick, long lostTicks) =>
        $"Rollback: applied generation {id}. The world is at tick {tick.ToString(CultureInfo.InvariantCulture)}, " +
        (lostTicks >= 0 ? $"{GameSpan(lostTicks)} before the state it replaced."
            : $"{GameSpan(lostTicks)} after the state it replaced.");

    public const string JournalShort = "The journal does not reach back to that save, so this list may be short.";

    /// <summary>The why word of an auto label, for the event and the log line.</summary>
    public static string WhyOf(string label) => label switch
    {
        "auto-heal" => "heal",
        "auto-pin" => "pin",
        "auto-upgrade" => "upgrade",
        _ => "change",
    };
}
