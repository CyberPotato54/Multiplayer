using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

public enum SelfMoveVerdict { Allowed, Claim, Join, NotMember, ClaimLimit, Full, Invited }

public enum InviteResult { Invited, Renewed, AlreadyMember, Full, InviterNotMember }

public enum LeaveResult { Left, NotMember, LastMember, TooSoon }

/// <summary>
/// Which player belongs to which colony, and the colony each player was in last. Kept in Saved/factions.toml, which
/// belongs to one world. Membership changes are written at once, a change of home alone after HomeWriteSeconds.
/// </summary>
public sealed class FactionMemory
{
    public const string FileName = "factions.toml";
    public const int MaxColonies = 64, MaxMembers = 16, MaxMemberships = 8, MaxClaims = 2;
    public const int HomeWriteSeconds = 10, RefusalLogSeconds = 10;
    public const int InviteSeconds = 600, LeaveSeconds = 60;

    private const int MaxHomes = MaxColonies * MaxMembers;

    private sealed class Entry
    {
        public int Since;
        public readonly SortedSet<string> Members = new(StringComparer.Ordinal);
        public string? ClaimedBy;

        /// <summary>Members an admin or the console recorded (provenance). A member who got in by their own move is not here.</summary>
        public readonly SortedSet<string> Vouched = new(StringComparer.Ordinal);
    }

    private sealed class PendingInvite
    {
        public string InviterKey = "", InviterName = "";
        public AccountRegistry? Registry;
        public int SecondsLeft;
    }

    private readonly MultiplayerServer server;
    private readonly string path;
    private readonly Dictionary<(string Target, int Faction), PendingInvite> invites = new();
    private readonly Dictionary<string, int> leaveTimers = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, Entry> entries = new();
    private readonly SortedDictionary<string, int> homes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> refusalTimers = new(StringComparer.Ordinal);

    private bool dirty;
    private bool readFailed;
    private bool writeFailing;

    private int homeCountdown;

    public FactionMemory(MultiplayerServer server, string savedDir, FactionMemoryMode mode)
    {
        this.server = server;
        path = Path.Combine(savedDir, FileName);
        Mode = mode;
    }

    public FactionMemoryMode Mode { get; set; }

    /// <summary>The read seam of <see cref="Load"/>; tests replace it.</summary>
    internal Func<string, string> ReadText { get; set; } = File.ReadAllText;

    public IReadOnlyList<int> FactionIds => entries.Keys.ToList();

    public int PlayerCount
    {
        get
        {
            var keys = new HashSet<string>(homes.Keys, StringComparer.Ordinal);
            foreach (var entry in entries.Values)
                keys.UnionWith(entry.Members);
            return keys.Count;
        }
    }

    internal int PendingInviteCount => invites.Count;

    public bool HasAnyMember => entries.Values.Any(e => e.Members.Count > 0);

    // ---- Queries ----

    public int? FactionOf(string key) =>
        homes.TryGetValue(key, out var id) && IsMember(key, id) ? id : null;

    public IReadOnlyCollection<string> MembersOf(int factionId) =>
        entries.TryGetValue(factionId, out var entry) ? entry.Members.ToArray() : Array.Empty<string>();

    public bool IsMember(string key, int factionId) =>
        entries.TryGetValue(factionId, out var entry) && entry.Members.Contains(key);

    /// <summary>
    /// True when an admin or the console recorded a member of the colony. A colony that only members of their own move
    /// (a claim) hold is no record the server can trust: a forged move into any id makes one (final check, trust rule).
    /// </summary>
    public bool IsVouched(int factionId) =>
        entries.TryGetValue(factionId, out var entry) && entry.Members.Overlaps(entry.Vouched);

    /// <summary>True when the key is a member of the colony and an admin or the console recorded that membership.</summary>
    public bool IsVouchedMember(string key, int factionId) =>
        entries.TryGetValue(factionId, out var entry) && entry.Members.Contains(key) && entry.Vouched.Contains(key);

