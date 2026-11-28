using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>One mod of the planned list as the server serves it: its Workshop id is 0 when unknown.</summary>
public sealed record PlannedEntry(string PackageId, string? Name, ulong WorkshopId, bool Verified);

/// <summary>What a new planned mod list changes against the mods in use: counts only, no mod names.</summary>
public readonly record struct PlannedNotice(int Added, int Removed, int Mods)
{
    // "4 new mods, 1 removed", else empty when only the order changed.
    private string Counts()
    {
        var parts = new List<string>();
        if (Added > 0) parts.Add($"{Added} new {(Added == 1 ? "mod" : "mods")}");
        if (Removed > 0) parts.Add($"{Removed} removed");
        return string.Join(", ", parts);
    }

    public string ChatLine
    {
        get
        {
            var counts = Counts();
            if (counts.Length == 0) return "The owner planned a new mod order.";
            var line = $"The owner planned a new mod list: {counts}.";
            return Added > 0 ? line + " Your game offers the new mods at your next join." : line;
        }
    }

    public string EventText
    {
        get
        {
            var counts = Counts();
            return counts.Length == 0
                ? "Mods: the owner planned a new mod order."
                : $"Mods: the owner planned a new mod list ({counts}).";
        }
    }
}

/// <summary>
/// The owner's planned mod list on a standalone server: modlist-planned.xml in the data folder, the Workshop ids that
/// admins' games supplied for it in modlist-planned.ids beside it, and what a joiner gets of it. Both files come from a
/// hand edit at worst, so nothing in them stops the server. Everything runs on the server thread.
/// </summary>
public sealed class PlannedModList
{
    public const string IdsFileName = "modlist-planned.ids";

    private const string IdsHeader = "# modlist-planned.ids 1";

    // A comment line of the ids file: the key of the planned list that a pin matched. Older servers skip it as a
    // comment, so the file keeps its version.
    private const string PinnedMarker = "# pinned ";

    private const int MaxListedMissing = 10;

    private sealed record RecordedId(string PackageId, ulong WorkshopId, bool Verified, string? Name);

    private readonly MultiplayerServer server;
    private IReadOnlyList<PlannedMod> mods = Array.Empty<PlannedMod>();
    private Dictionary<string, RecordedId> ids = NewIds();

    // The ids file exists but the last read failed or found it over the cap. The server then keeps new ids in memory
    // and does not write the file, so a write never replaces ids it could not read.
    private bool idsUnread;
    private bool idsUnreadLogged;

    // The key (ListKey) of the planned list that a stored pin last matched, kept in the ids file, else null.
    private string? pinnedKey;

    // The key of the planned list that players were last told about, or that stood in the file at the first read of
    // the run (verified or not). Null before any list.
    private string? announcedKey;
    private bool noticeStarted;

    // Bootstrap with accounts off: each connection's last asked report, until that connection uploads the world or
    // leaves. Keyed by the player object, so another connection with the same or a similar name never matches.
    private readonly Dictionary<ServerPlayer, ReportedModCopy[]> held = new(SamePlayer.Instance);

