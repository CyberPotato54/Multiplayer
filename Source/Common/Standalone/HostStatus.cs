using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Multiplayer.Common;

/// <summary>
/// What the Ops runtime knows and the common code does not: the start of the run, the last join point and the
/// webhook's host and last result. The webhook url never reaches this record.
/// </summary>
public sealed record HostStatusExtras(DateTime StartedUtc, DateTime? LastJoinPointUtc, string? WebhookHost,
    string WebhookLast);

/// <summary>
/// The values of the status command, gathered once. Booleans, counts, numbers and texts for the host to read. No
/// field holds a password, a verifier, a hash, the server secret, a saved key or the webhook url. Unknown names the
/// host-only values that failed to read.
/// </summary>
public sealed record HostStatusFacts(
    bool Running, bool WorldLoaded, int Maps, string JoinPointText, int GameTick, int NetTimer, int WorkTicks,
    int Connected, int Joined, int Playing,
    string Build, int Protocol, TimeSpan? Uptime, TimeSpan? JoinPointAge, string PinText, string? PlannedLine,
    int? AccountsWithoutPassword, int HistoryCount, long HistoryMiB, int BudgetMiB, DateTime? NewestUtc,
    int DesyncIncidents, string? WebhookText, long? FreeMiB, IReadOnlyList<string> Attention,
    IReadOnlyList<string> Unknown);

/// <summary>The one-screen status of a standalone server: the four base lines, the host block and the JSON line.</summary>
public static class HostStatus
{
    public const string PinOffAttention =
        "pin is \"Off\" with accounts on, so the first join after each start must be an admin's. " +
        "See \"After a mod update\" in docs/hosting-unraid.md.";
    public const string TwoAutosavesAttention =
        "two autosaves are on. See \"The server's autosave\" in docs/hosting-unraid.md.";
    public const string ServerPasswordAttention =
        "the server password is still set and every listed player has a password. " +
        "See \"The server password's life\" in docs/hosting-unraid.md.";

    /// <summary>
    /// The four base values only. It touches no history, account, pin, planned list, free space or extras, so the plain
    /// status command cannot fail on them. The host-only values hold their empty defaults.
    /// </summary>
    public static HostStatusFacts GatherBase(MultiplayerServer server)
    {
        var world = server.worldData;
        var joinPoint = world.CreatingJoinPoint
            ? "creating"
            : world.lastJoinPointAtTick >= 0 ? $"last at tick {world.lastJoinPointAtTick}" : "never";
        return new HostStatusFacts(
            server.running, world.savedGame != null, world.mapData.Count, joinPoint, server.gameTimer, server.NetTimer,
            server.workTicks, server.playerManager.Players.Count, server.JoinedPlayers.Count(),
            server.PlayingPlayers.Count(),
            MpVersion.Version, MpVersion.Protocol, null, null, "off", null, null, 0, 0, 0, null, 0, null, null, [], []);
    }

    /// <summary>
    /// Runs on the server thread. It reads values only; the free space is the one call to the file system. A host-only
    /// value that fails to read is named in Unknown and the rest still answers.
    /// </summary>
    public static HostStatusFacts Gather(MultiplayerServer server)
    {
        var f = GatherBase(server);
        var unknown = new List<string>();
        T Read<T>(string key, Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception)
            {
                if (!unknown.Contains(key)) unknown.Add(key);
                return fallback;
            }
        }

        var now = server.UtcNow();
        var history = Read("settings", () => HistorySettings.Of(server), null!);
        var accountsOn = Read("accounts", () => server.standaloneSettings.Identity.Accounts, false);
        var pinOn = history != null && history.Mods.Pin == PinMode.On && !server.BootstrapMode;

        var pinText = Read("pin", () =>
        {
            var pin = server.modPin;
            if (!pinOn) return "off";
            if (pin is { Pinned: true, WaitsForAdmin: false, PinnedUtc: { } pinnedUtc })
                return $"pinned by {HistoryText.Clean(RejoinTarget.StripTags(pin.PinnedBy))} on {HistoryText.Utc(pinnedUtc)}";
            return "waits for an admin's first join";
        }, "off");