    public string? ClaimedBy(int factionId) => entries.TryGetValue(factionId, out var entry) ? entry.ClaimedBy : null;

    public bool IsKnown(int factionId, int hostFactionId, int spectatorFactionId) =>
        factionId == hostFactionId || factionId == spectatorFactionId ||
        (entries.TryGetValue(factionId, out var entry) && entry.Members.Count > 0);

    private int MembershipsOf(string key) => entries.Values.Count(e => e.Members.Contains(key));

    private int ClaimsOf(string key) => entries.Values.Count(e => e.ClaimedBy == key);

    // ---- Decisions and changes ----

    public SelfMoveVerdict DecideSelfMove(string key, int factionId, int spectatorFactionId)
    {
        if (factionId == spectatorFactionId) return SelfMoveVerdict.Allowed;
        entries.TryGetValue(factionId, out var entry);
        if (entry != null && entry.Members.Contains(key)) return SelfMoveVerdict.Allowed;

        if (entry == null || entry.Members.Count == 0)
        {
            if (ClaimsOf(key) >= MaxClaims) return SelfMoveVerdict.ClaimLimit;
            if (entry == null && entries.Count >= MaxColonies) return SelfMoveVerdict.Full;
            if (MembershipsOf(key) >= MaxMemberships) return SelfMoveVerdict.Full;
            return SelfMoveVerdict.Claim;
        }

        if (HasInvite(key, factionId))
            return entry.Members.Count >= MaxMembers || MembershipsOf(key) >= MaxMemberships
                ? SelfMoveVerdict.Full
                : SelfMoveVerdict.Invited;
        if (Mode == FactionMemoryMode.Owned) return SelfMoveVerdict.NotMember;
        if (entry.Members.Count >= MaxMembers || MembershipsOf(key) >= MaxMemberships) return SelfMoveVerdict.Full;
        return SelfMoveVerdict.Join;
    }

    public void RecordSelfMove(string key, string name, int factionId, SelfMoveVerdict verdict)
    {
        if (!AccountFile.KeyPattern.IsMatch(key)) return;

        switch (verdict)
        {
            case SelfMoveVerdict.Allowed:
                // A move to the spectators has no entry and changes nothing.
                if (IsMember(key, factionId)) SetHome(key, factionId);
                break;
            case SelfMoveVerdict.Claim:
            {
                if (!entries.TryGetValue(factionId, out var entry))
                    entries[factionId] = entry = new Entry { Since = server.gameTimer };
                entry.Members.Add(key);
                entry.ClaimedBy = key;
                homes[key] = factionId;
                WriteNow();
                ServerLog.Log($"Faction {factionId} claimed by {name} at tick {server.gameTimer}.");
                server.events.Raise("account.faction_claimed", $"{name} claimed faction {factionId}.", name);
                break;
            }
            case SelfMoveVerdict.Join:
                if (entries.TryGetValue(factionId, out var joined))
                {
                    joined.Members.Add(key);
                    homes[key] = factionId;
                    WriteNow();
                }

                break;
            case SelfMoveVerdict.Invited:
                if (entries.TryGetValue(factionId, out var invitedTo) && HasInvite(key, factionId))
                {
                    var inviterName = invites[(key, factionId)].InviterName;
                    invitedTo.Members.Add(key);
                    homes[key] = factionId;
                    invites.Remove((key, factionId));
                    WriteNow();
                    ServerLog.Log($"{name} joined faction {factionId} on {inviterName}'s invite.");
                }

                break;
        }
    }

