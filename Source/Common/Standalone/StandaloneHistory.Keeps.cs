using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Multiplayer.Common;

public enum KeepOutcome { Kept, Already, Held, NoGeneration, Off }

/// <summary>
/// Named keeps (history/keeps.toml). A keep names a stored generation without a rewritten manifest and without a join
/// point, so no player waits for it. The auto labels belong to server code, the owner labels to checkpoint latest.
/// </summary>
public sealed partial class StandaloneHistory
{
    private GenerationKeeps keeps = GenerationKeeps.Empty;

    private const int OwnerKeepsMax = 16;

    public string KeepsPath => Path.Combine(HistoryDir, GenerationKeeps.FileName);

    /// <summary>The names the sidecar gives a stored generation, space separated and sorted, or "".</summary>
    private string KeepNamesOf(string id)
    {
        if (keeps.IsEmpty) return "";
        var names = keeps.Auto.Concat(keeps.Owner).Where(p => p.Value == id).Select(p => p.Key)
            .OrderBy(n => n, StringComparer.Ordinal);
        return string.Join(" ", names);
    }

    /// <summary>
    /// Reads history/keeps.toml after the index. A file that does not parse or breaks a rule gives no keeps; an entry
    /// whose generation is not stored is dropped and logged once. Never throws.
    /// </summary>
    private void LoadKeeps()
    {
        keeps = GenerationKeeps.Empty;
        try
        {
            if (!File.Exists(KeepsPath)) return;
            if (new FileInfo(KeepsPath).Length > HistoryLimits.KeepsFileMaxBytes)
            {
                ServerLog.Error("History: ignored keeps.toml: the file is over 16 KiB.");
                SetBadKeepsAside();
                return;
            }
            var parsed = GenerationKeeps.Parse(new UTF8Encoding(false).GetString(File.ReadAllBytes(KeepsPath)), out var reason);
            if (reason.Length > 0)
            {
                ServerLog.Error($"History: ignored keeps.toml: {reason}.");
                SetBadKeepsAside();
                return;
            }

            var auto = new Dictionary<string, string>(StringComparer.Ordinal);
            var owner = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (table, target) in new[] { (parsed.Auto, auto), (parsed.Owner, owner) })
                foreach (var pair in table)
                {
                    if (index.TryGetValue(pair.Value, out var m) && !m.Staged) target[pair.Key] = pair.Value;
                    else ServerLog.Error($"History: keeps.toml names generation {pair.Value}, which is gone.");
                }
            keeps = new GenerationKeeps(auto, owner);
        }
        catch (Exception e)
        {
            keeps = GenerationKeeps.Empty;
            ServerLog.Error($"History: ignored keeps.toml: {ErrorName(e)}.");
        }
    }

    // A keeps.toml that cannot be used is moved to keeps.toml.bad before the next write replaces it, so the names it held
    // can be read and put back by hand. Until then the generations it named are not protected.
    private void SetBadKeepsAside()
    {
        try
        {
            // keeps.toml.bad, then keeps.toml.bad2 to .bad5: an earlier bad file is never overwritten. After five, the last is replaced.
            var target = KeepsPath + ".bad";
            for (var n = 2; File.Exists(target) && n <= 5; n++) target = KeepsPath + ".bad" + n.ToString(CultureInfo.InvariantCulture);
            Files.RenameFile(KeepsPath, target);
            ServerLog.Error($"History: moved keeps.toml to {Path.GetFileName(target)}. The generations it named are not kept until a new keep is made.");
        }
        catch (Exception e)
        {
            ServerLog.Error($"History: keeps.toml could not be moved aside ({ErrorName(e)}). The generations it named are not kept.");
        }
    }

    private void WriteKeeps(GenerationKeeps next)
    {
        // Entries of generations that are gone leave with this write.
        var auto = next.Auto.Where(p => index.ContainsKey(p.Value)).ToDictionary(p => p.Key, p => p.Value);
        var owner = next.Owner.Where(p => index.ContainsKey(p.Value))
            .OrderByDescending(p => index[p.Value].Seq).Take(OwnerKeepsMax).ToDictionary(p => p.Key, p => p.Value);
        var clean = new GenerationKeeps(auto, owner);
        var bytes = new UTF8Encoding(false).GetBytes(clean.ToToml());
        var before = File.Exists(KeepsPath) ? new FileInfo(KeepsPath).Length : 0;
        Files.WriteFile(KeepsPath, bytes, true);
        usedBytes = Math.Max(0, usedBytes - before + bytes.LongLength);
        keeps = clean;
    }

    /// <summary>The bytes of maps/N.dat of a stored generation, or null when absent, too large or unreadable.</summary>
    internal byte[]? ReadStoredMap(string id, int mapId, long maxBytes)
    {
        try
        {
            if (!index.ContainsKey(id)) return null;
            var path = Path.Combine(HistoryDir, id, "maps", mapId.ToString(CultureInfo.InvariantCulture) + ".dat");
            if (!File.Exists(path) || new FileInfo(path).Length > maxBytes) return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception) { return null; }
    }

    private GenerationInfo? Newest(int beforeTick) =>
        List().FirstOrDefault(g => g.Tick <= beforeTick);

    /// <summary>
    /// Moves an auto label to the newest stored generation whose tick is at most beforeTick (int.MaxValue: the newest).
    /// Does nothing when history is off, the server is in bootstrap mode, no generation fits, the label already sits on
    /// that generation, or, for auto-heal, the label is younger than [desync] stormMinutes: the point from before a
    /// storm must not move onto a newer and possibly bad generation. Server thread. Never throws.
    /// </summary>
    public KeepOutcome KeepAuto(string label, int beforeTick, string why)
    {
        try
        {
            if (!CheckpointLabel.IsAuto(label) || !Options.Enabled || server.BootstrapMode) return KeepOutcome.Off;
            var target = Newest(beforeTick);
            if (target == null)
            {
                ServerLog.Detail($"History: no generation to keep as \"{label}\".");
                return KeepOutcome.NoGeneration;
            }

            if (keeps.Auto.TryGetValue(label, out var existing))
            {
                if (existing == target.Id) return KeepOutcome.Already;
                if (label == "auto-heal" && index.TryGetValue(existing, out var old) &&
                    server.UtcNow() - old.CreatedUtc < TimeSpan.FromMinutes(DesyncSettings.Of(server).StormMinutes))
                {
                    ServerLog.Detail($"History: \"{label}\" stays on generation {existing}: it is younger than the storm window.");
                    return KeepOutcome.Held;
                }
            }

            var auto = new Dictionary<string, string>(keeps.Auto) { [label] = target.Id };
            WriteKeeps(new GenerationKeeps(auto, keeps.Owner));

            var text = OwnerSafetyTexts.Kept(target.Seq, label, why, target.Tick);
            ServerLog.Log(text);
            server.events.Raise("rollback.kept", text, data: new Dictionary<string, string>
            {
                ["generation"] = target.Id,
                ["label"] = label,
                ["tick"] = target.Tick.ToString(CultureInfo.InvariantCulture),
                ["why"] = why,
            });
            return KeepOutcome.Kept;
        }
        catch (Exception e)
        {
            ServerLog.Error($"History: could not keep a generation as \"{label}\": {ErrorName(e)}.");
            return KeepOutcome.Off;
        }
    }

    /// <summary>Names the newest stored generation with an owner label. Null when none is stored. Throws on a write failure.</summary>
    public GenerationInfo? KeepOwner(string label)
    {
        var target = List().FirstOrDefault();
        if (target == null) return null;
        var owner = new Dictionary<string, string>(keeps.Owner) { [label] = target.Id };
        WriteKeeps(new GenerationKeeps(keeps.Auto, owner));
        return List().First(g => g.Id == target.Id);
    }
}
