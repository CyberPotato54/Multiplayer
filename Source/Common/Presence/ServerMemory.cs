using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Multiplayer.Common.Presence;

/// <summary>What the client remembers of one colony at the last leave. Read only in the interface.</summary>
public sealed record ColonySnapshot(int FactionId, string Name, int Colonists, int Graves, int AgeDays, bool Held,
    int HistoryCount);

/// <summary>The view the player had: Kind is "map" or "world". SelectedThingId is 0 when nothing was selected.</summary>
public sealed record ViewMemory(string Kind, int MapId, float X, float Z, float Size, int SelectedThingId, long SavedUnix);

/// <summary>The local memory of one server and account. It lives on the player's PC and is never sent anywhere.</summary>
public sealed class ServerMemory
{
    public long LastLeaveUnix;
    public int LastJoinSeconds;
    public ViewMemory? View;
    public List<ColonySnapshot> Colonies = new();
}

/// <summary>The text file of a ServerMemory: line format v=1, one setting per line.</summary>
public static class ServerMemoryFile
{
    public const int MaxBytes = 8 * 1024;
    public const int MaxColonies = 64;
    public const int MaxNameLength = 40;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A name without the field separator or a line break, cut at 40 characters.</summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder();
        foreach (var c in name!)
        {
            if (c == '|' || c == '\r' || c == '\n') continue;
            sb.Append(c);
            if (sb.Length >= MaxNameLength) break;
        }

        return sb.ToString().Trim();
    }

    public static string Write(ServerMemory memory)
    {
        var sb = new StringBuilder();
        sb.Append("v=1\n");
        sb.Append("leave=").Append(memory.LastLeaveUnix.ToString(Inv)).Append('\n');
        sb.Append("join=").Append(memory.LastJoinSeconds.ToString(Inv)).Append('\n');
        var v = memory.View;
        if (v != null)
            sb.Append("view=").Append(v.Kind == "world" ? "world" : "map").Append(',').Append(v.MapId.ToString(Inv))
                .Append(',').Append(F(v.X)).Append(',').Append(F(v.Z)).Append(',').Append(F(v.Size)).Append(',')
                .Append(v.SelectedThingId.ToString(Inv)).Append(',').Append(v.SavedUnix.ToString(Inv)).Append('\n');
        var count = 0;
        foreach (var c in memory.Colonies)
        {
            if (count++ >= MaxColonies) break;
            sb.Append("colony=").Append(c.FactionId.ToString(Inv)).Append('|').Append(CleanName(c.Name)).Append('|')
                .Append(c.Colonists.ToString(Inv)).Append('|').Append(c.Graves.ToString(Inv)).Append('|')
                .Append(c.AgeDays.ToString(Inv)).Append('|').Append(c.Held ? '1' : '0').Append('|')
                .Append(c.HistoryCount.ToString(Inv)).Append('\n');
        }

        return sb.ToString();
    }

    public static ServerMemory Parse(string? text)
    {
        var memory = new ServerMemory();
        if (string.IsNullOrEmpty(text)) return memory;

        var bytes = Encoding.UTF8.GetBytes(text!);
        if (bytes.Length > MaxBytes) text = Encoding.UTF8.GetString(bytes, 0, MaxBytes);

        var lines = text!.Split('\n');
        if (lines[0].Trim() != "v=1") return memory;

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line.Substring(0, eq);
            var value = line.Substring(eq + 1);
            switch (key)
            {
                case "leave":
                    if (long.TryParse(value, NumberStyles.Integer, Inv, out var leave)) memory.LastLeaveUnix = leave;
                    break;
                case "join":
                    if (int.TryParse(value, NumberStyles.Integer, Inv, out var join)) memory.LastJoinSeconds = join;
                    break;
                case "view":
                    var view = ParseView(value);
                    if (view != null) memory.View = view;
                    break;
                case "colony":
                    if (memory.Colonies.Count >= MaxColonies) break;
                    var colony = ParseColony(value);
                    if (colony != null) memory.Colonies.Add(colony);
                    break;
            }
        }

        return memory;
    }

    private static string F(float f) => f.ToString("R", Inv);

    private static ViewMemory? ParseView(string value)
    {
        var p = value.Split(',');
        if (p.Length != 7) return null;
        if (p[0] != "map" && p[0] != "world") return null;
        if (!int.TryParse(p[1], NumberStyles.Integer, Inv, out var map)) return null;
        if (!float.TryParse(p[2], NumberStyles.Float, Inv, out var x)) return null;
        if (!float.TryParse(p[3], NumberStyles.Float, Inv, out var z)) return null;
        if (!float.TryParse(p[4], NumberStyles.Float, Inv, out var size)) return null;
        if (!int.TryParse(p[5], NumberStyles.Integer, Inv, out var thing)) return null;
        if (!long.TryParse(p[6], NumberStyles.Integer, Inv, out var saved)) return null;
        return new ViewMemory(p[0], map, x, z, size, thing, saved);
    }

    private static ColonySnapshot? ParseColony(string value)
    {
        var p = value.Split('|');
        if (p.Length != 7) return null;
        if (!int.TryParse(p[0], NumberStyles.Integer, Inv, out var id)) return null;
        if (!int.TryParse(p[2], NumberStyles.Integer, Inv, out var colonists)) return null;
        if (!int.TryParse(p[3], NumberStyles.Integer, Inv, out var graves)) return null;
        if (!int.TryParse(p[4], NumberStyles.Integer, Inv, out var age)) return null;
        if (p[5] != "0" && p[5] != "1") return null;
        if (!int.TryParse(p[6], NumberStyles.Integer, Inv, out var history)) return null;
        return new ColonySnapshot(id, CleanName(p[1]), colonists, graves, age, p[5] == "1", history);
    }
}