    public InviteResult AddInvite(string inviterKey, string inviterName, string targetKey, string targetName,
        int factionId)
    {
        if (!IsMember(inviterKey, factionId)) return InviteResult.InviterNotMember;
        if (IsMember(targetKey, factionId)) return InviteResult.AlreadyMember;
        if (entries[factionId].Members.Count >= MaxMembers || MembershipsOf(targetKey) >= MaxMemberships)
            return InviteResult.Full;

        var pair = (targetKey, factionId);
        if (HasInvite(targetKey, factionId))
        {
            var existing = invites[pair];
            existing.InviterKey = inviterKey;
            existing.InviterName = inviterName;
            existing.Registry = server.accounts;
            existing.SecondsLeft = InviteSeconds;
            return InviteResult.Renewed;
        }

        invites[pair] = new PendingInvite
        {
            InviterKey = inviterKey, InviterName = inviterName, Registry = server.accounts,
            SecondsLeft = InviteSeconds
        };
        ServerLog.Log($"{inviterName} invited {targetName} to faction {factionId}.");
        return InviteResult.Invited;
    }

    public bool HasInvite(string targetKey, int factionId)
    {
        if (!invites.TryGetValue((targetKey, factionId), out var invite)) return false;
        if (!IsMember(invite.InviterKey, factionId)) return false;
        // An inviter whose account was deleted by hand is as void as a banned one. With accounts off there is no
        // registry and the invite stands on the membership alone.
        if (server.accounts != null)
        {
            var inviter = server.accounts.Find(invite.InviterKey);
            if (inviter == null || inviter.Banned) return false;
        }
        // An invite is bound to the registry that existed when it was made, so a reload that turns accounts on or
        // off (a new registry object) leaves no invite usable across the change.
        return ReferenceEquals(invite.Registry, server.accounts);
    }

    public LeaveResult Leave(string key, string name, int factionId, out int secondsLeft)
    {
        secondsLeft = 0;
        if (!entries.TryGetValue(factionId, out var entry) || !entry.Members.Contains(key))
            return LeaveResult.NotMember;
        if (entry.Members.Count == 1) return LeaveResult.LastMember;
        if (leaveTimers.TryGetValue(key, out var wait))
        {
            secondsLeft = wait;
            return LeaveResult.TooSoon;
        }

        RemoveMember(key, name, factionId, name);
        leaveTimers[key] = LeaveSeconds;
        return LeaveResult.Left;
    }

    public bool AddMember(string key, string name, int factionId, string source)
    {
        if (!AccountFile.KeyPattern.IsMatch(key)) return false;
        entries.TryGetValue(factionId, out var entry);
        if (entry != null && entry.Members.Contains(key))
        {
            invites.Remove((key, factionId));
            if (entry.Vouched.Add(key)) WriteNow();
            return true;
        }

        if (entry == null && entries.Count >= MaxColonies) return false;
        if (entry != null && entry.Members.Count >= MaxMembers) return false;
        if (MembershipsOf(key) >= MaxMemberships) return false;

        if (entry == null)
            entries[factionId] = entry = new Entry { Since = server.gameTimer };
        entry.Members.Add(key);
        entry.Vouched.Add(key);
        invites.Remove((key, factionId));
        ServerLog.Log($"{name} is now a member of faction {factionId}, by {source}.");
        WriteNow();
        return true;
    }

    public bool RemoveMember(string key, string name, int factionId, string source)
    {
        if (!entries.TryGetValue(factionId, out var entry) || !entry.Members.Remove(key)) return false;
        entry.Vouched.Remove(key);
        if (entry.ClaimedBy == key) entry.ClaimedBy = null;
        if (homes.TryGetValue(key, out var home) && home == factionId) homes.Remove(key);
        ServerLog.Log($"{name} is no longer a member of faction {factionId}, by {source}.");
        WriteNow();
        return true;
    }

    public void SetHome(string key, int factionId)
    {
        if (!AccountFile.KeyPattern.IsMatch(key)) return;
        if (homes.TryGetValue(key, out var old) && old == factionId) return;
        if (!homes.ContainsKey(key) && homes.Count >= MaxHomes) return;
        homes[key] = factionId;
        MarkHomeDirty();
    }

