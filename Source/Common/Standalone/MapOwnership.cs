using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

public enum ClaimState { Claimed, Assigned, Disputed }

public sealed record MapClaim(int MapId, int Faction, ClaimState State, string By, int Tick, string Utc,
    string? DisputedBy, int? DisputedFaction);

public enum ClaimResult { Added, Unchanged, Disputed, StillDisputed, AssignedElsewhere, ColonyFull, TableFull }

/// <summary>
/// Which colony owns which map, kept in Saved/mapowners.toml. It belongs to one world. Every change is written at once.
/// </summary>
public sealed class MapOwnership
{
    public const string FileName = "mapowners.toml";
    public const int MaxEntries = 64, MaxByLength = 32, FileVersion = 1;

    private readonly string savedDir;
    private readonly string path;
    private readonly Func<DateTime> utcNow;
    private readonly Func<int> maxPerFaction;
    private readonly SortedDictionary<int, MapClaim> entries = new();

    private MapOwnership(string savedDir, Func<DateTime> utcNow, Func<int> maxPerFaction)
    {
        this.savedDir = savedDir;
        path = Path.Combine(savedDir, FileName);
        this.utcNow = utcNow;
        this.maxPerFaction = maxPerFaction;
    }

    public bool FileExisted { get; private set; }

    public int Count => entries.Count;

    public IReadOnlyCollection<int> Factions =>
        entries.Values.Where(e => e.State != ClaimState.Disputed).Select(e => e.Faction).Distinct().OrderBy(f => f)
            .ToList();

    public IReadOnlyList<int> DisputedMaps =>
        entries.Values.Where(e => e.State == ClaimState.Disputed).Select(e => e.MapId).ToList();

    public MapClaim? Get(int mapId) => entries.TryGetValue(mapId, out var claim) ? claim : null;

    public int? OwnerOf(int mapId) =>
        entries.TryGetValue(mapId, out var claim) && claim.State != ClaimState.Disputed ? claim.Faction : null;

    /// <summary>
    /// True when the faction holds a map that an admin or the console assigned, or one claimed by a member that
    /// byIsVouchedMember accepts (the key in By). A claim by a player's own move proves nothing: any member can claim any map id.
    /// </summary>
    public bool HasTrustedMap(int factionId, Func<string, bool> byIsVouchedMember) =>
        entries.Values.Any(e => e.State != ClaimState.Disputed && e.Faction == factionId &&
                                (e.State == ClaimState.Assigned || byIsVouchedMember(e.By)));

    public IReadOnlyList<int> MapsOf(int factionId) =>
        entries.Values.Where(e => e.State != ClaimState.Disputed && e.Faction == factionId).Select(e => e.MapId)
            .ToList();

    /// <summary>The forms of by and disputedBy: an identity key, admin: and a key, console or control.</summary>
    public static bool IsValidBy(string? by)
    {
        if (by == null || by.Length > MaxByLength) return false;
        if (by == "console" || by == "control") return true;
        if (by.StartsWith("admin:", StringComparison.Ordinal)) by = by.Substring("admin:".Length);
        return AccountFile.KeyPattern.IsMatch(by);
    }

    // ---- Changes ----

    public ClaimResult Claim(int mapId, int factionId, string by, int tick)
    {
        RequireBy(by);
        if (entries.TryGetValue(mapId, out var entry))
        {
            if (entry.Faction == factionId) return ClaimResult.Unchanged;
            if (entry.State == ClaimState.Disputed)
                return entry.DisputedFaction == factionId ? ClaimResult.Unchanged : ClaimResult.StillDisputed;
            if (entry.State == ClaimState.Assigned) return ClaimResult.AssignedElsewhere;

            entries[mapId] = entry with
            {
                State = ClaimState.Disputed, DisputedBy = by, DisputedFaction = factionId
            };
            WriteNow();
            return ClaimResult.Disputed;
        }

        if (entries.Count >= MaxEntries) return ClaimResult.TableFull;
        if (entries.Values.Count(e => e.Faction == factionId) >= maxPerFaction()) return ClaimResult.ColonyFull;

        entries[mapId] = new MapClaim(mapId, factionId, ClaimState.Claimed, by, tick, EventText.Utc(utcNow()), null,
            null);
        WriteNow();
        return ClaimResult.Added;
    }

