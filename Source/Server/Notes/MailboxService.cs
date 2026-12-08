using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Server.Notes;

/// <summary>
/// What the three commands do and the once-a-second delivery pass. The service only changes memory and sends chat
/// lines, and each send to another player is guarded, so a broken link cannot throw out of a chat packet handler. A
/// player is served once the world is loaded (status Playing). Every line that carries player text goes out raw, after
/// a prefix the server wrote.
/// </summary>
public sealed class MailboxService
{
    public const int PostLimit = 6, PostWindowSeconds = 600, ShownAtJoin = 5, SeenRows = 20, ListLength = 10, PruneEverySeconds = 60;

    private readonly MultiplayerServer server;
    private readonly HashSet<ServerPlayer> served = [];
    private readonly Dictionary<ServerPlayer, DateTime> awaySince = new();
    private readonly Dictionary<string, List<long>> posts = new();
    private int pruneCountdown;

    public MailboxService(MultiplayerServer server, MailboxStore store, JournalStore journal)
    {
        this.server = server;
        Store = store;
        Journal = journal;
    }

    /// <summary>
    /// The time of the previous visit of a connected player (the "since" of the colony summary), at most 30 days back, or null
    /// at a first visit or before the player was served.
    /// </summary>
    public DateTime? AwaySince(ServerPlayer player) => awaySince.TryGetValue(player, out var since) ? since : null;

    public MailboxStore Store { get; }
    public JournalStore Journal { get; }

    /// <summary>Seconds counted by OnSecond, the clock of the rate limit.</summary>
    public long Seconds { get; private set; }

    public void OnSecond()
    {
        Seconds++;
        Store.OnSecond();
        Journal.OnSecond();
        if (++pruneCountdown >= PruneEverySeconds)
        {
            pruneCountdown = 0;
            Store.Prune();
        }

        Deliver();
    }

    // ---- Journal ----

