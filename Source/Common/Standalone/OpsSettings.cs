using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public enum WebhookFormatKind : byte { Json, Discord }

/// <summary>The [webhook], [shutdown] and [onboarding] tables of settings.toml.</summary>
public sealed class OpsSettings
{
    public const int MaxUrlLength = 500, MaxEvents = 32, MaxEventLength = 40, MaxBuildHintLength = 120, MaxPublicAddressLength = 255;
    public const int MaxJoinPointLeadSeconds = 300, DefaultJoinPointLeadSeconds = 30;

    private static readonly Regex EventPattern = new(@"^(\*|[a-z0-9_]+(\.[a-z0-9_]+)*(\.\*)?)\z");

    // rollback.kept is not here: a heal keeps a generation before every reload, and that would ping Discord each time.
    public static readonly IReadOnlyList<string> DefaultWebhookEvents = Array.AsReadOnly(new[]
    {
        "server.*", "player.joined", "player.left", "joinpoint.failed", "desync.*", "shutdown.*", "rollback.requested",
        "rollback.applied", "rollback.refused",
        "note.posted", "commandlog.failed", "commandlog.recovered", "joinpoint.stuck", "world.size",
        "mods.planned", "knock.sent", "plan.*"
    });

    public static readonly OpsSettings Default = new();

    public OpsSettings(Secret? webhookUrl = null, WebhookFormatKind webhookFormat = WebhookFormatKind.Json,
        IReadOnlyList<string>? webhookEvents = null, int joinPointLeadSeconds = DefaultJoinPointLeadSeconds,
        string buildHint = "", string publicAddress = "")
    {
        WebhookUrl = webhookUrl;
        WebhookFormat = webhookFormat;
        WebhookEvents = webhookEvents ?? DefaultWebhookEvents;
        JoinPointLeadSeconds = joinPointLeadSeconds;
        BuildHint = buildHint;
        PublicAddress = publicAddress;
        WebhookHost = webhookUrl != null && Uri.TryCreate(webhookUrl.Reveal(), UriKind.Absolute, out var uri)
            ? uri.Host
            : null;
    }

    /// <summary>Null means the webhook is off.</summary>
    public Secret? WebhookUrl { get; }

    public string? WebhookHost { get; }
    public WebhookFormatKind WebhookFormat { get; }
    public IReadOnlyList<string> WebhookEvents { get; }
    public int JoinPointLeadSeconds { get; }
    public string BuildHint { get; }

    /// <summary>The address friends use to reach the server, for the invite line. Empty means none. No secret.</summary>
    public string PublicAddress { get; }

    /// <summary>webhook.test always passes; "*" matches all; "p.*" matches the prefix "p."; else the kinds are equal.</summary>
    public bool WantsEvent(string kind)
    {
        if (kind == "webhook.test") return true;
        foreach (var entry in WebhookEvents)
        {
            if (entry == "*") return true;
            if (entry.EndsWith(".*", StringComparison.Ordinal))
            {
                if (kind.StartsWith(entry.Substring(0, entry.Length - 1), StringComparison.Ordinal)) return true;
            }
            else if (entry == kind) return true;
        }

        return false;
    }

