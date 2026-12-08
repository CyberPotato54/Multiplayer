using System;

namespace Multiplayer.Common;

/// <summary>
/// The text after "lnl:" in a join text: a host with an optional port, where an IPv6 address is written in brackets
/// ("[2001:db8::1]:5100") (v0.1.3, A585). Pure. Reading also accepts the unbracketed IPv6 text that 0.1.2 wrote.
/// <para>
/// Rules, in order. A text that starts with "[" is "[v6]" or "[v6]:port". Otherwise a text with two or more colons is read
/// as an old unbracketed IPv6 text: first the last-colon rule (an address, then ":port"), then the whole text as an address.
/// Any other text is read as 0.1.2 read it, with empty parts dropped: "host", "host:port", nothing (the default address), and
/// "host::5100" (host and port 5100, which 0.1.2 connected to). The last-colon rule is why a bare "fe80::1:2" reads as
/// address "fe80::1" with port 2: every 0.1.2 writer appended ":port" to the address, so an old saved text has to read that
/// way. The writer now always brackets, so only a hand-typed bare address meets it; "[fe80::1:2]" is the address itself.
/// A port is 1 to 65535 on every path. A host is never empty, a port or a bracket.
/// </para>
/// <para>
/// Whether a text is an IPv6 address is decided here (<see cref="IsIPv6Literal"/>), by the fork's own character and group
/// rules, not by IPAddress.TryParse: the game runs on Mono and the tests on .NET, and a scope id or a runtime quirk must not
/// move a host or a port. A scope id ("%eth0") is not accepted, as in an invite address.
/// </para>
/// </summary>
public static class LnlAddress
{
    public const string DefaultHost = "127.0.0.1";

    /// <summary>"host:port", with an IPv6 host in brackets (one already in brackets is kept).</summary>
    public static string Format(string host, int port)
    {
        var bracketed = host.StartsWith("[", StringComparison.Ordinal) || host.IndexOf(':') < 0;
        return (bracketed ? host : "[" + host + "]") + ":" + port;
    }

    /// <summary>
    /// Reads the text after "lnl:". The returned host is never bracketed. Returns false for a text that is not an address
    /// (never throws).
    /// </summary>
    public static bool TryParse(string? text, int defaultPort, out string host, out int port)
    {
        host = "";
        port = defaultPort;
        text ??= "";

        if (!text.StartsWith("[", StringComparison.Ordinal))
        {
            if (Count(text, ':') >= 2 && TryParseUnbracketed(text, defaultPort, out host, out port)) return true;
            return TryParseHostPort(text, defaultPort, out host, out port);
        }

        // "[v6]" or "[v6]:port".
        var close = text.IndexOf(']');
        if (close < 0) return false;
        var inner = text.Substring(1, close - 1);
        if (!IsIPv6Literal(inner)) return false;

        var tail = text.Substring(close + 1);
        if (tail.Length == 0)
        {
            host = inner;
            return true;
        }

        if (tail[0] != ':' || !TryPort(tail.Substring(1), out var bracketPort)) return false;
        host = inner;
        port = bracketPort;
        return true;
    }

    // 0.1.2's reading (empty parts dropped), kept for every host and IPv4 text and for "host::5100".
    private static bool TryParseHostPort(string text, int defaultPort, out string host, out int port)
    {
        host = "";
        port = defaultPort;
        var split = text.Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (split.Length == 0)
        {
            host = DefaultHost;
            return true;
        }

        // A leading colon means the first part is not the host (":30502" would read as host "30502").
        if (text[0] == ':' || split.Length > 2 || split[0].IndexOfAny(new[] { '[', ']' }) >= 0) return false;
        if (split.Length == 2)
        {
            if (!TryPort(split[1], out var plain)) return false;
            port = plain;
        }

        host = split[0];
        return true;
    }

    // Two or more colons and no bracket. The last-colon rule first, because every writer of 0.1.2 appended ":port".
    private static bool TryParseUnbracketed(string text, int defaultPort, out string host, out int port)
    {
        host = "";
        port = defaultPort;

        var last = text.LastIndexOf(':');
        var head = text.Substring(0, last);
        if (IsIPv6Literal(head) && TryPort(text.Substring(last + 1), out var parsed))
        {
            host = head;
            port = parsed;
            return true;
        }

        if (!IsIPv6Literal(text)) return false;
        host = text;
        return true;
    }

    /// <summary>
    /// Whether the text is an IPv6 address (no brackets, no scope id): at most one "::", groups of 1 to 4 hex digits, an
    /// optional dotted IPv4 tail that counts as two groups, eight groups in all or fewer with "::". Pure; the same on every
    /// runtime.
    /// </summary>
    public static bool IsIPv6Literal(string? text)
    {
        if (text == null || text.Length < 2 || text.Length > 45) return false;
        foreach (var c in text)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == ':' || c == '.'))
                return false;

        var gap = text.IndexOf("::", StringComparison.Ordinal);
        if (gap >= 0 && text.IndexOf("::", gap + 1, StringComparison.Ordinal) >= 0) return false;

        var head = gap >= 0 ? text.Substring(0, gap) : text;
        var tail = gap >= 0 ? text.Substring(gap + 2) : "";
        // A dotted IPv4 tail may only end the whole address: the part after "::", or the whole text when there is no "::".
        if (!CountGroups(head, gap < 0, out var headGroups)) return false;
        if (!CountGroups(tail, true, out var tailGroups)) return false;

        var total = headGroups + tailGroups;
        return gap >= 0 ? total <= 7 : total == 8;
    }

    // Groups of one part of the address. allowIPv4Tail: the last group may be a dotted quad, which counts as two.
    private static bool CountGroups(string part, bool allowIPv4Tail, out int groups)
    {
        groups = 0;
        if (part.Length == 0) return true;

        var pieces = part.Split(':');
        for (var i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            if (piece.Length == 0) return false;
            if (piece.IndexOf('.') >= 0)
            {
                if (!allowIPv4Tail || i != pieces.Length - 1 || !IsQuad(piece)) return false;
                groups += 2;
                continue;
            }

            if (piece.Length > 4) return false;
            groups++;
        }

        return true;
    }

    private static bool IsQuad(string text)
    {
        var parts = text.Split('.');
        if (parts.Length != 4) return false;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part.Length > 3 || (part.Length > 1 && part[0] == '0')) return false;
            var value = 0;
            foreach (var c in part)
            {
                if (c < '0' || c > '9') return false;
                value = value * 10 + (c - '0');
            }

            if (value > 255) return false;
        }

        return true;
    }

    private static bool TryPort(string text, out int port)
    {
        port = 0;
        if (text.Length == 0 || text.Length > 5) return false;
        foreach (var c in text)
            if (c < '0' || c > '9') return false;
        return int.TryParse(text, out port) && port >= 1 && port <= 65535;
    }

    private static int Count(string text, char c)
    {
        var n = 0;
        foreach (var x in text)
            if (x == c) n++;
        return n;
    }
}