    /// <summary>
    /// Feeds the journal from the server events. This does no file work: Add and NoteLeft only change memory and mark
    /// the file for the next countdown write. The journal records also while the notes are off.
    /// </summary>
    public void OnEvent(ServerEvent e)
    {
        switch (e.Kind)
        {
            case "player.joined": Journal.Add("joined", e.Player ?? ""); break;
            case "player.left": Store.NoteLeft(e.Player ?? ""); break;
            case "server.started":
                Journal.Add("started", text: BuildCheck.Clean(e.Data.TryGetValue("build", out var build) ? build : ""));
                break;
            // Raised at the start that applied a restore (StandaloneHistory.RaiseApplied), not when one is asked for,
            // so a refused or failed rollback is never reported as done.
            case "rollback.applied":
                // NumberStyles.None rejects a negative lostTicks: a rollback that moves the world forward writes an entry with
                // no text, and its [Back] line keeps the old wording without "(... of play went back)".
                Journal.Add("rollback", text: e.Data.TryGetValue("lostTicks", out var lost) &&
                                              long.TryParse(lost, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                    ? OwnerSafetyTexts.GameSpan(ticks)
                    : "");
                break;
            case "mods.pinned": Journal.Add("mods"); break;
            case "colony.sitter_ended": MailSitSummary(e); break;
        }
    }

    // The summary of a sit: one mail from the server to every member of the colony except the sitter. The text is built from
    // the event data by SitterTexts.Mail, which cleans every name and cuts the text to the mailbox's limit; nothing the
    // sitter typed is in it. A damaged event adds nothing. With the notes and mail off nothing is added.
    private void MailSitSummary(ServerEvent e)
    {
        if (!Store.Enabled || server.factionMemory is not { } memory) return;
        if (!e.Data.TryGetValue("faction", out var factionText) ||
            !int.TryParse(factionText, NumberStyles.None, CultureInfo.InvariantCulture, out var faction)) return;

        string Get(string key) => e.Data.TryGetValue(key, out var value) ? value : "";
        int Count(string key) => int.TryParse(Get(key), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var minutes = long.TryParse(Get("minutes"), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : 0;
        SitterTexts.TryParseWire(Get("reason"), out var reason);
        var taken = Get("taken") == "1";
        // A grant that was never used is told only when it ran out. When a member, an admin or the sitter ended it, the people
        // who did it know, and a loop of grant and end must not fill the mailboxes of the others.
        if (!taken && reason != SitterEndReason.Expired) return;
        var sitter = Get("sitter");
        var by = Get("by");
        var text = SitterTexts.Mail(sitter, Get("colony"), taken, minutes, reason, by.Length == 0 ? null : by,
            Count("threats"), Count("fallen"));

        var sitterKey = Account.KeyOf(EventText.Clean(sitter, 40));
        int full = 0, notStored = 0;
        foreach (var key in memory.MembersOf(faction))
        {
            if (key == sitterKey) continue;
            // The summary has a small cap of its own beyond the unread limit, so mail from other players cannot keep it out of
            // a mailbox and summaries alone cannot grow one without bound.
            if (Store.UnreadFor(key) >= MailboxStore.MaxUnreadPerRecipient + MailboxStore.SummaryReserve)
            {
                full++;
                continue;
            }

            var mail = Store.AddMail(MailboxStore.ConsoleKey, MailboxStore.ConsoleName, key, text);
            if (mail == null)
            {
                notStored++;
                continue;
            }

            // A member who is online reads it at once, as live mail does; any other reads it at the next join.
            foreach (var player in server.PlayingPlayers.Where(p => served.Contains(p) && KeyOf(p) == key).ToList())
                if (SendGuarded(player, MailTexts.MailLiveLine(MailboxStore.ConsoleName, mail.Text)))
                    Store.MarkRead(mail);
        }

        // The owner must not miss a summary without the operator knowing: one line for the end, with the colony.
        if (full > 0) ServerLog.Log(SitterTexts.SummaryNotMailedLog(faction, full, SitterTexts.WhyMailboxFull));
        if (notStored > 0) ServerLog.Log(SitterTexts.SummaryNotMailedLog(faction, notStored, SitterTexts.WhyNotStored));
    }

    // ---- /seen ----

    public void Seen(ChatCommandContext context)
    {
        var source = context.Source;
        if (!Store.Enabled) { CommandReply.Fail(context, MailTexts.Off); return; }
        if (Store.Accounts.Count == 0) { source.SendMsg(MailTexts.NobodyJoined); return; }

        var now = server.UtcNow();
        var online = server.PlayingPlayers.Select(KeyOf).ToHashSet();
        var rows = Store.Accounts.OrderBy(a => online.Contains(a.Key) ? 0 : 1).ThenByDescending(a => a.LastSeenUtc)
            .ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
        source.SendMsg(MailTexts.SeenHeader(rows.Count));
        foreach (var a in rows.Take(SeenRows))
            source.SendRawMsg(online.Contains(a.Key)
                ? MailTexts.SeenOnline(a.Name)
                : MailTexts.SeenAway(a.Name, RelativeTime.Ago(now, a.LastSeenUtc), HistoryText.Utc(a.LastSeenUtc)));
        if (rows.Count > SeenRows) source.SendMsg(MailTexts.SeenMore(rows.Count - SeenRows));
    }

    // ---- /note ----

    public void Note(ChatCommandContext context)
    {
        var source = context.Source;
        if (!Store.Enabled) { CommandReply.Fail(context, MailTexts.Off); return; }

        var text = MailboxStore.CleanText(string.Join(" ", context.RawArgs));
        if (text.Length == 0) { CommandReply.Fail(context, MailTexts.NoteUsage); return; }
        if (OverLimit(source)) { CommandReply.Fail(context, MailTexts.RateLimited); return; }

        var (key, name) = Who(source);
        var note = Store.AddNote(key, name, text, out var droppedOwn);
        if (note == null) { CommandReply.Fail(context, MailTexts.NoteUsage); return; }

        CountPost(source);
        foreach (var player in server.PlayingPlayers.Where(served.Contains).ToList())
        {
            var account = Store.Touch(KeyOf(player), player.Username, out _);
            if (note.Id > account.NotesMark) account.NotesMark = note.Id;
            if (KeyOf(player) != key) SendGuarded(player, MailTexts.NoteLiveLine(name, note.Text));
        }

        var ops = server.standaloneSettings.Ops;
        server.events.Raise("note.posted", EventText.Clean(MailTexts.NotePostedEvent(name, note.Text), 500),
            source is ServerPlayer author ? author.Username : null);
        source.SendMsg(MailTexts.NoteLeft(droppedOwn, ops.WebhookUrl != null && ops.WantsEvent("note.posted")));
    }

    // ---- /notes ----

    public void Notes(ChatCommandContext context)
    {
        var source = context.Source;
        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";

        if (args.Count == 1 && sub is "on" or "off")
        {
            if (!IsAdmin(source)) { CommandReply.Fail(context, MailTexts.AdminOnly); return; }
            Store.SetEnabled(sub == "on");
            source.SendMsg(sub == "on" ? MailTexts.OnDone : MailTexts.OffDone);
            return;
        }

        if (!Store.Enabled) { CommandReply.Fail(context, MailTexts.Off); return; }

        if (args.Count == 0) ListNotes(source);
        else if (sub == "remove" && args.Count == 2 && long.TryParse(args[1], out var id)) RemoveNote(context, id);
        else if (sub == "clear" && args.Count == 1) ClearNotes(context);
        else CommandReply.Fail(context, MailTexts.NotesUsage);
    }

    private void ListNotes(IChatSource source)
    {
        if (Store.Notes.Count == 0) { source.SendMsg(MailTexts.NoNotes); return; }

        var now = server.UtcNow();
        var shown = Store.Notes.TakeLast(ListLength).ToList();
        source.SendMsg(MailTexts.NotesHeader(shown.Count, Store.Notes.Count));
        foreach (var n in shown)
            source.SendRawMsg(MailTexts.NoteLine(n.Id, RelativeTime.Ago(now, n.Utc), n.AuthorName, n.Text));
    }

    private void RemoveNote(ChatCommandContext context, long id)
    {
        var note = Store.FindNote(id);
        if (note == null) { CommandReply.Fail(context, MailTexts.NoNote(id)); return; }

        var author = context.Source is ServerPlayer p && KeyOf(p) == note.AuthorKey;
        if (!author && !IsAdmin(context.Source)) { CommandReply.Fail(context, MailTexts.CannotRemove(id)); return; }

        Store.RemoveNote(id);
        context.Source.SendMsg(MailTexts.NoteRemoved(id));
    }

    private void ClearNotes(ChatCommandContext context)
    {
        if (!IsAdmin(context.Source)) { CommandReply.Fail(context, MailTexts.AdminOnly); return; }

        var count = Store.ClearNotes();
        context.Source.SendMsg(count == 0 ? MailTexts.NoNotesToRemove : MailTexts.NotesCleared(count));
    }

    // ---- /mail ----

    public void Mail(ChatCommandContext context)
    {
        var source = context.Source;
        var args = context.RawArgs;
        if (!Store.Enabled) { CommandReply.Fail(context, MailTexts.Off); return; }

        if (args.Count == 0) { ListMail(context); return; }

        var text = MailboxStore.CleanText(string.Join(" ", args.Skip(1)));
        if (args.Count < 2 || text.Length == 0) { CommandReply.Fail(context, MailTexts.MailUsage); return; }

        var target = Resolve(args[0]);
        if (target == null) { CommandReply.Fail(context, MailTexts.NoPlayer(args[0])); return; }

        var (toKey, toName) = target.Value;
        if (Store.UnreadFor(toKey) >= MailboxStore.MaxUnreadPerRecipient)
        {
            CommandReply.Fail(context, MailTexts.MailboxFull(toName));
            return;
        }

        if (OverLimit(source)) { CommandReply.Fail(context, MailTexts.RateLimited); return; }

        var (key, name) = Who(source);
        var mail = Store.AddMail(key, name, toKey, text);
        if (mail == null) { CommandReply.Fail(context, MailTexts.MailUsage); return; }

        CountPost(source);
        var delivered = false;
        foreach (var player in server.PlayingPlayers.Where(p => served.Contains(p) && KeyOf(p) == toKey).ToList())
        {
            if (!SendGuarded(player, MailTexts.MailLiveLine(name, mail.Text))) continue;
            Store.MarkRead(mail);
            delivered = true;
        }

        // The event names the two accounts and never the text: it reaches the log, the status file and Discord.
        server.events.Raise("mail.sent", EventText.Clean(MailTexts.MailSentEvent(name, toName), 500),
            source is ServerPlayer sender ? sender.Username : null);
        source.SendMsg(delivered ? MailTexts.MailSentOnline(toName) : MailTexts.MailKept(toName));
    }

    private void ListMail(ChatCommandContext context)
    {
        if (context.Source is not ServerPlayer player)
        {
            CommandReply.Fail(context, MailTexts.ConsoleHasNoMailbox);
            return;
        }

        var key = KeyOf(player);
        var mine = Store.Mails.Where(m => m.ToKey == key).ToList();
        if (mine.Count == 0) { player.SendMsg(MailTexts.NoMail); return; }

        var unread = mine.Where(m => m.Unread).OrderBy(m => m.Id).ToList();
        var shown = unread.Concat(mine.Where(m => !m.Unread).OrderByDescending(m => m.Id)).Take(ListLength).ToList();
        var now = server.UtcNow();
        player.SendMsg(MailTexts.MailListHeader(mine.Count, unread.Count));
        foreach (var m in shown)
        {
            player.SendRawMsg(MailTexts.MailJoinLine(RelativeTime.Ago(now, m.Utc), m.FromName, m.Text));
            Store.MarkRead(m);
        }
    }

    /// <summary>
    /// The account a name stands for. With accounts on: a listed account that is not banned. With accounts off: a name
    /// this server has served before, or one that is playing now.
    /// </summary>
    internal (string Key, string Name)? Resolve(string typed)
    {
        var key = Account.KeyOf(typed);
        if (server.accounts is { } registry)
        {
            return registry.Find(key) is { Banned: false } account ? (key, account.Name) : null;
        }

        if (Store.Account(key) is { } known) return (key, known.Name);
        var online = server.playerManager.Players.FirstOrDefault(p => p.hasJoined && KeyOf(p) == key);
        return online != null ? (key, online.Username) : null;
    }

    // ---- Rate limit ----

    internal bool OverLimit(IChatSource source)
    {
        if (source is not ServerPlayer player) return false;
        if (!posts.TryGetValue(KeyOf(player), out var times)) return false;
        times.RemoveAll(t => Seconds - t >= PostWindowSeconds);
        return times.Count >= PostLimit;
    }

    internal void CountPost(IChatSource source)
    {
        if (source is not ServerPlayer player) return;
        var key = KeyOf(player);
        if (!posts.TryGetValue(key, out var times)) posts[key] = times = [];
        times.Add(Seconds);
    }

    // ---- Delivery ----

    /// <summary>One raw line to another player. A send that throws is logged by type; the player stays on.</summary>
    private static bool SendGuarded(ServerPlayer player, string line)
    {
        try
        {
            player.SendRawMsg(line);
            return true;
        }
        catch (Exception e)
        {
            ServerLog.Error($"Notes: could not send to {player.Username}: {e.GetType().Name}.");
            return false;
        }
    }

    private void Deliver()
    {
        served.RemoveWhere(p => !server.playerManager.Players.Contains(p));
        foreach (var gone in awaySince.Keys.Where(p => !server.playerManager.Players.Contains(p)).ToList()) awaySince.Remove(gone);

        // While the notes are off nobody is served, so /notes on serves every player who is waiting at the next pass.
        if (!Store.Enabled) return;

        // Only players whose world is loaded: the connection is in the playing state as soon as the world is sent, and
        // a join that fails or is cancelled must leave the mail unread and the notes mark where it was.
        foreach (var player in server.PlayingIngamePlayers.ToList())
        {
            if (!served.Add(player)) continue;
            try
            {
                Serve(player);
            }
            catch (Exception e)
            {
                // The type only: a message can hold text from the store or the link. The player stays connected.
                ServerLog.Error($"Notes: could not serve {player.Username}: {e.GetType().Name}.");
            }
        }
    }

    /// <summary>What a player reads at the first pass after a join: the notes, the mail and, once, the hint.</summary>
    private void Serve(ServerPlayer player)
    {
        if (!Store.Enabled) return;

        var key = KeyOf(player);
        var before = Store.Account(key)?.LastSeenUtc;
        var account = Store.Touch(key, player.Username, out var isNew);
        var now = server.UtcNow();

        // The summary of the colonies reads from the viewer's own previous visit, kept while the player is connected: at most
        // 30 days back, and none at a first visit.
        if (before is { } previousVisit) awaySince[player] = ColonySummaries.ClampSince(previousVisit, now);
        else awaySince.Remove(player);

        var unseen = Store.Notes.Where(n => n.Id > account.NotesMark && n.AuthorKey != key).ToList();
        account.NotesMark = Math.Max(account.NotesMark, Store.LastId);
        if (unseen.Count > 0)
        {
            player.SendMsg(MailTexts.NotesSinceHeader(unseen.Count));
            foreach (var n in unseen.TakeLast(ShownAtJoin))
                player.SendRawMsg(MailTexts.NoteJoinLine(RelativeTime.Ago(now, n.Utc), n.AuthorName, n.Text));
            if (unseen.Count > ShownAtJoin) player.SendMsg(MailTexts.MoreNotes(unseen.Count - ShownAtJoin));
        }

        var unread = Store.Mails.Where(m => m.ToKey == key && m.Unread).OrderBy(m => m.Id).ToList();
        if (unread.Count > 0)
        {
            player.SendMsg(MailTexts.MailForYouHeader(unread.Count));
            foreach (var m in unread.Take(ShownAtJoin))
            {
                player.SendRawMsg(MailTexts.MailJoinLine(RelativeTime.Ago(now, m.Utc), m.FromName, m.Text));
                Store.MarkRead(m);
            }

            if (unread.Count > ShownAtJoin) player.SendMsg(MailTexts.MoreMail(unread.Count - ShownAtJoin));
        }

        if (!isNew && before is { } seen) SendDigest(player, seen, now);

        // The play dates of the friends, after the [Back] lines. The social module is found through the server, so this
        // service holds no reference to it.
        try
        {
            Modules.SocialModule.For(server)?.SendJoinLines(player);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Notes: could not send the play dates: {e.GetType().Name}.");
        }

        if (!account.HintGiven)
        {
            player.SendMsg(MailTexts.Hint);
            account.HintGiven = true;
        }

        Store.MarkDirty(MailboxStore.MarkWriteSeconds);
    }

    /// <summary>How Serve builds the welcome lines. A test replaces it to make the digest throw.</summary>
    public Func<IReadOnlyList<JournalEntry>, DateTime, DateTime, string, IReadOnlyList<(string Text, bool Raw)>>
        Digest { get; set; } = JournalDigest.Lines;

    /// <summary>The welcome lines. A failure is logged by type and never costs the hint or the join.</summary>
    private void SendDigest(ServerPlayer player, DateTime seen, DateTime now)
    {
        try
        {
            foreach (var (text, raw) in Digest(Journal.Entries, seen, now, player.Username))
            {
                if (raw) player.SendRawMsg(text);
                else player.SendMsg(text);
            }
        }
        catch (Exception e)
        {
            ServerLog.Error($"Notes: could not build the welcome lines: {e.GetType().Name}.");
        }
    }

    // ---- Who ----

    internal static string KeyOf(ServerPlayer player) => JoinPointRequestLimiter.IssuerKey(player);

    private static (string Key, string Name) Who(IChatSource source) =>
        source is ServerPlayer p ? (KeyOf(p), p.Username) : (MailboxStore.ConsoleKey, MailboxStore.ConsoleName);

    private static bool IsAdmin(IChatSource source) => CommandAuthority.Of(source) >= CommandAccess.Admin;
}