    public void ForgetPlayer(string key)
    {
        foreach (var pair in invites.Where(p => p.Key.Target == key || p.Value.InviterKey == key).ToList())
            invites.Remove(pair.Key);
        var changed = homes.Remove(key);
        foreach (var entry in entries.Values)
        {
            if (entry.Members.Remove(key)) changed = true;
            entry.Vouched.Remove(key);
            if (entry.ClaimedBy == key)
            {
                entry.ClaimedBy = null;
                changed = true;
            }
        }

        if (changed) WriteNow();
    }

    public bool ShouldLogRefusal(string key)
    {
        if (refusalTimers.ContainsKey(key)) return false;
        refusalTimers[key] = RefusalLogSeconds;
        return true;
    }

    public void LogStartStatus()
    {
        if (Mode == FactionMemoryMode.Off)
        {
            ServerLog.Log("Faction memory: off.");
            return;
        }

        if (!server.settings.multifaction)
        {
            ServerLog.Log("Faction memory: off, because multifaction is off.");
            return;
        }

        ServerLog.Log($"Faction memory: {Mode}, {entries.Count} colonies, {PlayerCount} players.");
        WarnIfOwnedWithoutMembers();
    }

    public void WarnIfOwnedWithoutMembers()
    {
        if (Mode == FactionMemoryMode.Owned && !HasAnyMember)
            ServerLog.Error("Faction memory: Owned, and no colony has a member. The first player to join a colony " +
                            "owns it, except the host colony, which needs a verified admin or the console's faction add. " +
                            "See \"Turning ownership on\" in docs/hosting-unraid.md.");
    }

    public void OnSecond()
    {
        if (refusalTimers.Count > 0)
        {
            foreach (var key in refusalTimers.Keys.ToList())
            {
                if (refusalTimers[key] <= 1) refusalTimers.Remove(key);
                else refusalTimers[key]--;
            }
        }

        if (invites.Count > 0)
            foreach (var pair in invites.ToList())
                if (pair.Value.SecondsLeft <= 1) invites.Remove(pair.Key);
                else pair.Value.SecondsLeft--;

        if (leaveTimers.Count > 0)
            foreach (var key in leaveTimers.Keys.ToList())
                if (leaveTimers[key] <= 1) leaveTimers.Remove(key);
                else leaveTimers[key]--;

        if (dirty && homeCountdown > 0 && --homeCountdown == 0)
            WriteNow();
    }

    /// <summary>Writes a pending home change. A failure here is the last write of a run, so it always logs L149.</summary>
    public void Flush()
    {
        if (dirty) WriteNow(final: true);
    }

    // ---- File ----

    private void MarkHomeDirty()
    {
        if (!dirty) homeCountdown = HomeWriteSeconds;
        dirty = true;
    }

