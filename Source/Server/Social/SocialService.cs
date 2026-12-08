using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Social;

/// <summary>
/// The social service of a standalone server: what a colony's machines report (a big threat, a fallen colonist) and
/// what the friends are told. It only changes memory and sends chat lines; each send to another player is guarded, so
/// a broken link cannot throw out of a chat packet handler. Later social tasks add their handlers here. The server
/// never simulates: the reports come from the clients, and the colony id is always the sender's own faction id.
/// </summary>
public sealed class SocialService
{
    private readonly MultiplayerServer server;

    public SocialService(MultiplayerServer server, JournalStore journal, ReportGate gate)
    {
        this.server = server;
        Journal = journal;
        Gate = gate;
    }

    public JournalStore Journal { get; }
    public ReportGate Gate { get; }

    /// <summary>Seconds counted by OnSecond, the clock of the report limits.</summary>
    public long Seconds { get; private set; }

    private readonly List<SmallTomlStore> stores = [];

    /// <summary>A store of a social file: counted down every second and flushed at stop.</summary>
    public void AddStore(SmallTomlStore store) => stores.Add(store);

    public void OnSecond()
    {
        Seconds++;
        SendDueReminders();
        Chronicle?.OnSecond();
        foreach (var store in stores) store.OnSecond();
    }

    /// <summary>Flushes the stores of the social tasks.</summary>
    public void Flush()
    {
        if (Chronicle != null)
        {
            Chronicle.Drain();
            if (Chronicle.HasData) File?.MarkDirty();
        }

        foreach (var store in stores) store.Flush();
    }

    /// <summary>The Discord links, or null on a server whose module did not load them.</summary>
    public DiscordLinks? Links { get; set; }

    /// <summary>
    /// The Discord ids to ping for an event that carries a <see cref="MentionList"/>, at most ten, or null. Called by the
    /// webhook sink on the server thread; the ids travel in the queued message only.
    /// </summary>
    public IReadOnlyList<string>? Mentions(ServerEvent e)
    {
        if (e.Attachment is not MentionList list || Links == null) return null;
        var ids = new List<string>();
        foreach (var key in list.AccountKeys)
            if (ids.Count < 10 && Links.IdOf(key) is { } id && !ids.Contains(id))
                ids.Add(id);
        return ids.Count == 0 ? null : ids;
    }

    /// <summary>The shared file of the play dates, the board and the chronicle.</summary>
    public SocialFile? File { get; set; }

    /// <summary>The open play dates.</summary>
    public PlanStore? Plans { get; set; }

    /// <summary>The request and offer board, and the part of the server that words it.</summary>
    public BoardStore? Board { get; set; }

    public BoardService? BoardInfo { get; set; }

    /// <summary>
    /// The rows of the summary page for a viewer (kind 3): first the world row (f0 = "world", f1 = rollbacks since, f2 = "1"
    /// when the mod list changed, f3 = the new build or empty), then one row per colony with members (f0 = faction id, f1 =
    /// label, f2 = "1" online, f3 = seconds since last seen or "-1", f4 = joins since, f5 = "distress calls|last kind"). The
    /// world row comes first so that the page cap of 64 rows never cuts it. A viewer with no previous visit gets no rows.
    /// </summary>
    public IReadOnlyList<PageRow> SummaryRows(ServerPlayer viewer)
    {
        var notes = Modules.NotesModule.For(server);
        var since = notes?.AwaySince(viewer);
        if (notes == null || since == null) return [];

        var colonies = new List<ColonyInput>();
        var memory = server.factionMemory;
        if (memory != null)
            foreach (var id in memory.FactionIds.OrderBy(i => i))
            {
                var members = memory.MembersOf(id);
                if (members.Count == 0) continue;
                colonies.Add(new ColonyInput(id, ColonyLabel.Of(server, id).Lead,
                    members.Select(k => (k, ColonyLabel.DisplayName(server, k))).ToList()));
            }

        var now = server.UtcNow();
        var online = server.PlayingPlayers.Select(MailboxService.KeyOf).ToHashSet();
        // The page holds 64 rows: the world row and at most 63 colonies, so no row is cut by the packet.
        var result = ColonySummaries.Build(notes.Store.Accounts, notes.Journal.Entries,
            colonies.Take(ServerPagePacket.MaxRows - 1).ToList(), Board?.Lines ?? [], online,
            since, now);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var rows = new List<PageRow>
        {
            new("world", result.World.RolledBack.Count.ToString(inv), result.World.ModsChanged ? "1" : "0",
                result.World.NewBuild ?? "")
        };
        foreach (var c in result.Colonies)
            rows.Add(new PageRow(c.FactionId.ToString(inv), PlayerText.Show(c.Label), c.OnlineNow ? "1" : "0",
                c.OnlineNow || c.LastSeenUtc == null ? "-1" : ((long)Math.Max(0, (now - c.LastSeenUtc.Value).TotalSeconds)).ToString(inv),
                c.JoinsSince.ToString(inv), c.DistressSince.ToString(inv) + "|" + c.LastDistressKind));
        return rows;
    }

