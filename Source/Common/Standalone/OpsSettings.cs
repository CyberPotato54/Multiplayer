using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public enum WebhookFormatKind : byte { Json, Discord }

/// <summary>The [webhook], [shutdown] and [onboarding] tables of settings.toml.</summary>
public sealed class OpsSettings
{
    public const int MaxUrlLength = 500, MaxEvents = 32, MaxEventLength = 40, MaxBuildHintLength = 120;
    public const int MaxJoinPointLeadSeconds = 300, DefaultJoinPointLeadSeconds = 30;

    private static readonly Regex EventPattern = new(@"^(\*|[a-z0-9_]+(\.[a-z0-9_]+)*(\.\*)?)\z");

    public static readonly IReadOnlyList<string> DefaultWebhookEvents = Array.AsReadOnly(new[]
    {
        "server.*", "player.joined", "player.left", "joinpoint.failed", "desync.*", "shutdown.*", "rollback.*",
        "note.posted", "commandlog.failed", "commandlog.recovered", "joinpoint.stuck", "world.size",
        "mods.planned"
    });

    public static readonly OpsSettings Default = new();

    public OpsSettings(Secret? webhookUrl = null, WebhookFormatKind webhookFormat = WebhookFormatKind.Json,
        IReadOnlyList<string>? webhookEvents = null, int joinPointLeadSeconds = DefaultJoinPointLeadSeconds,
        string buildHint = "")
    {
        WebhookUrl = webhookUrl;
        WebhookFormat = webhookFormat;
        WebhookEvents = webhookEvents ?? DefaultWebhookEvents;
        JoinPointLeadSeconds = joinPointLeadSeconds;
        BuildHint = buildHint;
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
        var events = webhook.Has("events")
            ? webhook.Strings("events", MaxEvents, MaxEventLength)
            : DefaultWebhookEvents;
        var lead = shutdown.Int("joinPointLeadSeconds", DefaultJoinPointLeadSeconds, 0, MaxJoinPointLeadSeconds);
        var hint = onboarding.String("buildHint", "");

        Secret? secret = null;
        if (url.Length > MaxUrlLength) webhook.Problem("url", SettingsProblemKind.TooLong);
        else if (url.Length > 0)
        {
            if (IsAllowedWebhookUrl(url)) secret = new Secret(url);
            else webhook.Problem("url", SettingsProblemKind.ValueNotAllowed);
        }

        foreach (var entry in events)
            if (!EventPattern.IsMatch(entry))
            {
                webhook.Problem("events", SettingsProblemKind.ValueNotAllowed);
                break;
            }

        if (hint.Length > MaxBuildHintLength) onboarding.Problem("buildHint", SettingsProblemKind.TooLong);
        else
            foreach (var c in hint)
                if (c < 0x20 || c > 0x7E)
                {
                    onboarding.Problem("buildHint", SettingsProblemKind.ValueNotAllowed);
                    break;
                }

        return new OpsSettings(secret, format, events, lead, hint);
    }
}
