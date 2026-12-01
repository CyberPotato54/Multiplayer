using System;
using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.Social;

public enum PlanAnswer : byte { Unanswered = 0, In = 1, Out = 2 }

public enum ReminderKind : byte { None, Hour, Start }

public enum PlanWhenError : byte { None, Empty, Syntax, Past, TooFar }

/// <summary>The result of reading the time of a play date. Used is the number of words it took from the line.</summary>
public readonly struct PlanWhen
{
    public PlanWhen(DateTime startUtc, int used)
    {
        StartUtc = startUtc;
        Used = used;
        Error = PlanWhenError.None;
    }

    public PlanWhen(PlanWhenError error)
    {
        StartUtc = default;
        Used = 0;
        Error = error;
    }

    public DateTime StartUtc { get; }
    public int Used { get; }
    public PlanWhenError Error { get; }
    public bool Ok => Error == PlanWhenError.None;
}

/// <summary>One answer of one account to a play date. The name is the account's name as the server shows it.</summary>
public sealed class PlanResponse
{
    public PlanResponse(string key, string name, PlanAnswer answer)
    {
        Key = key;
        Name = name;
        Answer = answer;
    }

    public string Key { get; }
    public string Name { get; set; }
    public PlanAnswer Answer { get; set; }
}

/// <summary>A play date: when (UTC), a short note, who made it and who answered. The flags make each reminder go once.</summary>
public sealed class Plan
{
    public int Id { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Note { get; set; } = "";
    public string CreatorKey { get; set; } = "";
    public string CreatorName { get; set; } = "";
    public bool HourSent { get; set; }
    public bool StartSent { get; set; }
    public List<PlanResponse> Responses { get; } = new List<PlanResponse>();

    public PlanAnswer AnswerOf(string key)
    {
        foreach (var r in Responses)
            if (r.Key == key)
                return r.Answer;
        return PlanAnswer.Unanswered;
    }

    public List<string> NamesWith(PlanAnswer answer)
    {
        var names = new List<string>();
        foreach (var r in Responses)
            if (r.Answer == answer)
                names.Add(r.Name);
        return names;
    }
}

/// <summary>
/// The rules of play dates: reading a time, answering, the reminders and the end. Always UTC, because the friends' zones
/// are unknown. Pure: the caller gives the time.
/// </summary>
public static class PlanRules
{
    public const int MaxOpenPerAccount = 2, CreatesPerHour = 3, CancelsPerHour = 3, MaxOpen = 5, MaxNoteLength = 60, MaxDaysAhead = 14, ExpireHours = 6, MaxResponses = 64;
    public const int StartWindowMinutes = 30;

    private static readonly string[] Days = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };

    /// <summary>
    /// Reads <c>in 3h</c>, <c>in 90m</c>, <c>sat 20:00</c> or <c>2026-12-05 20:00</c> from the start of the words. A weekday
    /// is the next such day strictly after now at that time: today when the time is still ahead, else in 7 days. The time
    /// must be ahead and at most 14 days away. The seconds of now are dropped.
    /// </summary>
    public static PlanWhen ParseWhen(IReadOnlyList<string> words, DateTime nowUtc)
    {
        if (words == null || words.Count == 0 || string.IsNullOrWhiteSpace(words[0])) return new PlanWhen(PlanWhenError.Empty);
        var now = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, nowUtc.Minute, 0, DateTimeKind.Utc);
        var first = words[0].ToLowerInvariant();

