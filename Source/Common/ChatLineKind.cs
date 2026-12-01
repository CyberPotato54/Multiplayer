using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

/// <summary>The prefixes the server puts in front of the chat lines it sends. Streams build their lines from these.</summary>
public static class ChatPrefixes
{
    public const string Server = "[Server] ";
    public const string Back = "[Back] ";
    public const string Distress = "[Distress] ";
    public const string Plan = "[Plan] ";
    public const string Knock = "[Knock] ";
    public const string Board = "[Board] ";
    public const string Chronicle = "[Chronicle] ";
}

/// <summary>What a chat line is, so that the client can show, count or skip it by kind.</summary>
public enum ChatLineKind
{
    Player, Server, Back, Note, Mail, Lag, Heal, Social, Other
}

/// <summary>
/// Sorts a chat line into a <see cref="ChatLineKind"/> by its prefix. Pure and testable. The prefix lists below are the
/// contract with the server's texts: <c>ChatLineKindTest</c> classifies each text class against them, so a reworded
/// server text fails there. (An enum cannot hold methods, so <c>Of</c> and <c>IsAwayLine</c> live here.)
/// </summary>
public static class ChatLineClassifier
{
    public static readonly string[] ServerPrefixes = [ChatPrefixes.Server];
    public static readonly string[] BackPrefixes = [ChatPrefixes.Back];
    public static readonly string[] NotePrefixes = ["[Note, ", "Notes since you left ("];
    public static readonly string[] MailPrefixes = ["[Mail, ", "Mail for you ("];
    public static readonly string[] LagPrefixes = ["Lag: ", "The server no longer waits for you"];
    public static readonly string[] HealPrefixes = ["Your game drifted from the server's at tick", "Desync heal:"];

    public static readonly string[] SocialPrefixes =
    [
        ChatPrefixes.Distress, ChatPrefixes.Plan, ChatPrefixes.Knock, ChatPrefixes.Board, ChatPrefixes.Chronicle
    ];

    /// <summary>The social lines the server sends at a join, which the away summary keeps.</summary>
    public static readonly string[] AwaySocialPrefixes = [ChatPrefixes.Plan, ChatPrefixes.Board];

    // "{name} is {n} ticks behind. The game runs at ..." (LagTexts.L426)
    private static readonly Regex LagBehind = new(@"^.+ is \S+ ticks behind\. The game runs at", RegexOptions.CultureInvariant);

    // LagTexts.L427, built from the text itself: the name, the frame time and the percent are put in as marks and become
    // wildcards, so a reworded text changes the pattern with it and a changed shape fails ChatLineKindTest.
    // The name mark is written as an escape: a raw control character in the source is easy to lose in an editor.
    private static readonly Regex LagSlow = FromText(LagTexts.L427("\u0001", 1234.5f, 98765),
        ("\u0001", ".+"), ("1234.5", @"\S+"), ("98765", @"\d+"));

    private static Regex FromText(string text, params (string Mark, string Pattern)[] marks)
    {
        var pattern = Regex.Escape(text);
        foreach (var (mark, wildcard) in marks)
            pattern = pattern.Replace(Regex.Escape(mark), wildcard);
        return new Regex("^" + pattern, RegexOptions.CultureInvariant);
    }

    private static readonly Regex PlayerName = new("^[a-zA-Z0-9_]+$", RegexOptions.CultureInvariant);

    public static ChatLineKind Of(string msg, IReadOnlyCollection<string> playerNames)
    {
        if (string.IsNullOrEmpty(msg)) return ChatLineKind.Other;
        if (IsPlayerLine(msg, playerNames)) return ChatLineKind.Player;
        if (StartsWithAny(msg, ServerPrefixes)) return ChatLineKind.Server;
        if (StartsWithAny(msg, BackPrefixes)) return ChatLineKind.Back;
        if (StartsWithAny(msg, NotePrefixes)) return ChatLineKind.Note;
        if (StartsWithAny(msg, MailPrefixes)) return ChatLineKind.Mail;
        if (StartsWithAny(msg, LagPrefixes) || LagBehind.IsMatch(msg) || LagSlow.IsMatch(msg)) return ChatLineKind.Lag;
        if (StartsWithAny(msg, HealPrefixes)) return ChatLineKind.Heal;
        if (StartsWithAny(msg, SocialPrefixes)) return ChatLineKind.Social;
        return ChatLineKind.Other;
    }

    /// <summary>
    /// True for the lines the away summary keeps: <c>Back</c>, <c>Note</c> and <c>Mail</c> lines, and the
    /// <c>Social</c> lines that start with <see cref="ChatPrefixes.Plan"/> or <see cref="ChatPrefixes.Board"/>.
    /// </summary>
    public static bool IsAwayLine(string msg, ChatLineKind kind)
    {
        switch (kind)
        {
            case ChatLineKind.Back:
            case ChatLineKind.Note:
            case ChatLineKind.Mail:
                return true;
            case ChatLineKind.Social:
                return msg != null && StartsWithAny(msg, AwaySocialPrefixes);
            default:
                return false;
        }
    }

    /// <summary>
    /// True for the social lines that are meant to be noticed at once: a distress call, a knock and a play date reminder (the
    /// hour and the start one). The lines at join (a play date, the board) and the chronicle are not alerts, or a join would
    /// sound three times.
    /// </summary>
    public static bool IsAlertLine(string? msg, ChatLineKind kind)
    {
        if (msg == null || kind != ChatLineKind.Social) return false;
        return msg.StartsWith(ChatPrefixes.Distress, StringComparison.Ordinal) ||
               msg.StartsWith(ChatPrefixes.Knock, StringComparison.Ordinal) ||
               msg.StartsWith(ChatPrefixes.Plan + Multiplayer.Common.Social.PlanTexts.HourReminderLead, StringComparison.Ordinal) ||
               msg.StartsWith(ChatPrefixes.Plan + Multiplayer.Common.Social.PlanTexts.StartReminderLead, StringComparison.Ordinal);
    }

    /// <summary>
    /// True for an away line that is a standing fact and not news: the count of open lines on the board, sent at every join.
    /// The While you were away window shows it but it never makes the window open.
    /// </summary>
    public static bool IsStandingLine(string? msg) =>
        msg != null && msg.StartsWith(ChatPrefixes.Board, StringComparison.Ordinal);

    private static bool StartsWithAny(string msg, string[] prefixes)
    {
        foreach (var prefix in prefixes)
            if (msg.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool IsPlayerLine(string msg, IReadOnlyCollection<string> playerNames)
    {
        var colon = msg.IndexOf(": ", StringComparison.Ordinal);
        if (colon <= 0) return false;

        var name = msg.Substring(0, colon);
        if (!PlayerName.IsMatch(name)) return false;

        foreach (var known in playerNames)
            if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