        int? withoutPassword = null;
        var everyoneHasOne = false;
        if (accountsOn)
            Read("accounts", () =>
            {
                if (server.accounts is not { } registry) return 0;
                var all = registry.All;
                withoutPassword = all.Count(a => !a.Banned && !a.HasPassword);
                everyoneHasOne = all.Any(a => !a.Banned) && withoutPassword == 0;
                return 0;
            }, 0);

        var generations = Read<IReadOnlyList<GenerationInfo>>("history", () => server.history?.List() ?? [], []);
        var freeBytes = Read("free", () => server.history?.ReadFreeBytes(), null);
        var extras = Read("extras", () => server.hostStatusExtras?.Invoke(), null);
        var planned = Read("planned", () => server.plannedMods?.StatusLines().FirstOrDefault(), null);
        var incidents = Read("desync", () => server.evidence?.Incidents.Count ?? 0, 0);

        var attention = new List<string>();
        if (history != null)
        {
            if (history.Mods.Pin == PinMode.Off && accountsOn && !server.BootstrapMode)
                attention.Add(PinOffAttention);
            if (Read("autosave", () => history.AutosaveWarning(server.settings.autosaveInterval), null) != null)
                attention.Add(TwoAutosavesAttention);
        }
        if (accountsOn && server.serverVerifier != null && everyoneHasOne)
            attention.Add(ServerPasswordAttention);

        if (unknown.Contains("extras")) unknown.AddRange(["uptime", "joinPoint", "webhook"]);
        string? webhook = extras?.WebhookHost is { } host && extras.WebhookLast != "off"
            ? $"{HistoryText.Clean(host)}, last {extras.WebhookLast}"
            : null;

