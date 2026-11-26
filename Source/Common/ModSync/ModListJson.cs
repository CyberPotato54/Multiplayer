using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>The modlist.json the mods export command writes, for the drift watch, the rig and the guide.</summary>
public static class ModListJson
{
    public const string FileName = "modlist.json";

    public static string Build(string rwVersion, string listHash, DateTime? pinnedUtc,
        IEnumerable<ClientInitDataPacket.ModData> mods)
    {
        var sb = new StringBuilder();
        sb.Append("{\n  \"format\": 1,\n  \"rwVersion\": ").Append(Quote(rwVersion));
        sb.Append(",\n  \"listHash\": ").Append(Quote(listHash));
        sb.Append(",\n  \"pinnedUtc\": ").Append(pinnedUtc is { } t
            ? Quote(t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            : "null");
        sb.Append(",\n  \"mods\": [");

        var first = true;
        foreach (var mod in mods)
        {
            sb.Append(first ? "\n" : ",\n");
            first = false;
            sb.Append("    { \"name\": ").Append(Quote(mod.name));
            sb.Append(", \"packageId\": ").Append(Quote(mod.packageIdNonUnique));
            sb.Append(", \"workshopId\": ").Append(mod.publishedFileId == 0
                ? "null"
                : Quote(mod.publishedFileId.ToString(CultureInfo.InvariantCulture)));
            sb.Append(", \"source\": ").Append(Quote(SourceName(mod.source)));
            sb.Append(", \"files\": ").Append(mod.files.Count.ToString(CultureInfo.InvariantCulture));
            sb.Append(" }");
        }

        sb.Append(first ? "]\n}\n" : "\n  ]\n}\n");
        return sb.ToString();
    }

    private static string SourceName(ClientInitDataPacket.ModSource source) => source switch
    {
        ClientInitDataPacket.ModSource.SteamWorkshop => "Workshop",
        ClientInitDataPacket.ModSource.ModsFolder => "Mods folder",
        ClientInitDataPacket.ModSource.OfficialModsFolder => "Official",
        _ => "Unknown",
    };

    private static string Quote(string? text)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in text ?? "")
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }

        return sb.Append('"').ToString();
    }
}