    public void Assign(int mapId, int factionId, string by, int tick)
    {
        RequireBy(by);
        entries[mapId] = new MapClaim(mapId, factionId, ClaimState.Assigned, by, tick, EventText.Utc(utcNow()), null,
            null);
        WriteNow();
    }

    public bool Remove(int mapId, string by)
    {
        if (!entries.Remove(mapId)) return false;
        ServerLog.Log($"Offline: removed the claim on map {mapId} ({by}).");
        WriteNow();
        return true;
    }

    /// <summary>
    /// Drops the claims recorded after tick. When a start set commands aside (setAsideFrom to setAsideTo), it drops the
    /// claims recorded in that range on a map madeBySetAside names, and those whose colony certainly did not exist at the
    /// join point (colonyIsNew); an open dispute by such a colony is closed (the claim it contested stands).
    ///
    /// The dispute rule has no tick bound: a dispute keeps the tick of the claim it contests, and none is stored for the
    /// dispute itself. If the start's file stayed (a table that could not be written) and a colony made after the resume
    /// tick, with an id at or above the join point's counter (or one the memory dropped), disputes a map before the next
    /// join point, a later start closes that valid dispute. The file never outlives a join point.
    /// </summary>
    public int DropNewerThan(int tick, int? setAsideFrom = null, Func<int, bool>? madeBySetAside = null,
        int setAsideTo = int.MaxValue, Func<int, bool>? colonyIsNew = null)
    {
        bool InSpan(MapClaim e) => setAsideFrom is { } from && e.Tick >= from && e.Tick <= setAsideTo;
        var dropped = RemoveWhere(e => e.Tick > tick || (InSpan(e) &&
                                       (madeBySetAside?.Invoke(e.MapId) != false || colonyIsNew?.Invoke(e.Faction) == true)),
            "the command log was cut");
        if (setAsideFrom == null || colonyIsNew == null) return dropped;

        var closed = entries.Values.Where(e => e is { State: ClaimState.Disputed, DisputedFaction: { } f } && colonyIsNew(f)).ToList();
        foreach (var e in closed)
        {
            entries[e.MapId] = e with { State = ClaimState.Claimed, DisputedBy = null, DisputedFaction = null };
            ServerLog.Log($"Offline: closed the dispute on map {e.MapId} (the colony that made it was made by commands that were set aside).");
        }

        if (closed.Count > 0) WriteNow();
        return dropped + closed.Count;
    }

    /// <summary>True when the file was read and what was dropped is written (or nothing was dropped).</summary>
    public bool CutIntact => !readFailed && !writeFailed;

    private bool readFailed, writeFailed;

    public int Prune(ICollection<int> liveMapIds, int previousJoinPointTick) =>
        RemoveWhere(e => !liveMapIds.Contains(e.MapId) && e.Tick <= previousJoinPointTick, "the map left the world");

    private int RemoveWhere(Func<MapClaim, bool> predicate, string reason)
    {
        var gone = entries.Values.Where(predicate).Select(e => e.MapId).ToList();
        if (gone.Count == 0) return 0;
        foreach (var id in gone)
        {
            entries.Remove(id);
            ServerLog.Log($"Offline: removed the claim on map {id} ({reason}).");
        }

        WriteNow();
        return gone.Count;
    }

    private static void RequireBy(string by)
    {
        if (!IsValidBy(by))
            throw new ArgumentException("by is outside the written forms: an identity key, admin: and a key, " +
                                        "console or control.", nameof(by));
    }

    // ---- File ----

    private void WriteNow()
    {
        try
        {
            Directory.CreateDirectory(savedDir);
            AtomicFile.WriteText(path, Serialize(), durable: true);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            writeFailed = true;
            ServerLog.Error($"Offline: could not write Saved/{FileName}: {e.Message}");
            return;
        }

        writeFailed = false;
    }

    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static string StateWord(ClaimState state) => state switch
    {
        ClaimState.Claimed => "claimed",
        ClaimState.Assigned => "assigned",
        _ => "disputed"
    };