    private sealed class SamePlayer : IEqualityComparer<ServerPlayer>
    {
        public static readonly SamePlayer Instance = new();
        public bool Equals(ServerPlayer? x, ServerPlayer? y) => ReferenceEquals(x, y);
        public int GetHashCode(ServerPlayer obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    public PlannedModList(MultiplayerServer server, string dataDir)
    {
        this.server = server;
        FilePath = Path.Combine(dataDir, PlannedModListFile.FileName);
        IdsFilePath = Path.Combine(dataDir, IdsFileName);
    }

    public string FilePath { get; }
    public string IdsFilePath { get; }

    /// <summary>Why the last read refused modlist-planned.xml, else null.</summary>
    public string? Refusal { get; private set; }

    /// <summary>A list with at least one mod is in memory.</summary>
    public bool Present => mods.Count > 0;

    // Tests replace it, as ModPin.IsVerified.
    internal Func<ServerPlayer, bool> IsVerifiedAdmin = p => p.IsAdmin;

    /// <summary>
    /// The planned mods in file order. A Ludeon mod never carries a Workshop id. A mod in the pinned list with a
    /// Workshop id takes that id as verified. Any other mod takes the id an admin's game supplied, if any.
    /// </summary>
    public IReadOnlyList<PlannedEntry> Entries
    {
        get
        {
            // The pinned list by package id: the first name, and the first nonzero Workshop id.
            var pinnedNames = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var pinnedIds = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in PinnedMods() ?? new List<ClientInitDataPacket.ModData>())
            {
                if (m.packageIdNonUnique == null) continue;
                if (!pinnedNames.ContainsKey(m.packageIdNonUnique)) pinnedNames[m.packageIdNonUnique] = m.name;
                if (m.publishedFileId != 0 && !pinnedIds.ContainsKey(m.packageIdNonUnique))
                    pinnedIds[m.packageIdNonUnique] = m.publishedFileId;
            }

            var entries = new List<PlannedEntry>(mods.Count);
            foreach (var mod in mods)
            {
                ids.TryGetValue(mod.PackageId, out var recorded);
                pinnedNames.TryGetValue(mod.PackageId, out var pinnedName);
                var name = mod.Name ?? recorded?.Name ?? CleanName(pinnedName);

                if (IsLudeon(mod.PackageId))
                    entries.Add(new PlannedEntry(mod.PackageId, name, 0, false));
                else if (pinnedIds.TryGetValue(mod.PackageId, out var pinnedId))
                    entries.Add(new PlannedEntry(mod.PackageId, name, pinnedId, true));
                else if (recorded != null)
                    entries.Add(new PlannedEntry(mod.PackageId, name, recorded.WorkshopId, recorded.Verified));
                else
                    entries.Add(new PlannedEntry(mod.PackageId, name, 0, false));
            }

            return entries;
        }
    }

    /// <summary>The pin holds a list, and the planned package ids equal its package ids in order, case ignored.</summary>
    public bool MatchesPin => SameIds(PinnedMods());

    /// <summary>
    /// A stored pin matched this planned list, and the pin holds another list now. The list was the world's and is
    /// not the next one, so friends are not offered it. A changed file, mods plan clear, or a pin that matches it
    /// again ends this. With no pin loaded (pin Off, or a new build before its re-pin) no other list replaced it, and
    /// the list is offered as before.
    /// </summary>
    public bool Superseded =>
        Present && pinnedKey != null && pinnedKey == ListKey() && PinnedMods() is { } pinned && !SameIds(pinned);