    /// <summary>https, or http for localhost and loopback and private IP literals. No name lookup.</summary>
    public static bool IsAllowedWebhookUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        if (uri.Scheme != Uri.UriSchemeHttp) return false;
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;

        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168);
    }

    private static void CheckPatterns(TableReader table, string key, IReadOnlyList<string> entries)
    {
        foreach (var entry in entries)
            if (!EventPattern.IsMatch(entry))
            {
                table.Problem(key, SettingsProblemKind.ValueNotAllowed);
                return;
            }
    }

    /// <summary>The base list, then each entry of add that is not there yet, then every entry that remove names.</summary>
    internal static IReadOnlyList<string> Combine(IReadOnlyList<string> baseList, IReadOnlyList<string> add,
        IReadOnlyList<string> remove)
    {
        if (add.Count == 0 && remove.Count == 0) return baseList;
        var result = new List<string>(baseList);
        foreach (var entry in add)
            if (!result.Contains(entry)) result.Add(entry);
        result.RemoveAll(entry => remove.Contains(entry));
        return result;
    }

    /// <summary>
    /// Splits the key's value into the address (no brackets) and an optional port. The forms: host, host:port, ipv4,
    /// ipv4:port, [ipv6], [ipv6]:port. The address rules are InviteLine.IsValidAddress; a port is 1 to 65535.
    /// </summary>
    public static bool TryParsePublicAddress(string text, out string address, out int? port)
    {
        address = "";
        port = null;
        string rest;
        if (text.StartsWith("[", StringComparison.Ordinal))
        {
            var close = text.IndexOf(']');
            if (close < 0) return false;
            address = text.Substring(1, close - 1);
            rest = text.Substring(close + 1);
            if (rest.Length > 0 && rest[0] != ':') return false;
            if (rest.Length > 0)
            {
                rest = rest.Substring(1);
                if (rest.Length == 0) return false; // a colon with no port
            }
            if (address.IndexOf(':') < 0) return false; // brackets are for IPv6 only
            if (rest.Length == 0) return InviteLine.IsValidAddress(address);
        }
        else
        {
            var colon = text.IndexOf(':');
            if (colon < 0)
            {
                address = text;
                return InviteLine.IsValidAddress(address);
            }

            if (text.IndexOf(':', colon + 1) >= 0) return false; // a bare IPv6 literal needs brackets
            address = text.Substring(0, colon);
            rest = text.Substring(colon + 1);
        }

        if (rest.Length == 0 || rest.Length > 5 || rest[0] == '0') return false; // no leading zero
        foreach (var c in rest)
            if (c < '0' || c > '9') return false;
        var value = int.Parse(rest);
        if (value < 1 || value > 65535) return false;
        port = value;
        return InviteLine.IsValidAddress(address);
    }

    /// <summary>
    /// Returns Default itself when none of the tables webhook, shutdown and onboarding is present. Otherwise it
    /// claims all three tables and builds an instance.
    /// </summary>
    public static OpsSettings Read(TomlTables t)
    {
        if (!t.HasTable("webhook") && !t.HasTable("shutdown") && !t.HasTable("onboarding")) return Default;

        var webhook = t.Table("webhook");
        var shutdown = t.Table("shutdown");
        var onboarding = t.Table("onboarding");

        var url = webhook.String("url", "");
        var format = webhook.Enum("format", WebhookFormatKind.Json);
        var explicitEvents = webhook.Has("events");
        var baseEvents = explicitEvents
            ? webhook.Strings("events", MaxEvents, MaxEventLength)
            : DefaultWebhookEvents;
        var add = webhook.Strings("eventsAdd", MaxEvents, MaxEventLength);
        var remove = webhook.Strings("eventsRemove", MaxEvents, MaxEventLength);
        var events = Combine(baseEvents, add, remove);
        var lead = shutdown.Int("joinPointLeadSeconds", DefaultJoinPointLeadSeconds, 0, MaxJoinPointLeadSeconds);
        var hint = onboarding.String("buildHint", "");
        var publicAddress = onboarding.String("publicAddress", "");

        Secret? secret = null;
        if (url.Length > MaxUrlLength) webhook.Problem("url", SettingsProblemKind.TooLong);
        else if (url.Length > 0)
        {
            if (IsAllowedWebhookUrl(url)) secret = new Secret(url);
            else webhook.Problem("url", SettingsProblemKind.ValueNotAllowed);
        }

        CheckPatterns(webhook, "events", explicitEvents ? baseEvents : Array.Empty<string>());
        CheckPatterns(webhook, "eventsAdd", add);
        CheckPatterns(webhook, "eventsRemove", remove);
        if (events.Count > MaxEvents) webhook.Problem("eventsAdd", SettingsProblemKind.TooManyEntries);

        if (hint.Length > MaxBuildHintLength) onboarding.Problem("buildHint", SettingsProblemKind.TooLong);
        else
            foreach (var c in hint)
                if (c < 0x20 || c > 0x7E)
                {
                    onboarding.Problem("buildHint", SettingsProblemKind.ValueNotAllowed);
                    break;
                }

        if (publicAddress.Length > MaxPublicAddressLength) onboarding.Problem("publicAddress", SettingsProblemKind.TooLong);
        else if (publicAddress.Length > 0 && !TryParsePublicAddress(publicAddress, out _, out _))
            onboarding.Problem("publicAddress", SettingsProblemKind.ValueNotAllowed);

        return new OpsSettings(secret, format, events, lead, hint, publicAddress);
    }
}