    private string Serialize()
    {
        var sb = new StringBuilder();
        sb.Append("# Saved/mapowners.toml: which colony owns which map. Written by the server. It belongs to this world.\n");
        sb.Append("version = ").Append(FileVersion.ToString(CultureInfo.InvariantCulture)).Append("\n\n");
        foreach (var e in entries.Values)
        {
            sb.Append("[[map]]\n");
            sb.Append("id = ").Append(e.MapId.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("faction = ").Append(e.Faction.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("state = ").Append(Quote(StateWord(e.State))).Append('\n');
            sb.Append("by = ").Append(Quote(e.By)).Append('\n');
            sb.Append("tick = ").Append(e.Tick.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("utc = ").Append(Quote(e.Utc)).Append('\n');
            if (e.DisputedBy != null) sb.Append("disputedBy = ").Append(Quote(e.DisputedBy)).Append('\n');
            if (e.DisputedFaction != null)
                sb.Append("disputedFaction = ").Append(e.DisputedFaction.Value.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Reads the file. It never throws: a bad file is set aside and the table starts empty.</summary>
    public static MapOwnership Load(string savedDir, Func<DateTime> utcNow, Func<int> maxPerFaction)
    {
        var owners = new MapOwnership(savedDir, utcNow, maxPerFaction);
        try
        {
            owners.Read();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            owners.entries.Clear();
            owners.readFailed = true;
            ServerLog.Error($"Offline: could not read Saved/{FileName}: {e.Message}");
        }

        return owners;
    }

    private void Read()
    {
        if (!File.Exists(path)) return;
        FileExisted = true;
        var text = File.ReadAllText(path);

        var problem = TryParse(text);
        if (problem == null) return;

        entries.Clear();
        ServerLog.Error($"Offline: Saved/{FileName} is unreadable ({problem}). It is kept as {FileName}.bad and the " +
                        "server starts with no claims.");
        try
        {
            File.Copy(path, path + ".bad", true);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            readFailed = true;
            ServerLog.Error($"Offline: could not set Saved/{FileName} aside: {e.Message}");
        }
    }

    /// <summary>Fills entries. Returns null, or the reason of L412.</summary>
    private string? TryParse(string text)
    {
        var doc = Toml.Parse(text);
        if (doc.HasErrors)
        {
            foreach (var message in doc.Diagnostics)
                return $"it does not parse at line {message.Span.Start.Line + 1}";
            return "it does not parse at line 1";
        }

        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            return "it does not parse at line 1";
        }

        if (root.TryGetValue("version", out var version))
        {
            if (version is not long v) return "it does not parse at line 1";
            if (v > FileVersion) return $"version {v} is newer than {FileVersion}";
        }

        if (!root.TryGetValue("map", out var mapValue)) return null;
        if (mapValue is not TomlTableArray array) return "it does not parse at line 1";

        foreach (var table in array)
        {
            if (!TryReadEntry(table, out var claim)) continue;
            if (!entries.ContainsKey(claim.MapId) && entries.Count >= MaxEntries) continue;
            entries[claim.MapId] = claim;
        }

        return null;
    }

    private static bool TryReadEntry(TomlTable table, out MapClaim claim)
    {
        claim = null!;
        if (!table.TryGetValue("id", out var idValue) || idValue is not long id || id < 0 || id > int.MaxValue)
            return false;
        if (!table.TryGetValue("faction", out var factionValue) || factionValue is not long faction || faction < 0 ||
            faction > int.MaxValue)
            return false;
        if (!table.TryGetValue("by", out var byValue) || byValue is not string by || !IsValidBy(by)) return false;

        var tick = 0;
        if (table.TryGetValue("tick", out var tickValue))
        {
            if (tickValue is not long t || t < 0 || t > int.MaxValue) return false;
            tick = (int)t;
        }

        var utc = table.TryGetValue("utc", out var utcValue) && utcValue is string u ? u : "";

        var state = ClaimState.Disputed;
        if (table.TryGetValue("state", out var stateValue) && stateValue is string s)
            state = s == "claimed" ? ClaimState.Claimed : s == "assigned" ? ClaimState.Assigned : ClaimState.Disputed;

        string? disputedBy = null;
        if (table.TryGetValue("disputedBy", out var dbValue))
        {
            if (dbValue is not string db || !IsValidBy(db)) return false;
            disputedBy = db;
        }

        int? disputedFaction = null;
        if (table.TryGetValue("disputedFaction", out var dfValue))
        {
            if (dfValue is not long df || df < 0 || df > int.MaxValue) return false;
            disputedFaction = (int)df;
        }

        claim = new MapClaim((int)id, (int)faction, state, by, tick, utc, disputedBy, disputedFaction);
        return true;
    }
}
