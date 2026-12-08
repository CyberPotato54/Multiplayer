using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Multiplayer.Common;

/// <summary>
/// The colony sitter of a standalone server (D7): the grants, the take and the end of a sit, the sitter's moves between
/// colonies, the clock of a grant and the Sitters snapshot every client holds. A sitter is not a member of the colony he
/// runs: the faction memory is never touched, so a rejoin puts him back in his own colony and no list of members or
/// invites changes. The server tells the simulation about a sit only through the Sitters command (SendSittersCommand).
/// Server thread only.
/// </summary>
public sealed class SitterService : ISitterSnapshot
{
    public const int SecondsWriteEvery = 30, FeedbackSeconds = 10;

    private readonly MultiplayerServer server;
    private readonly Func<DateTime> utcNow;
    private readonly string path;

    private bool dirty;
    private bool writeFailing;
    private int writeCountdown;
    private long seconds;
    private readonly Dictionary<int, long> lastFeedback = [];
    // The pairs of the last Sitters command: the table every client holds. Empty at the start, as the clients' tables are.
    private IReadOnlyList<(int PlayerId, int FactionId)> lastSent = [];

    public SitterService(MultiplayerServer server, SitterTable table, Func<DateTime> utcNow, string savedDir)
    {
        this.server = server;
        Table = table;
        this.utcNow = utcNow;
        path = Path.Combine(savedDir, SitterTable.FileName);
    }

    public SitterTable Table { get; private set; }

    private LagSettings Settings => LagSettings.Of(server);

    private FactionMemory? Memory => server.factionMemory;

    private bool HoldOn => server.offlinePolicy is { Active: true } && Settings.HoldMaps;

    private bool Owned => Memory is { Mode: FactionMemoryMode.Owned };

    private int Spectators => server.worldData.spectatorFactionId;

    // ---- File ----

    /// <summary>
    /// Reads Saved/sitters.toml. A missing file is an empty table; a file that does not parse is set aside as
    /// sitters.toml.bad and the table starts empty.
    /// </summary>
    public static SitterService Load(MultiplayerServer server, string savedDir, Func<DateTime> utcNow)
    {
        var file = Path.Combine(savedDir, SitterTable.FileName);
        var table = new SitterTable();
        if (File.Exists(file))
        {
            try
            {
                table = SitterTable.Parse(File.ReadAllText(file));
            }
            catch (FormatException e)
            {
                table = new SitterTable();
                SetAside(file, e.Message);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                ServerLog.Error(SitterTexts.ReadFailedLog(e.Message));
            }
        }

        var service = new SitterService(server, table, utcNow, savedDir);
        if (table.Count > 0)
            ServerLog.Log(SitterTexts.LoadedLog(table.Count));
        return service;
    }

    private static void SetAside(string file, string problem)
    {
        try
        {
            var bad = file + ".bad";
            if (File.Exists(bad)) File.Delete(bad);
            File.Move(file, bad);
            ServerLog.Error(SitterTexts.SetAsideLog(problem));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            ServerLog.Error(SitterTexts.NotSetAsideLog(problem, e.Message));
        }
    }