        DateTime start;
        int used;
        if (first == "in")
        {
            if (words.Count < 2 || !TryParseSpan(words[1].ToLowerInvariant(), out var span)) return new PlanWhen(PlanWhenError.Syntax);
            start = now + span;
            used = 2;
        }
        else if (Array.IndexOf(Days, first) >= 0)
        {
            if (words.Count < 2 || !TryParseClock(words[1], out var hour, out var minute)) return new PlanWhen(PlanWhenError.Syntax);
            var target = (DayOfWeek)((Array.IndexOf(Days, first) + 1) % 7);
            var candidate = new DateTime(now.Year, now.Month, now.Day, hour, minute, 0, DateTimeKind.Utc);
            var ahead = ((int)target - (int)now.DayOfWeek + 7) % 7;
            candidate = candidate.AddDays(ahead);
            if (candidate <= now) candidate = candidate.AddDays(7);
            start = candidate;
            used = 2;
        }
        else if (first.Length == 10 && first[4] == '-' && first[7] == '-')
        {
            if (words.Count < 2 || !TryParseClock(words[1], out var hour, out var minute)) return new PlanWhen(PlanWhenError.Syntax);
            if (!DateTime.TryParseExact(first, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return new PlanWhen(PlanWhenError.Syntax);
            start = new DateTime(date.Year, date.Month, date.Day, hour, minute, 0, DateTimeKind.Utc);
            used = 2;
        }
        else
            return new PlanWhen(PlanWhenError.Syntax);

        if (start <= now) return new PlanWhen(PlanWhenError.Past);
        if (start - now > TimeSpan.FromDays(MaxDaysAhead)) return new PlanWhen(PlanWhenError.TooFar);
        return new PlanWhen(start, used);
    }

    private static bool TryParseSpan(string text, out TimeSpan span)
    {
        span = default;
        if (text.Length < 2 || text.Length > 6) return false;
        var unit = text[text.Length - 1];
        if (unit != 'h' && unit != 'm') return false;
        var digits = text.Substring(0, text.Length - 1);
        foreach (var c in digits)
            if (c < '0' || c > '9')
                return false;
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0) return false;
        if (n > 100000) return false;
        span = unit == 'h' ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n);
        return true;
    }

    private static bool TryParseClock(string text, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (text == null || text.Length < 4 || text.Length > 5) return false;
        var colon = text.IndexOf(':');
        if (colon < 1 || colon != text.Length - 3) return false;
        var h = text.Substring(0, colon);
        var m = text.Substring(colon + 1);
        foreach (var c in h + m)
            if (c < '0' || c > '9')
                return false;
        hour = int.Parse(h, CultureInfo.InvariantCulture);
        minute = int.Parse(m, CultureInfo.InvariantCulture);
        return hour <= 23 && minute <= 59;
    }

    /// <summary>The note of a play date: no control characters and no angle brackets (so no rich text), at most 60 characters.</summary>
    public static string CleanNote(string? text) => PlayerText.Clean(text, MaxNoteLength);

    /// <summary>A new play date. The creator is in. A plan made with under an hour to go gets no hour reminder.</summary>
    public static Plan Create(int id, DateTime startUtc, DateTime nowUtc, string note, string creatorKey, string creatorName)
    {
        var plan = new Plan
        {
            Id = id, StartUtc = startUtc, CreatedUtc = nowUtc, Note = CleanNote(note), CreatorKey = creatorKey,
            CreatorName = creatorName
        };
        plan.Responses.Add(new PlanResponse(creatorKey, creatorName, PlanAnswer.In));
        // ParseWhen drops the seconds of now, so the comparison does too: "in 1h" made at :30 s still gets its hour reminder.
        var minute = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, nowUtc.Minute, 0, DateTimeKind.Utc);
        if (startUtc - minute < TimeSpan.FromMinutes(60)) plan.HourSent = true;
        return plan;
    }

    /// <summary>Sets the answer of one account. False when a new account would be the 65th to answer.</summary>
    public static bool Answer(Plan plan, string key, string name, PlanAnswer answer)
    {
        foreach (var r in plan.Responses)
            if (r.Key == key)
            {
                r.Name = name;
                r.Answer = answer;
                return true;
            }

        if (plan.Responses.Count >= MaxResponses) return false;
        plan.Responses.Add(new PlanResponse(key, name, answer));
        return true;
    }

    /// <summary>
    /// Which reminder is due now. Start from the start until 30 minutes after it; a server that was down longer sends none.
    /// Hour from 60 minutes before the start. Each goes once: the caller sets the flag after the send.
    /// </summary>
    public static ReminderKind ReminderDue(Plan plan, DateTime nowUtc)
    {
        if (nowUtc >= plan.StartUtc)
            return !plan.StartSent && nowUtc < plan.StartUtc.AddMinutes(StartWindowMinutes) ? ReminderKind.Start : ReminderKind.None;
        if (!plan.HourSent && nowUtc >= plan.StartUtc.AddMinutes(-60)) return ReminderKind.Hour;
        return ReminderKind.None;
    }

    public static void MarkSent(Plan plan, ReminderKind kind)
    {
        if (kind == ReminderKind.Hour) plan.HourSent = true;
        if (kind == ReminderKind.Start)
        {
            plan.HourSent = true;
            plan.StartSent = true;
        }
    }

    public static bool Expired(Plan plan, DateTime nowUtc) => nowUtc >= plan.StartUtc.AddHours(ExpireHours);

    /// <summary>The play date the next /in or /out answers: the open plan that starts first and has not started.</summary>
    public static Plan? Next(IEnumerable<Plan> plans, DateTime nowUtc)
    {
        Plan? best = null;
        foreach (var p in plans)
            if (p.StartUtc > nowUtc && (best == null || p.StartUtc < best.StartUtc))
                best = p;
        return best;
    }
}
