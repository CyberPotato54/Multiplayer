using System;
using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.Social;

/// <summary>
/// The texts of play dates. The lines that name a note or a person are sent raw by the server, after a prefix built from
/// <see cref="ChatPrefixes.Plan"/>; a note is cleaned text. Times are UTC and always shown with the time left, because the
/// friends' zones are unknown.
/// </summary>
public static class PlanTexts
{
    public const string NoteFallback = "play date";

    public const string Usage =
        "Usage: /plan | /plan <when> [note] | /plan cancel [n]. When is in 3h, in 90m, sat 20:00 or 2026-12-05 20:00 (UTC).";

    public const string BadWhen = "I did not understand the time. Try in 3h, in 90m, sat 20:00 or 2026-12-05 20:00 (UTC).";
    public const string Past = "That time is not ahead of now.";
    public const string TooFar = "A play date can be at most 14 days ahead.";
    public const string TooMany = "There are already 5 open play dates. Cancel one first.";
    public const string TooManyOwn = "You already have 2 open play dates. Cancel one first.";
    public const string TooOften = "You made or cancelled play dates a lot. Try again later.";
    public const string Full = "That play date has all the answers it can hold.";
    public const string NoPlans = "No play dates are planned. /plan in 2h co-op night makes one.";
    public const string NoSuchPlan = "There is no such play date.";
    public const string NothingToAnswer = "There is no play date to answer.";
    public const string Cancelled = "Play date cancelled.";
    public const string CancelDenied = "Only the one who made the play date, or an admin, can cancel it.";
    public const string NoAccount = "Play dates are for players with an account on this server.";
    public const string Description = "Plan a play date with the friends, or list the open ones.";
    public const string InDescription = "Say you will come to a play date.";
    public const string OutDescription = "Say you will not come to a play date.";

    public static string When(DateTime startUtc) =>
        startUtc.ToUniversalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>"in 2 days", "in 3 h", "in 40 min" or "now".</summary>
    public static string Relative(DateTime nowUtc, DateTime startUtc)
    {
        var span = startUtc - nowUtc;
        if (span < TimeSpan.FromMinutes(1)) return "now";
        // Rounded, not cut: a play date made three hours ahead reads "in 3 h" a few seconds later too.
        var minutes = (int)Math.Round(span.TotalMinutes, MidpointRounding.AwayFromZero);
        if (minutes < 60) return "in " + minutes + " min";
        if (span < TimeSpan.FromDays(1)) return "in " + (int)Math.Round(span.TotalHours, MidpointRounding.AwayFromZero) + " h";
        var days = (int)span.TotalDays;
        return days == 1 ? "in 1 day" : "in " + days + " days";
    }

    /// <summary>"Sat 5 Dec 20:00 UTC (in 2 days)".</summary>
    public static string WhenWithRelative(DateTime nowUtc, DateTime startUtc) =>
        When(startUtc) + " (" + Relative(nowUtc, startUtc) + ")";

    // Cleaned again at display: a note or a name that came from a hand-edited file reads as plain text too.
    private static string NoteOf(string note) => string.IsNullOrEmpty(note) ? NoteFallback : PlayerText.Show(note);

    private static string Names(IReadOnlyList<string> names) =>
        names.Count == 0 ? "nobody" : string.Join(", ", System.Linq.Enumerable.Select(names, PlayerText.Show));

    /// <summary>The line at join: <c>[Plan] Sat 5 Dec 20:00 UTC (in 2 days): co-op night. In: ben, cid. You have not answered: /in or /out.</c></summary>
    public static string JoinLine(DateTime nowUtc, DateTime startUtc, string note, IReadOnlyList<string> inNames, bool unanswered) =>
        ChatPrefixes.Plan + WhenWithRelative(nowUtc, startUtc) + ": " + NoteOf(note) + ". In: " + Names(inNames) + "." +
        (unanswered ? " You have not answered: /in or /out." : "");

    /// <summary>A line of /plan: the number first, so /in 2 and /plan cancel 2 can name it.</summary>
    public static string ListLine(int number, DateTime nowUtc, DateTime startUtc, string note, IReadOnlyList<string> inNames) =>
        ChatPrefixes.Plan + number + ": " + WhenWithRelative(nowUtc, startUtc) + ": " + NoteOf(note) + ". In: " +
        Names(inNames) + ".";

    /// <summary>How a live reminder starts after the prefix. The client sounds an alert for these two, not for the join lines.</summary>
    public const string HourReminderLead = "In 1 hour: ", StartReminderLead = "Starting now: ";

    public static string HourReminder(string note, IReadOnlyList<string> inNames) =>
        ChatPrefixes.Plan + HourReminderLead + NoteOf(note) + ". In: " + Names(inNames) + ".";

    public static string StartReminder(string note, IReadOnlyList<string> inNames) =>
        ChatPrefixes.Plan + StartReminderLead + NoteOf(note) + ". In: " + Names(inNames) + ".";

    public static string Set(DateTime nowUtc, DateTime startUtc, int inCount) =>
        "Play date set: " + WhenWithRelative(nowUtc, startUtc) + ". " + inCount + " in. Friends answer with /in or /out.";

    public static string YouAreIn(DateTime nowUtc, DateTime startUtc) =>
        "You are in for " + WhenWithRelative(nowUtc, startUtc) + ".";

    public static string YouAreOut(DateTime nowUtc, DateTime startUtc) =>
        "You are out for " + WhenWithRelative(nowUtc, startUtc) + ".";

    /// <summary>The text of the plan.created event: the time and the cleaned note.</summary>
    public static string CreatedEvent(string creator, DateTime startUtc, string note) =>
        PlayerText.Show(creator) + " planned a play date: " + When(startUtc) + ", " + NoteOf(note) + ".";

    public static string CancelledEvent(string who, DateTime startUtc, string note) =>
        PlayerText.Show(who) + " cancelled the play date of " + When(startUtc) + ", " + NoteOf(note) + ".";

    public static string ReminderEvent(DateTime startUtc, string note, bool starting) =>
        (starting ? "Play date starting now: " : "Play date in 1 hour: ") + NoteOf(note) + " (" + When(startUtc) + ").";
}