    private void WriteNow(bool final = false)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteText(path, Table.ToText(), durable: true);
            dirty = false;
            writeCountdown = 0;
            if (writeFailing)
            {
                writeFailing = false;
                ServerLog.Log(SitterTexts.SavedAgainLog);
            }
        }
        catch (Exception e)
        {
            var reason = e is IOException || e is UnauthorizedAccessException ? e.Message : e.GetType().Name;
            if (final || !writeFailing)
                ServerLog.Error(SitterTexts.SaveFailedLog(reason));
            writeFailing = true;
            dirty = true;
            writeCountdown = SecondsWriteEvery;
        }
    }

    /// <summary>Writes a pending change; the stop calls it.</summary>
    public void Flush()
    {
        if (dirty) WriteNow(final: true);
    }

    // ---- What the seam and the snapshot read ----

    private SitterGrant? SittingGrant(ServerPlayer p)
    {
        if (Table.Count == 0 || p.Identity == null) return null;
        var grant = Table.ForSitter(p.Identity.Key);
        return grant != null && grant.IsActive(utcNow()) && p.FactionId == grant.Faction ? grant : null;
    }

    /// <summary>
    /// True while the player's grant is running and he is in the faction it names. This is what
    /// OfflinePolicy.IsMemberOf reads; a player with no grant gets false at once.
    /// </summary>
    public bool IsSitting(ServerPlayer p) => SittingGrant(p) != null;

    /// <summary>The faction the player sits, or null.</summary>
    public int? SittingFaction(ServerPlayer p) => SittingGrant(p)?.Faction;

    public IReadOnlyList<(int PlayerId, int FactionId)> SittingPairs() =>
        Table.Count == 0
            ? []
            : server.playerManager.Players.Where(p => p.hasJoined && SittingGrant(p) != null)
                .Select(p => (p.id, p.FactionId)).OrderBy(p => p.id).ToList();

    /// <summary>Records the pairs of a Sitters command the server has just sent (PlayerManager.SendSittersCommand).</summary>
    public void NoteSent(IReadOnlyList<(int PlayerId, int FactionId)> pairs) => lastSent = pairs;

    /// <summary>
    /// Sends the Sitters command again when SittingPairs differs from what the clients hold, so the table always equals the
    /// server's state. Every route that changes a player's faction calls it in the turn of the change, and the poll calls it
    /// once a second as a safety net.
    /// </summary>
    public void SendTableIfChanged()
    {
        if (Table.Count == 0 && lastSent.Count == 0) return;
        // Inside EndGrantsDue each ended grant would send a table of its own: the pass sends one at its end.
        if (endingDue) return;
        // A grant whose time is up has no sitter in the table, but the server still holds him in the colony until the grant
        // ends. End it first, so the table never leaves a player in the colony without it.
        EndGrantsDue();
        if (!SittingPairs().SequenceEqual(lastSent)) server.playerManager.SendSittersCommand();
    }

    private bool endingDue;

    // Ends the grants whose time is up, as the poll would. The other reasons, and the seconds count, stay with ProcessGrants.
    // EndGrant sends the table, which comes back here, so a guard keeps it to one pass.
    public void EndGrantsDue()
    {
        if (endingDue || Table.Count == 0 || !PolicyStateKnown || Memory is not { } memory) return;

        var now = utcNow();
        var due = Table.Grants.Where(g => !g.IsActive(now)).ToList();
        if (due.Count == 0) return;

        endingDue = true;
        try
        {
            foreach (var grant in due)
            {
                if (Table.ForFaction(grant.Faction) != grant || memory.IsMember(grant.Sitter, grant.Faction)) continue;

                var reason = SitterRules.EndDue(grant, now, memory.MembersOf(grant.Faction).Count > 0,
                    server.offlinePolicy?.Owners.MapsOf(grant.Faction).Count > 0, false, false);
                if (reason is { } why) EndGrant(grant, why, null, tellSitter: true);
            }
        }
        finally
        {
            endingDue = false;
        }
    }

    /// <summary>
    /// A player's faction was assigned (the faction window, an admin's move, /faction, a join). A sitter who has left the
    /// colony his grant names takes his votes out of its clocks, and the table is sent again when it changed.
    /// </summary>
    public void OnFactionChanged(ServerPlayer p, int oldFaction)
    {
        if (Table.Count > 0 && p.Identity is { } identity && Table.ForSitter(identity.Key) is { TakenUtc: not null } grant &&
            oldFaction == grant.Faction && p.FactionId != grant.Faction)
            p.ResetTimeVotes();
        SendTableIfChanged();
    }

    /// <summary>
    /// True when the account has a grant that names this colony and runs now, and is no member of it. The self move of
    /// the faction window asks it before anything else.
    /// </summary>
    public bool HasGrantFor(string key, int factionId) =>
        Table.ForSitter(key) is { } g && g.Faction == factionId && g.IsActive(utcNow()) &&
        Memory?.IsMember(key, factionId) != true;

    /// <summary>A member of the colony who is in the game, not counting a sitter. The colony is present, so it is not away.</summary>
    private bool MemberInGame(int factionId) =>
        Memory is { } memory && server.playerManager.Players.Any(p =>
            p.hasJoined && p.Identity != null && memory.IsMember(p.Identity.Key, factionId) && !IsSitting(p));

    private bool IsInside(SitterGrant g) =>
        server.playerManager.Players.Any(p => p.hasJoined && p.Identity?.Key == g.Sitter && SittingGrant(p) == g);

    private ServerPlayer? OnlinePlayer(string key) =>
        server.playerManager.Players.FirstOrDefault(p => p.hasJoined && p.Identity?.Key == key);

    private string Colony(int factionId) => ColonyLabel.Of(server, factionId).Colony;

    private string DisplayName(string key) => ColonyLabel.DisplayName(server, key);

    // ---- Replies ----

    private static void Fail(IChatSource source, string text)
    {
        source.SendMsg(text);
        (source as ICommandFailureSink)?.MarkFailed();
    }

    // A refusal text goes to a player at most once per FeedbackSeconds, so a player who tries in a loop is not answered in one.
    private bool ShouldAnswer(ServerPlayer p)
    {
        if (lastFeedback.TryGetValue(p.id, out var last) && seconds - last < FeedbackSeconds) return false;
        lastFeedback[p.id] = seconds;
        return true;
    }

    private bool LimitOk(IChatSource source) =>
        source is not ServerPlayer p || server.offlinePolicy == null || server.offlinePolicy.AllowTableRequest(p);

    // ---- /sitter <name> [hours] ----

    public void Grant(IChatSource source, string name, int? hours, int? factionId)
    {
        var player = source as ServerPlayer;
        var admin = CommandAuthority.Allows(CommandAccess.Admin, source);
        var max = Settings.SitterMaxHours;

        if (player != null && server.accounts != null && player.Identity is { Verified: false })
        {
            Fail(source, SitterTexts.NotLoggedIn);
            return;
        }

        var memory = Memory;
        var key = player?.Identity?.Key;
        var hasColony = memory != null && key != null && memory.FactionIds.Any(f => memory.IsMember(key, f));

        int? faction = factionId;
        if (faction == null && memory != null && key != null && player != null && player.FactionId != Spectators &&
            memory.IsMember(key, player.FactionId))
            faction = player.FactionId;

        if (max > 0 && HoldOn && Owned && faction == null)
        {
            Fail(source, admin ? SitterTexts.NeedsColonyId : SitterTexts.Spectators);
            return;
        }

        if (!LimitOk(source))
        {
            Fail(source, SitterTexts.RateLimited);
            return;
        }

        var colonyFaction = faction ?? -1;
        var known = Resolve(name, out var targetKey, out var targetName);
        var facts = new GrantFacts(
            max, HoldOn, Owned, admin, hasColony, memory != null && key != null && memory.IsMember(key, colonyFaction),
            player != null && IsSitting(player), server.offlinePolicy?.Owners.MapsOf(colonyFaction).Count > 0,
            targetKey == key && key != null, memory?.IsMember(targetKey, colonyFaction) == true,
            Table.ForFaction(colonyFaction) != null, Table.ForSitter(targetKey) != null, known);
        var verdict = SitterRules.CanGrant(facts);
        if (verdict == GrantVerdict.Ok && memory != null && memory.MembersOf(colonyFaction).Count == 0)
        {
            Fail(source, SitterTexts.UnknownColony);
            return;
        }

        if (verdict != GrantVerdict.Ok)
        {
            Fail(source, RefusalText(verdict, targetName, Colony(colonyFaction)));
            return;
        }

        var now = utcNow();
        var given = SitterRules.ClampHours(hours, max);
        var grant = new SitterGrant
        {
            Faction = colonyFaction, Sitter = targetKey, SitterName = EventText.Clean(targetName, SitterTable.MaxNameLength),
            By = key ?? SitterTexts.ConsoleKey,
            ByName = EventText.Clean(player != null ? DisplayName(key ?? player.Username) : CommandAuthority.SourceName(source),
                SitterTable.MaxNameLength),
            GrantedUtc = now, UntilUtc = now.AddHours(given)
        };
        if (grant.SitterName.Length == 0) grant.SitterName = targetKey;
        if (grant.ByName.Length == 0) grant.ByName = SitterTexts.ServerName;
        if (!Table.Add(grant))
        {
            Fail(source, SitterTexts.TableFull);
            return;
        }

        WriteNow();
        var colony = Colony(colonyFaction);
        if (hours > max) source.SendMsg(SitterTexts.Clamped(max));
        source.SendMsg(SitterTexts.GrantedToOwner(grant.SitterName, colony, given, grant.UntilUtc));
        if (server.accounts == null) source.SendMsg(SitterTexts.AccountsOff(grant.SitterName));
        if (OnlinePlayer(targetKey) is { } sitter && sitter != player)
            sitter.SendMsg(SitterTexts.GrantedToSitter(grant.ByName, colony, grant.UntilUtc));
        ServerLog.Log(SitterTexts.GrantLog(grant.ByName, grant.SitterName, colonyFaction, grant.UntilUtc));
    }

    private static string RefusalText(GrantVerdict verdict, string target, string colony) => verdict switch
    {
        GrantVerdict.Off => SitterTexts.Off,
        GrantVerdict.NeedsHold => SitterTexts.NeedsHold,
        GrantVerdict.Sitting => SitterTexts.SitterCannotGrant,
        GrantVerdict.Spectators => SitterTexts.Spectators,
        GrantVerdict.NotMember => SitterTexts.NotMemberRefusal,
        GrantVerdict.NoMaps => SitterTexts.NoMaps(colony),
        GrantVerdict.Self => SitterTexts.SelfRefusal,
        GrantVerdict.AlreadyMember => SitterTexts.AlreadyMember(target),
        GrantVerdict.ColonyHasSitter => SitterTexts.ColonyHasSitter,
        GrantVerdict.SitterBusy => SitterTexts.SitterBusy(target),
        _ => SitterTexts.UnknownPlayer(target)
    };

    // The account key and the name to show of the player the command names; true when the server knows the player: an
    // account, or a player who is connected now.
    private bool Resolve(string name, out string key, out string display)
    {
        var wanted = Account.KeyOf(name);
        key = wanted;
        display = name;
        if (!Account.IsValidName(name)) return false;

        var online = server.playerManager.Players.FirstOrDefault(p => p.hasJoined && p.Identity?.Key == wanted);
        var account = server.accounts?.Find(wanted);
        display = account?.Name ?? online?.Username ?? name;
        return online != null || account != null;
    }

    // ---- /sitter take ----

    /// <summary>
    /// Moves the player into the colony his grant names. False when the grant does not allow it now: the player has been
    /// told once per few seconds, and the caller sends the player's own faction back to his client. The service sends the
    /// moves of a take that went through.
    /// </summary>
    public bool Take(ServerPlayer player, int? factionId)
    {
        if (player.Identity is not { } identity) return false;

        if (server.accounts != null && !identity.Verified)
            return Refuse(player, 0, SitterTexts.NotLoggedIn, SitterTexts.WhyNotLoggedIn);

        // A sitter who runs the colony already changes nothing: no write, event, log line or reconcile, and at most one
        // short answer per FeedbackSeconds, so a loop of takes costs the server nothing.
        var key = identity.Key;
        var grant = Table.ForSitter(key);
        if (grant is { TakenUtc: not null } && SittingGrant(player) == grant)
        {
            if (ShouldAnswer(player)) player.SendMsg(SitterTexts.AlreadyInside(Colony(grant.Faction)));
            return true;
        }

        if (server.offlinePolicy != null && !server.offlinePolicy.AllowTableRequest(player))
            return Refuse(player, 0, SitterTexts.RateLimited, SitterTexts.WhyRateLimited);

        var named = grant != null && (factionId == null || grant.Faction == factionId);
        var now = utcNow();
        var f = grant?.Faction ?? -1;
        var verdict = SitterRules.CanTake(new TakeFacts(
            Settings.SitterMaxHours, HoldOn, Owned, named, grant != null && !grant.IsActive(now),
            named && MemberInGame(f), named && server.offlinePolicy?.Owners.MapsOf(f).Count > 0));
        if (verdict != TakeVerdict.Ok)
        {
            var colony = named ? Colony(f) : "";
            return Refuse(player, f, verdict switch
            {
                TakeVerdict.Off => SitterTexts.Off,
                TakeVerdict.NeedsHold => SitterTexts.NeedsHold,
                TakeVerdict.NoGrant => SitterTexts.NoGrant,
                TakeVerdict.Expired => SitterTexts.Expired(colony),
                TakeVerdict.OwnerHere => SitterTexts.OwnerHere(colony),
                _ => SitterTexts.NoMaps(colony)
            }, verdict.ToString());
        }

        grant = Table.Take(key, now)!;
        var oldFaction = player.FactionId;
        player.FactionId = grant.Faction;
        WriteNow();

        // One server turn: the table first (every client replaces its own by it), then the faction change, so no command of
        // the sitter that carries the colony's faction id comes before the table that names him. (The final check found
        // that both orders are safe; this is the order the code has.)
        SendTableIfChanged();
        if (oldFaction != grant.Faction)
            server.SendToPlaying(new ServerSetFactionPacket(player.id, grant.Faction));
        server.offlinePolicy?.Reconcile("sitter");

        var label = Colony(grant.Faction);
        player.SendMsg(SitterTexts.Take(label, grant.UntilUtc));
        ServerLog.Log(SitterTexts.TakeLog(grant.SitterName, grant.Faction));
        server.events.Raise("colony.sitter_started",
            SitterTexts.EventStarted(grant.SitterName, label, (long)(grant.UntilUtc - now).TotalSeconds),
            grant.SitterName, new Dictionary<string, string>
            {
                ["faction"] = grant.Faction.ToString(), ["colony"] = label, ["sitter"] = grant.SitterName
            });
        return true;
    }

    private bool Refuse(ServerPlayer player, int factionId, string text, string why)
    {
        if (ShouldAnswer(player))
        {
            player.SendMsg(text);
            ServerLog.Log(SitterTexts.TakeRefusedLog(player.Username, factionId, why));
        }

        return false;
    }

    // ---- /sitter back ----

    public void Back(ServerPlayer player)
    {
        if (player.Identity is not { } identity || Table.ForSitter(identity.Key) is not { } grant)
        {
            Fail(player, SitterTexts.NoGrant);
            return;
        }

        if (!LimitOk(player))
        {
            Fail(player, SitterTexts.RateLimited);
            return;
        }

        var label = Colony(grant.Faction);
        EndGrant(grant, SitterEndReason.SitterEnded, null, tellSitter: false);
        player.SendMsg(SitterTexts.Back(label));
    }

    // ---- /sitter end ----

    public void End(IChatSource source, int? factionId)
    {
        var player = source as ServerPlayer;
        var admin = CommandAuthority.Allows(CommandAccess.Admin, source);
        var memory = Memory;
        var key = player?.Identity?.Key;

        if (player != null && server.accounts != null && player.Identity is { Verified: false })
        {
            Fail(source, SitterTexts.NotLoggedIn);
            return;
        }

        int? faction = factionId;
        if (faction == null && memory != null && key != null && player != null && player.FactionId != Spectators &&
            memory.IsMember(key, player.FactionId))
            faction = player.FactionId;
        if (faction == null)
        {
            Fail(source, admin ? SitterTexts.NeedsColonyId : SitterTexts.Spectators);
            return;
        }

        var member = memory != null && key != null && memory.IsMember(key, faction.Value);
        if (!admin && !member)
        {
            Fail(source, player != null && IsSitting(player) ? SitterTexts.SitterCannotGrant : SitterTexts.NotMemberRefusal);
            return;
        }

        if (!LimitOk(source))
        {
            Fail(source, SitterTexts.RateLimited);
            return;
        }

        if (Table.ForFaction(faction.Value) is not { } grant)
        {
            Fail(source, SitterTexts.NoGrantToEnd);
            return;
        }

        var label = Colony(grant.Faction);
        var by = member ? DisplayName(key!) : null;
        EndGrant(grant, member ? SitterEndReason.MemberEnded : SitterEndReason.AdminEnded, by, tellSitter: true);
        source.SendMsg(SitterTexts.EndedToOwner(grant.SitterName, label));
    }

    // ---- The end of a sit ----

    /// <summary>
    /// Ends a grant: takes it out of the table, moves the sitter out when he is inside (to his own colony, or the
    /// spectators), sends the new table, lets the policy see the colony without him, and raises colony.sitter_ended. A
    /// sitter who has become a member of the colony meanwhile stays where he is.
    /// </summary>
    private void EndGrant(SitterGrant grant, SitterEndReason reason, string? by, bool tellSitter)
    {
        var label = Colony(grant.Faction);
        // Every connection with the grant's key: with accounts off, names that differ only in case are one key.
        var sitters = server.playerManager.Players.Where(p => p.hasJoined && p.Identity?.Key == grant.Sitter).ToList();
        var member = Memory?.IsMember(grant.Sitter, grant.Faction) == true;

        Table.Remove(grant.Faction);
        WriteNow();

        foreach (var sitter in sitters)
        {
            if (sitter.FactionId != grant.Faction || member) continue;
            var to = Memory?.FactionOf(grant.Sitter) ?? Spectators;
            if (to == grant.Faction) to = Spectators;
            sitter.FactionId = to;
            server.SendToPlaying(new ServerSetFactionPacket(sitter.id, to));
            // His votes on the colony's clocks would go on counting after he has left it.
            sitter.ResetTimeVotes();
        }

        SendTableIfChanged();
        server.offlinePolicy?.Reconcile("sitter");

        if (tellSitter)
            foreach (var sitter in sitters)
                sitter.SendMsg(SitterTexts.Ended(label, SitterTexts.ReasonToSitter(reason, by)));

        var minutes = grant.Seconds / 60;
        var words = SitterTexts.Reason(reason, grant.SitterName, by);
        ServerLog.Log(SitterTexts.EndLog(grant.SitterName, grant.Faction, words, grant.Seconds));
        server.events.Raise("colony.sitter_ended", SitterTexts.EventEnded(grant.SitterName, label, minutes, words),
            grant.SitterName, new Dictionary<string, string>
            {
                ["faction"] = grant.Faction.ToString(), ["colony"] = label, ["sitter"] = grant.SitterName,
                ["minutes"] = minutes.ToString(), ["reason"] = SitterTexts.Wire(reason), ["by"] = by ?? "",
                ["threats"] = grant.Threats.ToString(), ["fallen"] = grant.Fallen.ToString(),
                ["taken"] = grant.TakenUtc != null ? "1" : "0"
            });
    }

    // ---- /sitter list ----

    public void List(IChatSource source)
    {
        var player = source as ServerPlayer;
        var key = player?.Identity?.Key;
        var memory = Memory;
        var now = utcNow();
        var lines = new List<string>();

        foreach (var g in Table.Grants)
        {
            var left = (long)Math.Max(0, (g.UntilUtc - now).TotalSeconds);
            if (key == g.Sitter)
                lines.Add(SitterTexts.ListReceived(Colony(g.Faction), left, IsInside(g)));
            else if (player == null || g.By == key || (memory != null && key != null && memory.IsMember(key, g.Faction)))
                lines.Add(SitterTexts.ListGiven(g.SitterName, Colony(g.Faction), left, IsInside(g)));
        }

        if (lines.Count == 0) lines.Add(SitterTexts.NoGrantsListed);
        foreach (var line in lines) source.SendMsg(line);
    }

    // ---- Events from the server ----

    /// <summary>A player left. A sitter who left keeps the grant: the table is sent without him and the policy sees the colony empty.</summary>
    public void OnPlayerLeft(ServerPlayer p)
    {
        // A stop disconnects everybody: it ends nothing and says nothing, and the next join sends the table.
        if (server.Stopping) return;
        if (SittingGrant(p) is not { } grant) return;

        ServerLog.Log(SitterTexts.LeftLog(grant.SitterName, grant.Faction));
        SendTableIfChanged();
    }

    /// <summary>One more report of a colony's machines (a verdict other than Duplicate). It counts only while a sit is on.</summary>
    public void NoteReport(int factionId, ColonyReportKind kind)
    {
        if (Table.Count == 0) return;
        if (Table.NoteReport(factionId, kind, utcNow()))
            MarkSecondsDirty();
    }

    private void MarkSecondsDirty()
    {
        if (!dirty) writeCountdown = SecondsWriteEvery;
        dirty = true;
    }

    /// <summary>
    /// Once a second: counts the seconds a sitter is inside, ends the grants that are due, writes a pending change and
    /// sends the table when it differs from the clients'. With no grant and nothing to write or send it does nothing.
    /// </summary>
    public void OnSecond()
    {
        seconds++;
        PruneFeedback();
        if (Table.Count > 0 && PolicyStateKnown) ProcessGrants();

        // Also with an empty table: the last grant's removal may not have been written.
        if (dirty && --writeCountdown <= 0) WriteNow();
        SendTableIfChanged();
    }

    /// <summary>
    /// False while the offline policy has not read the world's info (Saved/info.xml missing or unreadable) or the server
    /// has no world yet: whether holds apply is not known, so no grant ends as Disabled for it.
    /// </summary>
    private bool PolicyStateKnown => server.offlinePolicy is { WorldIsAsync: not null } && !server.BootstrapMode;

    private void ProcessGrants()
    {
        var memory = Memory;
        var disabled = Settings.SitterMaxHours <= 0 || !HoldOn || !Owned || memory == null;
        var now = utcNow();
        foreach (var grant in Table.Grants)
        {
            if (Table.ForFaction(grant.Faction) != grant) continue;

            if (disabled)
            {
                EndGrant(grant, SitterEndReason.Disabled, null, tellSitter: true);
                continue;
            }

            if (memory!.IsMember(grant.Sitter, grant.Faction))
            {
                // An admin or an invite made the sitter a member: he is no sitter any more, and he stays. The table is
                // sent again without him; nothing is raised and no mail is written, because a person did this.
                Table.Remove(grant.Faction);
                WriteNow();
                ServerLog.Log(SitterTexts.ForgottenLog(grant.Faction));
                SendTableIfChanged();
                server.offlinePolicy?.Reconcile("sitter");
                continue;
            }

            var inside = IsInside(grant);
            if (inside)
            {
                Table.AddSeconds(grant.Faction, 1);
                MarkSecondsDirty();
            }

            var due = SitterRules.EndDue(grant, now, memory.MembersOf(grant.Faction).Count > 0,
                server.offlinePolicy?.Owners.MapsOf(grant.Faction).Count > 0, inside, MemberInGame(grant.Faction));
            if (due is { } reason)
                EndGrant(grant, reason, null, tellSitter: true);
        }
    }

    private void PruneFeedback()
    {
        if (lastFeedback.Count == 0) return;
        foreach (var id in lastFeedback.Where(f => seconds - f.Value >= FeedbackSeconds).Select(f => f.Key).ToList())
            lastFeedback.Remove(id);
    }
}
