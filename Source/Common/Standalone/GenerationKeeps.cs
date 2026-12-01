using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>
/// The sidecar history/keeps.toml: generations that carry a name without a rewritten manifest. [keeps] holds the
/// labels the server takes (auto-heal, auto-pin, auto-upgrade), [owner] holds the names the owner gave to a stored
/// generation. Pure parse and write; nothing here touches a file or throws.
/// </summary>
public sealed record GenerationKeeps(IReadOnlyDictionary<string, string> Auto, IReadOnlyDictionary<string, string> Owner)
{
    public const string FileName = "keeps.toml";

    public static GenerationKeeps Empty { get; } = new(new Dictionary<string, string>(), new Dictionary<string, string>());

    public bool IsEmpty => Auto.Count == 0 && Owner.Count == 0;

    /// <summary>The parsed sidecar, or Empty and a reason when anything about the text is wrong.</summary>
    public static GenerationKeeps Parse(string text, out string reason)
    {
        reason = "";
        try
        {
            if (Encoding.UTF8.GetByteCount(text) > HistoryLimits.KeepsFileMaxBytes)
            {
                reason = "keeps.toml is over 16 KiB";
                return Empty;
            }

            TomlTable root;
            try { root = Toml.ToModel(text); }
            catch (Exception)
            {
                reason = "keeps.toml does not parse";
                return Empty;
            }

            var auto = Section(root, "keeps", true, out reason);
            if (auto == null) return Empty;
            var owner = Section(root, "owner", false, out reason);
            if (owner == null) return Empty;
            foreach (var label in owner.Keys)
                if (auto.ContainsKey(label))
                {
                    reason = "a label is in both tables";
                    return Empty;
                }
            return new GenerationKeeps(auto, owner);
        }
        catch (Exception)
        {
            reason = "keeps.toml cannot be read";
            return Empty;
        }
    }

    private static Dictionary<string, string>? Section(TomlTable root, string name, bool wantAuto, out string reason)
    {
        reason = "";
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetValue(name, out var raw)) return result;
        if (raw is not TomlTable table)
        {
            reason = $"[{name}] is not a table";
            return null;
        }
        foreach (var pair in table)
        {
            var label = CheckpointLabel.Normalize(pair.Key);
            if (label == null || label != pair.Key || CheckpointLabel.IsReserved(label) ||
                CheckpointLabel.IsAuto(label) != wantAuto)
            {
                reason = $"[{name}] holds a label that does not belong there";
                return null;
            }
            if (pair.Value is not string id || !GenerationId.Pattern.IsMatch(id))
            {
                reason = $"[{name}] holds an id that is not a generation id";
                return null;
            }
            result[label] = id;
        }
        return result;
    }

    /// <summary>Sorted by label, so the same keeps give the same bytes.</summary>
    public string ToToml()
    {
        var sb = new StringBuilder();
        Write(sb, "keeps", Auto);
        Write(sb, "owner", Owner);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, string name, IReadOnlyDictionary<string, string> entries)
    {
        if (entries.Count == 0) return;
        if (sb.Length > 0) sb.Append('\n');
        sb.Append('[').Append(name).Append("]\n");
        foreach (var pair in entries.OrderBy(p => p.Key, StringComparer.Ordinal))
            sb.Append(pair.Key).Append(" = ").Append(TomlText.Quote(pair.Value)).Append('\n');
    }
}
