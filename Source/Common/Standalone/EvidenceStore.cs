using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Multiplayer.Common.Networking.Packet;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>
/// The desyncs/ folder (spec 3.7, G23). One folder per incident, written under a .tmp name with incident.toml last and
/// renamed. Called from the evidence writer thread, and from the main thread at start before that thread exists.
/// </summary>
public class EvidenceStore
{
    private const string CreatedFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string TmpSuffix = ".tmp";

    public EvidenceStore(string dataDir)
    {
        Dir = Path.Combine(dataDir, "desyncs");
    }

    public string Dir { get; }

    public virtual IncidentInfo Write(DesyncEvidence e)
    {
        var tmp = Path.Combine(Dir, e.Incident + TmpSuffix);
        var final = Path.Combine(Dir, e.Incident);
        try
        {
            Directory.CreateDirectory(tmp);

            var files = new List<(string Path, long Bytes)>();
            void Put(string name, byte[] data)
            {
                AtomicFile.Write(Path.Combine(tmp, name), data);
                files.Add((name, data.Length));
            }

            var binder = BinderOf.Identity<SyncOpinion>();
            Put("reference.opinion.bin", binder.Serialize(e.ReferenceOpinion));
            Put("player.opinion.bin", binder.Serialize(e.PlayerOpinion));
            Put("summary.txt", new UTF8Encoding(false).GetBytes(DesyncSummary.Render(e.Incident, e.Player,
                e.Reference, e.Tick, e.Mismatch, e.ReferenceOpinion, e.PlayerOpinion)));
            if (e.Commands != null)
                Put("commands.bin", CommandsBytes(e.Commands));

            var commit = ToToml(e, files);
            AtomicFile.Write(Path.Combine(tmp, "incident.toml"), new UTF8Encoding(false).GetBytes(commit));

            Directory.Move(tmp, final);
        }
        catch
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            throw;
        }