        return f with
        {
            Uptime = extras == null ? null : AtLeastZero(now - extras.StartedUtc),
            JoinPointAge = extras?.LastJoinPointUtc is { } at ? AtLeastZero(now - at) : null,
            PinText = pinText,
            PlannedLine = planned,
            AccountsWithoutPassword = withoutPassword,
            HistoryCount = generations.Count,
            HistoryMiB = HistoryText.MiBRound(generations.Sum(g => g.Bytes)),
            BudgetMiB = history?.History.MaxTotalMiB ?? 0,
            NewestUtc = generations.Count == 0 ? null : generations.Max(g => g.CreatedUtc),
            DesyncIncidents = incidents,
            WebhookText = webhook,
            FreeMiB = freeBytes is { } free ? free / HistoryLimits.MiB : null,
            Attention = attention,
            Unknown = unknown
        };
    }

    private static TimeSpan AtLeastZero(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    /// <summary>The four lines every source gets.</summary>
    public static IReadOnlyList<string> BaseLines(HostStatusFacts f) =>
    [
        $"Server: {(f.Running ? "running" : "stopped")}",
        $"World: {(f.WorldLoaded ? "loaded" : "not loaded")}, maps={f.Maps}, join point={f.JoinPointText}",
        $"Ticks: game={f.GameTick}, net={f.NetTimer}, work={f.WorkTicks}",
        $"Players: connected={f.Connected}, joined={f.Joined}, playing={f.Playing}"
    ];

    /// <summary>The host block, and the Attention block after it when something applies.</summary>
    public static IReadOnlyList<string> HostLines(HostStatusFacts f)
    {
        bool Unk(string key) => f.Unknown.Contains(key);
        var lines = new List<string>
        {
            f.Uptime is { } up
                ? $"Build {f.Build}, protocol {f.Protocol}. Up {Duration(up)}."
                : Unk("uptime")
                    ? $"Build {f.Build}, protocol {f.Protocol}. Up unknown."
                    : $"Build {f.Build}, protocol {f.Protocol}.",
            f.JoinPointAge is { } age ? $"Last join point: {Duration(age)} ago."
                : Unk("joinPoint") ? "Last join point: unknown." : "Last join point: none in this run.",
            Unk("pin") ? "Pin: unknown." : $"Pin: {f.PinText}.",
            Unk("planned") ? "Planned list: unknown." : f.PlannedLine ?? "Planned list: none.",
            Unk("accounts") ? "Accounts: unknown."
                : f.AccountsWithoutPassword is { } n ? $"Accounts without a password: {n}." : "Accounts: off.",
            Unk("history") || Unk("settings") ? "History: unknown."
                : f.HistoryCount == 0 || f.NewestUtc == null
                    ? "History: none."
                    : $"History: {f.HistoryCount} generations, {f.HistoryMiB} of {f.BudgetMiB} MiB, newest " +
                      $"{HistoryText.Utc(f.NewestUtc.Value)}.",
            Unk("desync") ? "Desync incidents: unknown." : $"Desync incidents: {f.DesyncIncidents}.",
            Unk("webhook") ? "Webhook: unknown." : f.WebhookText is { } w ? $"Webhook: {w}." : "Webhook: off.",
            f.FreeMiB is { } free ? $"Free space: {free} MiB." : "Free space: unknown."
        };
        if (f.Attention.Count > 0)
        {
            lines.Add("Attention:");
            lines.AddRange(f.Attention.Select(a => "- " + a));
        }
        return lines;
    }

    /// <summary>45 s, 12 min, 2 h 14 min, 3 d 4 h.</summary>
    public static string Duration(TimeSpan t)
    {
        var seconds = (long)Math.Max(0, t.TotalSeconds);
        if (seconds < 60) return $"{seconds} s";
        var minutes = seconds / 60;
        if (minutes < 60) return $"{minutes} min";
        var hours = minutes / 60;
        if (hours < 24) return $"{hours} h {minutes % 60} min";
        return $"{hours / 24} d {hours % 24} h";
    }

    /// <summary>One line of JSON with the same values. Unknown values are null.</summary>
    public static string Json(HostStatusFacts f)
    {
        bool Unk(string key) => f.Unknown.Contains(key);
        var sb = new StringBuilder("{");
        sb.Append("\"running\":").Append(Bool(f.Running));
        sb.Append(",\"world\":{\"loaded\":").Append(Bool(f.WorldLoaded)).Append(",\"maps\":").Append(Num(f.Maps))
            .Append(",\"joinPoint\":").Append(Quote(f.JoinPointText)).Append('}');
        sb.Append(",\"ticks\":{\"game\":").Append(Num(f.GameTick)).Append(",\"net\":").Append(Num(f.NetTimer))
            .Append(",\"work\":").Append(Num(f.WorkTicks)).Append('}');
        sb.Append(",\"players\":{\"connected\":").Append(Num(f.Connected)).Append(",\"joined\":").Append(Num(f.Joined))
            .Append(",\"playing\":").Append(Num(f.Playing)).Append('}');
        sb.Append(",\"build\":").Append(Quote(f.Build));
        sb.Append(",\"protocol\":").Append(Num(f.Protocol));
        sb.Append(",\"uptimeSeconds\":").Append(Seconds(f.Uptime));
        sb.Append(",\"joinPointAgeSeconds\":").Append(Seconds(f.JoinPointAge));
        sb.Append(",\"pin\":").Append(Unk("pin") ? "null" : Quote(f.PinText));
        sb.Append(",\"planned\":").Append(f.PlannedLine == null || Unk("planned") ? "null" : Quote(f.PlannedLine));
        sb.Append(",\"accountsWithoutPassword\":")
            .Append(f.AccountsWithoutPassword is { } n && !Unk("accounts") ? Num(n) : "null");
        sb.Append(",\"history\":");
        if (f.HistoryCount == 0 || f.NewestUtc == null || Unk("history") || Unk("settings")) sb.Append("null");
        else
            sb.Append("{\"generations\":").Append(Num(f.HistoryCount)).Append(",\"usedMiB\":").Append(Num(f.HistoryMiB))
                .Append(",\"budgetMiB\":").Append(Num(f.BudgetMiB)).Append(",\"newestUtc\":")
                .Append(Quote(f.NewestUtc.Value.ToUniversalTime()
                    .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))).Append('}');
        sb.Append(",\"desyncIncidents\":").Append(Unk("desync") ? "null" : Num(f.DesyncIncidents));
        sb.Append(",\"webhook\":").Append(f.WebhookText == null || Unk("webhook") ? "null" : Quote(f.WebhookText));
        sb.Append(",\"freeMiB\":").Append(f.FreeMiB is { } free ? Num(free) : "null");
        sb.Append(",\"attention\":[").Append(string.Join(",", f.Attention.Select(Quote))).Append("]}");
        return sb.ToString();
    }

    private static string Bool(bool b) => b ? "true" : "false";
    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);
    private static string Seconds(TimeSpan? t) => t is { } v ? Num((long)v.TotalSeconds) : "null";

    private static string Quote(string? text)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in text ?? "")
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}
