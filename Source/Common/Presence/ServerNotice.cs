using System;
using System.Text.RegularExpressions;

namespace Multiplayer.Common.Presence;

public enum ShutdownNoticeKind
{
    None, Countdown, Cancelled, Now, Due, Expired
}

/// <summary>What a server line says about a planned stop. Seconds and Reason are set for a Countdown.</summary>
public readonly record struct ShutdownNotice(ShutdownNoticeKind Kind, int Seconds, string Reason)
{
    public static readonly ShutdownNotice None = new(ShutdownNoticeKind.None, 0, "");
}

/// <summary>
/// Reads the shutdown texts the server already sends (ShutdownCountdown.DownIn, FormatTime and the cancel, now and due
/// lines). No packet is involved: the client reads the chat line. A test feeds the server's own formatter into it.
/// </summary>
public static class ServerNotice
{
    private static readonly Regex Down = new(
        "^" + Regex.Escape(NoticeTexts.ServerDownIn) + @"(\d+) (minutes?|seconds?)\.(?:" +
        Regex.Escape(NoticeTexts.ServerReason) + @"(.*)\.)?$",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    public static ShutdownNotice ParseShutdown(string? line)
    {
        if (string.IsNullOrEmpty(line)) return ShutdownNotice.None;
        var text = line!.StartsWith(ChatPrefixes.Server, StringComparison.Ordinal)
            ? line.Substring(ChatPrefixes.Server.Length)
            : line;

        var m = Down.Match(text);
        if (m.Success)
        {
            if (!int.TryParse(m.Groups[1].Value, out var n) || n < 0 || n > 100_000_000) return ShutdownNotice.None;
            var seconds = m.Groups[2].Value.StartsWith("minute", StringComparison.Ordinal) ? n * 60 : n;
            return new ShutdownNotice(ShutdownNoticeKind.Countdown, seconds, m.Groups[3].Success ? m.Groups[3].Value : "");
        }

        if (text.StartsWith(NoticeTexts.ServerCancelled, StringComparison.Ordinal))
            return new ShutdownNotice(ShutdownNoticeKind.Cancelled, 0, "");
        if (text == NoticeTexts.ServerNow) return new ShutdownNotice(ShutdownNoticeKind.Now, 0, "");
        if (text == NoticeTexts.ServerDue) return new ShutdownNotice(ShutdownNoticeKind.Due, 0, "");
        if (text == NoticeTexts.ServerExpired) return new ShutdownNotice(ShutdownNoticeKind.Expired, 0, "");
        return ShutdownNotice.None;
    }
}

/// <summary>
/// The state of the restart banner. Time is in seconds on any steady clock that the caller passes. It holds the deadline
/// of the last announcement; the next announcement replaces it, up or down.
/// </summary>
public sealed class NoticeBanner
{
    public const double NowShownSeconds = 30;

    /// <summary>The server waits this long for the stop after a warn countdown ends, and then says it did not happen.</summary>
    public const double DueShownSeconds = ShutdownCountdown.DueLifetimeSeconds;

    /// <summary>A countdown whose deadline passed this long ago with no later line is forgotten.</summary>
    public const double ExpireAfterSeconds = 120;

    private ShutdownNoticeKind mode;
    private double deadline;
    private double shownUntil;

    public bool Active => mode != ShutdownNoticeKind.None;

    public void Clear() => mode = ShutdownNoticeKind.None;

    public void Update(string? line, double nowSeconds)
    {
        var notice = ServerNotice.ParseShutdown(line);
        switch (notice.Kind)
        {
            case ShutdownNoticeKind.Countdown:
                mode = ShutdownNoticeKind.Countdown;
                deadline = nowSeconds + notice.Seconds;
                break;
            case ShutdownNoticeKind.Cancelled:
            case ShutdownNoticeKind.Expired:
                Clear();
                break;
            case ShutdownNoticeKind.Now:
                mode = ShutdownNoticeKind.Now;
                shownUntil = nowSeconds + NowShownSeconds;
                break;
            case ShutdownNoticeKind.Due:
                mode = ShutdownNoticeKind.Due;
                shownUntil = nowSeconds + DueShownSeconds;
                break;
        }
    }

    /// <summary>The banner text now, or null when there is none to show.</summary>
    public string? Text(double nowSeconds)
    {
        switch (mode)
        {
            case ShutdownNoticeKind.Countdown:
                var left = deadline - nowSeconds;
                if (left < -ExpireAfterSeconds) return null;
                if (left < 0) left = 0;
                return NoticeTexts.Restart(left > 60
                    ? NoticeTexts.Minutes((int)(left / 60))
                    : NoticeTexts.Seconds((int)Math.Ceiling(left)));
            case ShutdownNoticeKind.Now:
                return nowSeconds <= shownUntil ? NoticeTexts.GoingDown : null;
            case ShutdownNoticeKind.Due:
                return nowSeconds <= shownUntil ? NoticeTexts.Due : null;
            default:
                return null;
        }
    }
}