    private void WriteNow(bool final = false)
    {
        if (readFailed) return;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteText(path, Serialize(), durable: true);
            dirty = false;
            homeCountdown = 0;
            if (writeFailing)
            {
                writeFailing = false;
                ServerLog.Log("Saved/factions.toml was saved again.");
            }
        }
        catch (Exception e)
        {
            var reason = e is IOException || e is UnauthorizedAccessException ? e.Message : e.GetType().Name;
            if (final)
                ServerLog.Error("Could not save Saved/factions.toml before the faction memory was closed: " +
                                $"{reason}. The changes since the last write are lost.");
            else if (!writeFailing)
                ServerLog.Error($"Could not save Saved/factions.toml: {reason}. The change is kept in memory and " +
                                "written at the next change or at stop.");
            writeFailing = true;
            dirty = true;
            homeCountdown = HomeWriteSeconds;
        }
    }

    private string Serialize()
    {
        var sb = new StringBuilder();
        sb.Append("# Saved/factions.toml: who belongs to which colony. Written by the server. It belongs to this world.\n");
        sb.Append("version = 1\n\n");
        foreach (var pair in entries)
        {
            sb.Append("[factions.").Append(pair.Key.ToString(CultureInfo.InvariantCulture)).Append("]\n");
            sb.Append("since = ").Append(pair.Value.Since.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("members = [")
                .Append(string.Join(", ", pair.Value.Members.Select(m => "\"" + m + "\"")))
                .Append("]\n");
            if (pair.Value.Vouched.Count > 0)
                sb.Append("vouched = [")
                    .Append(string.Join(", ", pair.Value.Vouched.Where(v => pair.Value.Members.Contains(v)).Select(m => "\"" + m + "\"")))
                    .Append("]\n");
            if (pair.Value.ClaimedBy != null) sb.Append("claimedBy = \"").Append(pair.Value.ClaimedBy).Append("\"\n");
            sb.Append('\n');
        }

        sb.Append("[homes]\n");
        foreach (var home in homes)
            sb.Append(home.Key).Append(" = ").Append(home.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }

    /// <summary>True when the last Load could read the file and write what it dropped (or had nothing to drop).</summary>
    public bool CutIntact { get; private set; } = true;

    /// <summary>The colony ids the last Load dropped (recorded after the loaded tick, or by commands that were set aside).</summary>
    public IReadOnlyList<int> DroppedByLoad => droppedIds;

    private readonly List<int> droppedIds = new();

    /// <summary>
    /// Reads the file and drops the colonies recorded after loadedTick. When a start set player commands aside, the
    /// colonies recorded at or after setAsideFrom whose id madeBySetAside names are dropped too: the commands that
    /// made them are gone. A colony the world had stays.
    /// </summary>
    public void Load(int loadedTick, int? setAsideFrom = null, Func<int, bool>? madeBySetAside = null, int setAsideTo = int.MaxValue)
    {
        LoadCore(loadedTick, setAsideFrom, madeBySetAside, setAsideTo);
        CutIntact = !readFailed && !writeFailing;
    }

    private void LoadCore(int loadedTick, int? setAsideFrom, Func<int, bool>? madeBySetAside, int setAsideTo)
    {
        writeFailing = false;
        droppedIds.Clear();
        entries.Clear();
        homes.Clear();
        invites.Clear();
        dirty = false;
        readFailed = false;
        homeCountdown = 0;

        if (!File.Exists(path)) return;

        string text;
        try
        {
            text = ReadText(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            readFailed = true;
            ServerLog.Error($"Could not read Saved/factions.toml: {e.Message}. The faction memory starts empty and " +
                            "writes nothing until a restart reads the file.");
            return;
        }

        var problemLine = TryParse(text);
        if (problemLine != null)
        {
            entries.Clear();
            homes.Clear();
            SetAside(problemLine.Value);
            return;
        }

        var dropped = false;
        foreach (var id in entries.Where(p => p.Value.Since > loadedTick ||
                     (setAsideFrom is { } from && p.Value.Since >= from && p.Value.Since <= setAsideTo &&
                      madeBySetAside?.Invoke(p.Key) != false))
                     .Select(p => p.Key).ToList())
        {
            var since = entries[id].Since;
            droppedIds.Add(id);
            entries.Remove(id);
            foreach (var key in homes.Where(h => h.Value == id).Select(h => h.Key).ToList())
                homes.Remove(key);
            ServerLog.Log(since > loadedTick
                ? $"Faction memory: dropped faction {id}, recorded at tick {since}, after the loaded tick {loadedTick}."
                : $"Faction memory: dropped faction {id}, recorded at tick {since}, from commands that were set aside.");
            dropped = true;
        }

        if (dropped) WriteNow();
    }

    private void SetAside(int line)
    {
        try
        {
            var bad = path + ".bad";
            if (File.Exists(bad)) File.Delete(bad);
            File.Move(path, bad);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            readFailed = true;
            ServerLog.Error($"Saved/factions.toml is unreadable at line {line} and could not be set aside: " +
                            $"{e.Message}. The faction memory starts empty and writes nothing until a restart " +
                            "reads a fixed file.");
            return;
        }

        ServerLog.Error($"Saved/factions.toml is unreadable at line {line}. It is kept as factions.toml.bad and " +
                        "the faction memory starts empty.");
    }

    /// <summary>Fills entries and homes. Returns null, or the line of the first problem.</summary>
    private int? TryParse(string text)
    {
        var doc = Toml.Parse(text);
        if (doc.HasErrors)
        {
            foreach (var message in doc.Diagnostics)
                return message.Span.Start.Line + 1;
            return 1;
        }

        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            return 1;
        }

        var lines = AccountFile.MapLines(doc);
        int LineOf(string p) => lines.TryGetValue(p, out var l) ? l : 1;

        if (root.TryGetValue("version", out var version) && !(version is long v && v == 1))
            return LineOf("version");

        var parsed = new SortedDictionary<int, Entry>();
        if (root.TryGetValue("factions", out var factionsValue))
        {
            if (factionsValue is not TomlTable factions) return LineOf("factions");
            if (factions.Count > MaxColonies) return LineOf("factions");
            foreach (var pair in factions)
            {
                var tablePath = "factions." + pair.Key;
                if (!int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    return LineOf(tablePath);
                if (id.ToString(CultureInfo.InvariantCulture) != pair.Key) return LineOf(tablePath);
                if (pair.Value is not TomlTable table) return LineOf(tablePath);

                var entry = new Entry();
                if (table.TryGetValue("since", out var since))
                {
                    if (since is not long s || s < 0 || s > int.MaxValue) return LineOf(tablePath + ".since");
                    entry.Since = (int)s;
                }

                if (table.TryGetValue("members", out var membersValue))
                {
                    if (membersValue is not TomlArray members) return LineOf(tablePath + ".members");
                    if (members.Count > MaxMembers) return LineOf(tablePath + ".members");
                    foreach (var item in members)
                    {
                        if (item is not string key || !AccountFile.KeyPattern.IsMatch(key))
                            return LineOf(tablePath + ".members");
                        entry.Members.Add(key);
                    }
                }

                // Provenance (absent in a file of an older server: every member then counts as a claim).
                if (table.TryGetValue("vouched", out var vouchedValue))
                {
                    if (vouchedValue is not TomlArray vouched) return LineOf(tablePath + ".vouched");
                    if (vouched.Count > MaxMembers) return LineOf(tablePath + ".vouched");
                    foreach (var item in vouched)
                    {
                        if (item is not string key || !AccountFile.KeyPattern.IsMatch(key))
                            return LineOf(tablePath + ".vouched");
                        if (entry.Members.Contains(key)) entry.Vouched.Add(key);
                    }
                }

                if (table.TryGetValue("claimedBy", out var claimed))
                {
                    if (claimed is not string c || !AccountFile.KeyPattern.IsMatch(c))
                        return LineOf(tablePath + ".claimedBy");
                    entry.ClaimedBy = c;
                }

                parsed[id] = entry;
            }
        }

        var parsedHomes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (root.TryGetValue("homes", out var homesValue))
        {
            if (homesValue is not TomlTable homeTable) return LineOf("homes");
            if (homeTable.Count > MaxHomes) return LineOf("homes");
            foreach (var pair in homeTable)
            {
                var homePath = "homes." + pair.Key;
                if (!AccountFile.KeyPattern.IsMatch(pair.Key)) return LineOf(homePath);
                if (pair.Value is not long h || h < int.MinValue || h > int.MaxValue) return LineOf(homePath);
                parsedHomes[pair.Key] = (int)h;
            }
        }

        var memberships = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in parsed)
            foreach (var key in pair.Value.Members)
            {
                memberships.TryGetValue(key, out var n);
                memberships[key] = ++n;
                if (n > MaxMemberships) return LineOf("factions." + pair.Key);
            }

        foreach (var pair in parsed) entries[pair.Key] = pair.Value;
        foreach (var pair in parsedHomes) homes[pair.Key] = pair.Value;
        return null;
    }
}
