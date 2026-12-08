using System;

namespace Multiplayer.Common.Social;

/// <summary>The pure rules of the line under a server's name: where to probe and what an answer says. Client side use.</summary>
public static class GlanceRules
{
    /// <summary>
    /// The host and port of an address the player typed or the game saved: <c>host</c>, <c>host:port</c>, <c>[v6]</c>,
    /// <c>[v6]:port</c>, a bare IPv6 address, each with an optional <c>lnl:</c> prefix. A Steam target, an empty text, a
    /// text with a space or control character and a port outside 1 to 65535 give false. No name lookup here.
    /// </summary>
    public static bool TryParseTarget(string? text, out string host, out int port)
    {
        host = "";
        port = MultiplayerServer.DefaultPort;
        if (text == null) return false;

        var rest = text.Trim();
        if (rest.StartsWith("steam:", StringComparison.Ordinal)) return false;
        var isLnl = rest.StartsWith("lnl:", StringComparison.Ordinal);
        if (isLnl) rest = rest.Substring(4);
        if (rest.Length == 0 || rest.Length > 255) return false;
        foreach (var c in rest)
            if (c <= ' ' || c > '~')
                return false;

        // The unbracketed IPv6 text that 0.1.2 saved ("2001:db8::1:5100"): the address and port the join reads.
        if (isLnl && rest[0] != '[' && rest.IndexOf(':') != rest.LastIndexOf(':') &&
            LnlAddress.TryParse(rest, MultiplayerServer.DefaultPort, out var lnlHost, out var lnlPort))
        {
            host = lnlHost;
            port = lnlPort;
            return true;
        }

        string hostPart;
        string? portPart = null;
        if (rest[0] == '[')
        {
            var close = rest.IndexOf(']');
            if (close < 2) return false;
            hostPart = rest.Substring(1, close - 1);
            var tail = rest.Substring(close + 1);
            if (tail.Length > 0)
            {
                if (tail[0] != ':' || tail.Length == 1) return false;
                portPart = tail.Substring(1);
            }

            if (!LnlAddress.IsIPv6Literal(hostPart)) return false;
        }
        else
        {
            var first = rest.IndexOf(':');
            if (first < 0) hostPart = rest;
            else if (first != rest.LastIndexOf(':'))
            {
                // More than one colon without brackets: only a bare IPv6 address is allowed, with the default port.
                if (!LnlAddress.IsIPv6Literal(rest)) return false;
                hostPart = rest;
            }
            else
            {
                hostPart = rest.Substring(0, first);
                portPart = rest.Substring(first + 1);
            }
        }

        if (hostPart.Length == 0) return false;
        if (portPart != null)
        {
            if (portPart.Length == 0 || portPart.Length > 5 || !int.TryParse(portPart, out var parsed) || parsed < 1 ||
                parsed > 65535)
                return false;
            port = parsed;
        }

        host = hostPart;
        return true;
    }

    /// <summary>The line for an answer, or for none (null): the server may be off, or too old to answer.</summary>
    public static string Describe(ProbeAnswer? answer, int protocol, string version)
    {
        if (answer == null) return GlanceTexts.NoAnswer;
        if (answer.State == ProbeState.Starting) return GlanceTexts.Starting;
        return StatusProbe.ReadsAsSameBuild(answer, protocol, version)
            ? GlanceTexts.Up(true, answer.Count)
            : GlanceTexts.OtherBuild(answer.Version);
    }
}