    /// <summary>The weekly chronicle: its counters, its schedule and its page.</summary>
    public ChronicleService? Chronicle { get; set; }

    /// <summary>What a player reads at join, after the [Back] lines: the play dates, then the board line.</summary>
    public void SendJoinLines(ServerPlayer player)
    {
        SendPlans(player);
        if (BoardInfo?.JoinLine(player) is { } line) SendGuarded(player, line);
    }

    /// <summary>
    /// At join, after the [Back] lines: the open play dates that have not started, at most three, each with the unanswered
    /// sentence for a viewer who has not answered. Raw, because the note and the names are player text.
    /// </summary>
    public void SendPlans(ServerPlayer player)
    {
        if (Plans == null) return;
        var now = server.UtcNow();
        var key = MailboxService.KeyOf(player);
        foreach (var plan in Plans.Open.Where(p => p.StartUtc > now).Take(3))
            SendGuarded(player, PlanTexts.JoinLine(now, plan.StartUtc, plan.Note, plan.NamesWith(PlanAnswer.In),
                plan.AnswerOf(key) == PlanAnswer.Unanswered));
    }

    /// <summary>
    /// Once a second: the hour and the start reminders (each once, the flag is saved), and the removal of plans that started
    /// six hours ago. The line goes to every player who is playing; the event is raised for Discord.
    /// </summary>
    private void SendDueReminders()
    {
        if (Plans == null) return;
        var now = server.UtcNow();
        var sentAny = false;
        foreach (var plan in Plans.Open)
        {
            var due = PlanRules.ReminderDue(plan, now);
            if (due == ReminderKind.None) continue;

            PlanRules.MarkSent(plan, due);
            Plans.Changed();
            sentAny = true;
            var names = plan.NamesWith(PlanAnswer.In);
            var starting = due == ReminderKind.Start;
            var line = starting ? PlanTexts.StartReminder(plan.Note, names) : PlanTexts.HourReminder(plan.Note, names);
            foreach (var player in server.PlayingIngamePlayers.ToList()) SendGuarded(player, line);
            // The friends who answered in and have an approved link are pinged on Discord: the event carries their account
            // keys, and the webhook sink turns them into ids (at most ten). The others get no ping.
            var inKeys = plan.Responses.Where(r => r.Answer == PlanAnswer.In).Select(r => r.Key).ToList();
            server.events.Raise("plan.reminder", PlanTexts.ReminderEvent(plan.StartUtc, plan.Note, starting),
                data: new Dictionary<string, string> { ["when"] = EventText.Utc(plan.StartUtc), ["kind"] = starting ? "start" : "hour" },
                attachment: new MentionList(inKeys));
        }

        // The flag is saved at once, so a crash within the next ten seconds does not repeat a reminder.
        if (sentAny) File?.Store.Flush();

        Plans.Prune(now);
    }

    /// <summary>True when the player has a colony of its own: not a spectator.</summary>
    public bool HasColony(ServerPlayer player) =>
        server.worldData != null && player.FactionId != server.worldData.spectatorFactionId;

    /// <summary>
    /// Handles one report of a player. kind and tick come from the line the client sent; tick is null for a typed
    /// call. The verdict tells the caller what to reply to a typed call. An automatic call never replies.
    /// </summary>
    public ReportVerdict Report(ServerPlayer sender, ColonyReportKind kind, int? tick)
    {
        var verdict = Gate.Report(sender.FactionId, kind, tick);
        // A new key of a colony whose sit is on counts for the owner's summary. A typed call has no key and is never counted,
        // as the chronicle does not count it, so a sitter cannot make the counts up by typing.
        if (verdict != ReportVerdict.Duplicate && tick != null)
            server.sitters?.NoteReport(sender.FactionId, kind);
        if (verdict != ReportVerdict.Announce) return verdict;

        var label = ColonyLabel.Of(server, sender.FactionId);
        var manual = tick == null;
        var line = manual ? SocialTexts.DistressManual(label.Lead) : SocialTexts.DistressLine(label.Lead, kind);
        foreach (var player in server.PlayingIngamePlayers.Where(p => p != sender && p.FactionId != sender.FactionId).ToList())
            SendGuarded(player, line);

        var word = manual ? "manual" : ColonyReportKinds.Word(kind);
        Journal.Add("distress", label.Lead, word);
        server.events.Raise("distress.called",
            manual ? SocialTexts.DistressManualEvent(label.Lead) : SocialTexts.DistressEvent(label.Lead, kind),
            data: new Dictionary<string, string> { ["colony"] = label.Lead, ["kind"] = word });
        return verdict;
    }

    /// <summary>One raw line to another player. A send that throws is logged by type; the player stays on.</summary>
    private static void SendGuarded(ServerPlayer player, string line)
    {
        try
        {
            player.SendRawMsg(line);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Social: could not send to {player.Username}: {e.GetType().Name}.");
        }
    }
}