    // The planned package ids in order, lower case, as a SHA-256 hex string.
    private string ListKey() =>
        HistoryText.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",
            mods.Select(m => m.PackageId.ToLowerInvariant()))));

    private bool SameIds(IReadOnlyList<ClientInitDataPacket.ModData>? pinned) =>
        pinned != null && pinned.Count == mods.Count && mods.Count > 0 &&
        mods.Select(m => m.PackageId)
            .SequenceEqual(pinned.Select(m => m.packageIdNonUnique), StringComparer.OrdinalIgnoreCase);

    public static bool IsLudeon(string packageId) =>
        packageId.StartsWith("ludeon.", StringComparison.OrdinalIgnoreCase);

    // --- Reading ---

    /// <summary>
    /// Reads modlist-planned.ids, then modlist-planned.xml: at start, on mpctl reload and on mods plan reload. A file
    /// that is refused, gone or unreadable leaves the planned list empty and the ids file as it is. A read that
    /// succeeds drops the ids of package ids the file no longer lists.
    /// </summary>
    public void Load()
    {
        ReadFiles();
        Announce();
    }

    private void ReadFiles()
    {
        var hadList = Present;
        LoadIds();
        mods = Array.Empty<PlannedMod>();
        Refusal = null;

        var name = PlannedModListFile.FileName;
        PlannedListRead read;
        try
        {
            if (!File.Exists(FilePath))
            {
                if (hadList) ServerLog.Log($"Mods: {name} is gone. The planned list is empty.");
                return;
            }

            if (new FileInfo(FilePath).Length > PlannedModListFile.MaxBytes)
            {
                Refuse("it is over 1 MiB");
                return;
            }

            read = PlannedModListFile.Parse(File.ReadAllBytes(FilePath));
        }
        catch (Exception e)
        {
            Refusal = $"it could not be read ({e.GetType().Name})";
            ServerLog.Error($"Mods: could not read {name}: {e.GetType().Name}. The planned list is empty.");
            return;
        }

        foreach (var line in read.Lines)
            ServerLog.Log(line);

        if (read.Refusal != null)
        {
            Refuse(read.Refusal);
            return;
        }

        mods = read.Mods;
        var listed = new HashSet<string>(mods.Select(m => m.PackageId), StringComparer.OrdinalIgnoreCase);
        var dropped = ids.Keys.Where(k => !listed.Contains(k)).ToList();
        foreach (var key in dropped)
            ids.Remove(key);

        // A changed file is a new plan: the match of an earlier pin no longer counts for it.
        var newPlan = pinnedKey != null && pinnedKey != ListKey();
        if (newPlan) pinnedKey = null;
        if (dropped.Count > 0 || newPlan) WriteIds();

        ServerLog.Log($"Mods: read {name}: {mods.Count} mods, {Entries.Count(e => e.WorkshopId != 0)} with a " +
                      "Workshop id.");
    }

    private void Refuse(string reason)
    {
        Refusal = reason;
        ServerLog.Log($"Mods: refused {PlannedModListFile.FileName}: {reason}. The planned list is empty.");
    }

    private static Dictionary<string, RecordedId> NewIds() => new(StringComparer.OrdinalIgnoreCase);

    // Replaces the ids in memory with the file's, a missing file giving none. When the file exists but is over the cap
    // or cannot be read, the ids in memory stay and the file is not written until a later read succeeds.
    private void LoadIds()
    {
        if (ReadIds(out var readKey) is { } read)
        {
            ids = read;
            pinnedKey = readKey;
            idsUnread = false;
        }
        else
        {
            idsUnread = true;
            idsUnreadLogged = false;
        }
    }

    // The ids file: its header line, then one line per id: package id, Workshop id, v (verified) or u, and the name.
    // Lines starting with # are comments; the "# pinned <key>" comment gives the key of the planned list a pin matched.
    // A line the server cannot read is skipped and counted. Null when the file exists and was not read.
    private Dictionary<string, RecordedId>? ReadIds(out string? readKey)
    {
        readKey = null;
        var read = NewIds();
        string text;
        try
        {
            if (!File.Exists(IdsFilePath)) return read;
            if (new FileInfo(IdsFilePath).Length > PlannedModListFile.MaxBytes)
            {
                ServerLog.Log($"Mods: {IdsFileName} is over 1 MiB and is ignored.");
                return null;
            }

            text = Encoding.UTF8.GetString(File.ReadAllBytes(IdsFilePath));
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not read {IdsFileName}: {e.GetType().Name}. The server keeps the Workshop " +
                            "ids it read before.");
            return null;
        }

        if (OtherVersion(text) is { } version)
        {
            ServerLog.Log($"Mods: {IdsFileName} is version {HistoryText.Clean(version, 16)}, which this server does " +
                          "not read. The server keeps the Workshop ids it read before.");
            return null;
        }

        var bad = 0;
        foreach (var raw in text.TrimStart((char)0xFEFF).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith(PinnedMarker, StringComparison.Ordinal))
                readKey = line.Substring(PinnedMarker.Length).Trim();
            if (line.Trim().Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            if (ParseIdLine(line) is { } recorded)
                read[recorded.PackageId] = recorded;
            else
                bad++;
        }

        if (bad == 1)
            ServerLog.Log($"Mods: {IdsFileName} has 1 line the server cannot read. It is skipped.");
        else if (bad > 1)
            ServerLog.Log($"Mods: {IdsFileName} has {bad} lines the server cannot read. They are skipped.");
        return read;
    }

    // The version that the file's header names when it is not this server's, else null. A file without the header, as
    // a hand edit may leave it, is read as this version. The header is the first line that is not empty.
    private static string? OtherVersion(string text)
    {
        const string prefix = "# modlist-planned.ids";
        var first = text.TrimStart((char)0xFEFF).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (first == null || !first.StartsWith(prefix + " ", StringComparison.Ordinal)) return null;

        var version = first.Substring(prefix.Length).Trim();
        return version == IdsHeader.Substring(prefix.Length).Trim() ? null : version;
    }

    private static RecordedId? ParseIdLine(string line)
    {
        var parts = line.Split(new[] { '\t' }, 4);
        if (parts.Length < 3) return null;

        var packageId = parts[0].Trim();
        if (!PlannedModListFile.IsPackageId(packageId)) return null;
        if (!ulong.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var workshopId) ||
            workshopId == 0)
            return null;

        var flag = parts[2].Trim();
        if (flag != "v" && flag != "u") return null;

        return new RecordedId(packageId, workshopId, flag == "v", CleanName(parts.Length == 4 ? parts[3] : null));
    }

    // --- Writing ---

    /// <summary>
    /// Records the Workshop id of one planned package id and writes the ids file when the record changed. A Ludeon mod,
    /// a text that is not a package id and the id 0 are not recorded. A null name keeps the name recorded before.
    /// </summary>
    internal void SetId(string packageId, ulong workshopId, bool verified, string? name)
    {
        if (StoreId(packageId, workshopId, verified, name)) WriteIds();
    }

    // Records the id in memory only, as SetId does. True when the record changed.
    private bool StoreId(string packageId, ulong workshopId, bool verified, string? name)
    {
        if (workshopId == 0 || IsLudeon(packageId) || !PlannedModListFile.IsPackageId(packageId)) return false;
        ids.TryGetValue(packageId, out var earlier);
        var recorded = new RecordedId(packageId, workshopId, verified, CleanName(name) ?? earlier?.Name);
        if (recorded == earlier) return false;
        ids[packageId] = recorded;
        return true;
    }

    // Names hold no tab or line break (CleanName), so every record is one line of four fields.
    private void WriteIds()
    {
        if (idsUnread)
        {
            if (!idsUnreadLogged)
                ServerLog.Log($"Mods: {IdsFileName} could not be read, so the server does not write it until a " +
                              "restart or reload reads it.");
            idsUnreadLogged = true;
            return;
        }

        var sb = new StringBuilder(IdsHeader).Append('\n');
        if (pinnedKey != null) sb.Append(PinnedMarker).Append(pinnedKey).Append('\n');
        foreach (var id in ids.Values.OrderBy(r => r.PackageId, StringComparer.OrdinalIgnoreCase))
            sb.Append(id.PackageId).Append('\t')
                .Append(id.WorkshopId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                .Append(id.Verified ? 'v' : 'u').Append('\t')
                .Append(id.Name ?? "").Append('\n');

        try
        {
            AtomicFile.WriteText(IdsFilePath, sb.ToString());
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not write {IdsFileName}: {e.GetType().Name}.");
        }
    }

    /// <summary>Removes both files and the list in memory. False, with a line in the log, when a file stays.</summary>
    public bool Clear()
    {
        mods = Array.Empty<PlannedMod>();
        ids.Clear();
        pinnedKey = null;
        Refusal = null;

        var planGone = TryDelete(FilePath, PlannedModListFile.FileName);
        var idsGone = TryDelete(IdsFilePath, IdsFileName);
        if (idsGone) idsUnread = false;
        var removed = planGone && idsGone;
        if (removed) ServerLog.Log("Mods: the planned list was removed.");
        return removed;
    }

    private static bool TryDelete(string path, string name)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not remove {name}: {e.GetType().Name}.");
            return false;
        }
    }

    // --- The joiner ---

    /// <summary>
    /// Whether the joiner's game is asked for the Workshop ids of its copies: a verified admin's, and in bootstrap
    /// mode with accounts off, everyone's (only the uploader's ids count later).
    /// </summary>
    public bool AsksIds(ServerPlayer joiner) =>
        IsVerifiedAdmin(joiner) || (server.BootstrapMode && server.accounts == null);

    /// <summary>
    /// The planned list for this joiner, or null when there is none, or when the joiner is not asked for ids and no
    /// planned mod has a Workshop id yet. It is verified when every known id came from the pin or a verified admin.
    /// </summary>
    public ServerPlannedModListPacket? PacketFor(ServerPlayer joiner)
    {
        if (!Present || Superseded) return null;

        var entries = Entries;
        var withId = entries.Where(e => e.WorkshopId != 0).ToList();
        var askIds = AsksIds(joiner);
        if (!askIds && withId.Count == 0) return null;

        return new ServerPlannedModListPacket
        {
            askIds = askIds,
            verified = withId.Count > 0 && withId.All(e => e.Verified),
            // Package ids come from the file reader, which allows 60 characters; the packet allows 64 bytes.
            mods = entries
                .Where(e => Encoding.UTF8.GetByteCount(e.PackageId) <= PlannedModData.MaxPackageIdBytes)
                .Take(ServerPlannedModListPacket.MaxMods)
                .Select(e => new PlannedModData
                {
                    packageId = e.PackageId,
                    name = PlannedModListFile.CutName(e.Name ?? ""),
                    workshopId = e.WorkshopId
                })
                .ToArray()
        };
    }

    // --- Reports ---

    /// <summary>
    /// A joiner's game sent the Workshop ids of its copies of the planned mods. A verified admin's ids count as
    /// verified. In bootstrap mode with accounts off, the report waits until the same connection uploads the world, and
    /// an asked empty report drops a waiting one. Any other report, or one that was not asked for, is ignored with a
    /// line in the log.
    /// </summary>
    public void OnReply(ServerPlayer reporter, bool asked, IReadOnlyList<ReportedModCopy> copies)
    {
        if (copies.Count == 0)
        {
            if (asked) held.Remove(reporter);
            return;
        }

        // A setup refusal has no game name; its identity names the account.
        var who = HistoryText.Clean(reporter.Username ?? reporter.Identity?.Name);

        if (asked && IsVerifiedAdmin(reporter))
        {
            Record(who, copies, verified: true);
        }
        else if (asked && server.BootstrapMode && server.accounts == null)
        {
            held[reporter] = copies.ToArray();
            ServerLog.Log($"Mods: {who}'s game sent Workshop ids for the planned list. They count when {who} uploads " +
                          "the world.");
        }
        else
        {
            ServerLog.Log($"Mods: ignored the Workshop ids that {who} sent for the planned list. Only an admin's game " +
                          "supplies them.");
        }
    }

    /// <summary>
    /// The world upload of this connection succeeded in bootstrap mode: the report held for it, if any, is recorded as
    /// not verified, since accounts are off. Reports held for other connections stay out of it.
    /// </summary>
    public void CommitUpload(ServerPlayer uploader)
    {
        if (!held.TryGetValue(uploader, out var copies)) return;
        held.Remove(uploader);
        if (!Present)
        {
            ServerLog.Log("Mods: the uploader's Workshop ids were dropped because no planned list is loaded.");
            return;
        }

        Record(HistoryText.Clean(uploader.Username), copies, verified: false);
    }

    /// <summary>The player left: a report held for them is dropped.</summary>
    public void Forget(ServerPlayer player) => held.Remove(player);

    /// <summary>
    /// The pin stored a list. When it equals the planned list, a line in the log, and the ids file keeps the planned
    /// list's key. When it differs from a planned list that an earlier pin matched, a line in the log: friends are no
    /// longer offered that list (Superseded).
    /// </summary>
    public void OnPinned(IReadOnlyList<ClientInitDataPacket.ModData> pinned)
    {
        if (SameIds(pinned))
        {
            ServerLog.Log($"Mods: the pinned list matches the planned list in {PlannedModListFile.FileName}.");
            var key = ListKey();
            if (pinnedKey == key) return;
            pinnedKey = key;
            WriteIds();
            Announce();
            return;
        }

        if (Present && pinnedKey != null && pinnedKey == ListKey())
            ServerLog.Log($"Mods: the pinned list no longer matches the planned list in {PlannedModListFile.FileName}, " +
                          "which an earlier pin matched, so friends are not offered it. Change the file, remove it " +
                          $"with mods plan clear, or offer it again by deleting the line that starts with {PinnedMarker}" +
                          $"in {IdsFileName} and running mods plan reload.");
        Announce();
    }

    /// <summary>
    /// The Workshop id that one game's copies of one package id give: copies with id 0 are dropped, an active copy
    /// gives its id, else a single id among the copies. Two or more ids and no active copy give null, and the two
    /// smallest ids as the conflict.
    /// </summary>
    public static ulong? Resolve(IReadOnlyList<ReportedModCopy> copiesOfOneId, out (ulong First, ulong Second)? conflict)
    {
        conflict = null;
        var known = copiesOfOneId.Where(c => c.workshopId != 0).ToList();
        foreach (var copy in known)
            if (copy.active)
                return copy.workshopId;

        var distinct = known.Select(c => c.workshopId).Distinct().OrderBy(id => id).ToList();
        if (distinct.Count == 0) return null;
        if (distinct.Count == 1) return distinct[0];
        conflict = (distinct[0], distinct[1]);
        return null;
    }

    // Records the ids that the copies give for the planned mods other than Ludeon's, with one write of the ids file.
    // A package id without an id, or with a conflict, keeps the id recorded before. who is cleaned for the log.
    private void Record(string who, IReadOnlyList<ReportedModCopy> copies, bool verified)
    {
        if (!Present) return;

        // The planned package ids in file order, once each.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var planned = mods.Where(m => !IsLudeon(m.PackageId) && seen.Add(m.PackageId)).Select(m => m.PackageId)
            .ToList();

        var groups = new Dictionary<string, List<ReportedModCopy>>(StringComparer.OrdinalIgnoreCase);
        foreach (var copy in copies)
        {
            if (copy.packageId == null || !seen.Contains(copy.packageId)) continue;
            if (!groups.TryGetValue(copy.packageId, out var group))
                groups[copy.packageId] = group = new List<ReportedModCopy>();
            group.Add(copy);
        }

        var resolved = 0;
        var changed = false;
        foreach (var packageId in planned)
        {
            if (!groups.TryGetValue(packageId, out var group)) continue;
            var shownId = HistoryText.Clean(packageId, PlannedModData.MaxPackageIdBytes);

            if (Resolve(group, out var conflict) is not { } workshopId)
            {
                if (conflict is { } both)
                    ServerLog.Log($"Mods: {who}'s game has copies of {shownId} with Workshop ids {both.First} and " +
                                  $"{both.Second}, and none is active. The planned list takes no Workshop id from it.");
                continue;
            }

            resolved++;
            ids.TryGetValue(packageId, out var earlier);
            if (earlier != null && earlier.WorkshopId != workshopId)
                ServerLog.Log($"Mods: the Workshop id of {shownId} in the planned list changed from " +
                              $"{earlier.WorkshopId} to {workshopId}, from {who}'s game.");

            // An unverified report of the same id leaves a verified record verified.
            var keepVerified = earlier != null && earlier.WorkshopId == workshopId && earlier.Verified;
            changed |= StoreId(packageId, workshopId, verified || keepVerified, NameOf(group, workshopId));
        }

        if (changed) WriteIds();
        ServerLog.Log($"Mods: {who}'s game gave Workshop ids for {resolved} of {planned.Count} planned mods.");
        Announce();
    }

    // The name of the copy that gave the id: an active one first.
    private static string? NameOf(List<ReportedModCopy> group, ulong workshopId) =>
        group.Where(c => c.workshopId == workshopId).OrderByDescending(c => c.active).First().name;

    // --- Status ---

    /// <summary>The planned list's lines for mods status: none without a list or a refusal.</summary>
    public IReadOnlyList<string> StatusLines()
    {
        if (Refusal != null)
            return new[] { $"Planned list: {PlannedModListFile.FileName} was refused: {Refusal}." };
        if (!Present) return Array.Empty<string>();

        var entries = Entries;
        var lines = new List<string>
        {
            $"Planned list: {entries.Count} mods, {entries.Count(e => e.WorkshopId != 0)} with a Workshop id. " +
            (MatchesPin ? "It matches the pinned list."
                : Superseded ? "An earlier pin matched it, so friends are not offered it."
                : "It is the next list.")
        };

        // Every joiner runs the Multiplayer mod already, so its id is never missing.
        var missing = entries
            .Where(e => e.WorkshopId == 0 && !IsLudeon(e.PackageId) && !ForkIds.IsFork(e.PackageId))
            .Select(e => HistoryText.Clean(e.PackageId, PlannedModData.MaxPackageIdBytes))
            .ToList();
        if (missing.Count > 0)
        {
            var named = string.Join(", ", missing.Take(MaxListedMissing));
            if (missing.Count > MaxListedMissing) named += $" and {missing.Count - MaxListedMissing} more";
            lines.Add($"Planned list: no Workshop id yet for {named}. An admin's game fills them in when it connects " +
                      "with these mods installed.");
        }

        // PacketFor marks the list verified only when every known id is, so one id that did not come from an admin
        // keeps the download button away from the whole list.
        var unverified = entries.Count(e => e.WorkshopId != 0 && !e.Verified);
        if (unverified > 0)
            lines.Add($"Planned list: {unverified} of its Workshop ids did not come from an admin, so friends cannot " +
                      "download the list yet. An admin's join replaces them.");

        return lines;
    }

    // --- Notice ---

    /// <summary>
    /// The notice for a planned list that players have not been told about, else null. A list counts when friends are
    /// offered it with a download (the rule of PacketFor for a friend): present, not superseded, not the pinned list,
    /// and every Workshop id verified. The first call of a run only records the list that stands in the file, verified
    /// or not. Bootstrap mode gives no notice.
    /// </summary>
    internal PlannedNotice? TakeNotice()
    {
        if (!noticeStarted)
        {
            noticeStarted = true;
            announcedKey = Present ? ListKey() : null;
            return null;
        }

        if (server.BootstrapMode || !Present || Superseded || MatchesPin) return null;
        var withId = Entries.Where(e => e.WorkshopId != 0).ToList();
        if (withId.Count == 0 || !withId.All(e => e.Verified)) return null;

        var key = ListKey();
        if (key == announcedKey) return null;
        announcedKey = key;

        var planned = new HashSet<string>(mods.Select(m => m.PackageId), StringComparer.OrdinalIgnoreCase);
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in InUseMods())
            if (m.packageIdNonUnique != null) inUse.Add(m.packageIdNonUnique);
        return new PlannedNotice(planned.Count(id => !inUse.Contains(id)), inUse.Count(id => !planned.Contains(id)),
            mods.Count);
    }

    // Tells every playing player and the webhook about a new planned list, once.
    private void Announce()
    {
        try
        {
            if (TakeNotice() is not { } notice) return;

            ServerLog.Log($"Mods: told the players about a new planned mod list ({notice.Added} new, " +
                          $"{notice.Removed} removed).");
            server.SendChat(notice.ChatLine);
            server.events.Raise("mods.planned", notice.EventText, data: new Dictionary<string, string>
            {
                ["added"] = notice.Added.ToString(CultureInfo.InvariantCulture),
                ["removed"] = notice.Removed.ToString(CultureInfo.InvariantCulture),
                ["mods"] = notice.Mods.ToString(CultureInfo.InvariantCulture)
            });
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not tell the players about the planned mod list: {e.GetType().Name}.");
        }
    }

    // The mods in use by the world, none before the server holds them.
    private IEnumerable<ClientInitDataPacket.ModData> InUseMods()
    {
        try
        {
            return server.InitData?.Mods ?? new List<ClientInitDataPacket.ModData>();
        }
        catch (Exception)
        {
            return new List<ClientInitDataPacket.ModData>();
        }
    }

    // --- Helpers ---

    // The pinned list, when the pin holds one.
    private List<ClientInitDataPacket.ModData>? PinnedMods()
    {
        if (server.modPin is not { Pinned: true } || server.InitData == null) return null;
        try
        {
            return server.InitData.Mods;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // A name from the ids file, an admin's game or the pin, kept as the file reader keeps one: tabs and line breaks
    // become spaces, other control characters are replaced, at most 256 bytes in UTF-8, and null when empty.
    private static string? CleanName(string? name)
    {
        if (name == null) return null;
        var spaced = name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
        var cut = PlannedModListFile.CutName(HistoryText.Clean(spaced, PlannedModListFile.MaxNameBytes));
        return cut.Length > 0 ? cut : null;
    }
}