        GenerationId.TryParse(e.Incident, out var seq, out _);
        return new IncidentInfo(e.Incident, seq, e.CreatedUtc, e.Tick, e.Player, e.Reference, e.Mismatch,
            FolderBytes(final));
    }

    public virtual bool AddTraces(TraceEvidence t)
    {
        var dir = Path.Combine(Dir, t.Incident);
        if (!Directory.Exists(dir)) return false;
        AtomicFile.Write(Path.Combine(dir, "traces.gz"), t.Traces);
        AtomicFile.Write(Path.Combine(dir, "jitted.gz"), t.Jitted);
        return true;
    }

    /// <summary>Removes incidents by the three rules in order. Returns what was removed.</summary>
    public virtual (int Count, long Bytes) Prune(EvidenceOptions s)
    {
        var all = List().ToList();                       // newest first
        var removed = new List<IncidentInfo>();

        void Remove(IncidentInfo info)
        {
            all.Remove(info);
            removed.Add(info);
            Directory.Delete(Path.Combine(Dir, info.Id), true);
        }

        var perAccount = Math.Max(2, s.MaxIncidents / 4);
        foreach (var group in all.GroupBy(i => i.Player.ToLowerInvariant()).ToList())
            foreach (var old in group.Skip(perAccount).ToList())
                Remove(old);

        while (all.Count > s.MaxIncidents)
            Remove(all[all.Count - 1]);

        var limit = (long)s.MaxTotalMiB * 1024 * 1024;
        while (all.Count > 0 && all.Sum(i => i.Bytes) > limit)
        {
            var heaviest = all.GroupBy(i => i.Player.ToLowerInvariant())
                .OrderByDescending(g => g.Sum(i => i.Bytes)).First();
            Remove(heaviest.Last());
        }

        return (removed.Count, removed.Sum(i => i.Bytes));
    }

    public IReadOnlyList<IncidentInfo> List()
    {
        var result = new List<IncidentInfo>();
        if (!Directory.Exists(Dir)) return result;
        foreach (var dir in Directory.GetDirectories(Dir))
        {
            var name = Path.GetFileName(dir);
            if (name.EndsWith(TmpSuffix, StringComparison.Ordinal)) continue;
            var info = TryRead(dir, name);
            if (info != null) result.Add(info);
        }
        return result.OrderByDescending(i => i.Seq).ToList();
    }

    public int HighestSeq()
    {
        var highest = 0;
        if (!Directory.Exists(Dir)) return 0;
        foreach (var dir in Directory.GetDirectories(Dir))
        {
            var seq = GenerationId.SeqOfEntry(Path.GetFileName(dir));
            if (seq.HasValue && seq.Value > highest) highest = seq.Value;
        }
        return highest;
    }

    public void DeleteTmp()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var dir in Directory.GetDirectories(Dir, "*" + TmpSuffix))
            Directory.Delete(dir, true);
    }

    private static IncidentInfo? TryRead(string dir, string name)
    {
        try
        {
            var path = Path.Combine(dir, "incident.toml");
            if (!File.Exists(path)) return null;
            var root = Toml.ToModel(File.ReadAllText(path, Encoding.UTF8));
            if (!GenerationId.TryParse(name, out var seq, out _)) return null;
            if (!Str(root, "id", out var id) || id != name) return null;
            if (!Str(root, "createdUtc", out var created) || !DateTime.TryParseExact(created, CreatedFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var createdUtc)) return null;
            if (!root.TryGetValue("tick", out var tick) || tick is not long tickValue) return null;
            Str(root, "player", out var player);
            Str(root, "reference", out var reference);
            Str(root, "mismatch", out var mismatch);
            return new IncidentInfo(id, seq, createdUtc, (int)tickValue, player, reference, mismatch,
                FolderBytes(dir));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool Str(TomlTable table, string key, out string value)
    {
        if (table.TryGetValue(key, out var raw) && raw is string s)
        {
            value = s;
            return true;
        }
        value = "";
        return false;
    }

    private static long FolderBytes(string dir) =>
        Directory.GetFiles(dir).Sum(f => new FileInfo(f).Length);

    private static byte[] CommandsBytes(IReadOnlyList<(int MapId, byte[][] Cmds)> maps)
    {
        var writer = new ByteWriter();
        var ordered = maps.OrderBy(m => m.MapId).ToList();
        writer.WriteInt32(ordered.Count);
        foreach (var (mapId, cmds) in ordered)
        {
            writer.WriteInt32(mapId);
            writer.WriteInt32(cmds.Length);
            foreach (var cmd in cmds)
                writer.WritePrefixedBytes(cmd);
        }
        return writer.ToArray();
    }

    private static string ToToml(DesyncEvidence e, List<(string Path, long Bytes)> files)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void Line(string key, string value) => sb.Append(key).Append(" = ").Append(value).Append('\n');
        Line("format", "1");
        Line("id", TomlText.Quote(e.Incident));
        Line("kind", TomlText.Quote("detected"));
        Line("createdUtc", TomlText.Quote(e.CreatedUtc.ToUniversalTime().ToString(CreatedFormat, inv)));
        Line("tick", e.Tick.ToString(inv));
        Line("gameTick", e.GameTick.ToString(inv));
        Line("mismatch", TomlText.Quote(e.Mismatch));
        Line("reference", TomlText.Quote(e.Reference));
        Line("player", TomlText.Quote(e.Player));
        Line("mode", TomlText.Quote(e.Mode));
        Line("serverVersion", TomlText.Quote(e.ServerVersion));
        Line("generation", TomlText.Quote(e.Generation));
        Line("worldSha256", TomlText.Quote(e.WorldSha256));
        Line("modsHash", TomlText.Quote(e.ModsHash));
        Line("commands", TomlText.Quote(e.Commands != null
            ? "included"
            : "skipped: " + e.CommandBytes.ToString(inv) + " bytes"));
        Line("bytes", files.Sum(f => f.Bytes).ToString(inv));
        foreach (var (path, bytes) in files)
        {
            sb.Append('\n').Append("[[file]]\n");
            Line("path", TomlText.Quote(path));
            Line("bytes", bytes.ToString(inv));
        }
        return sb.ToString();
    }
}
