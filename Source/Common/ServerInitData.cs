using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

public record ServerInitData(
    byte[] RawData,
    bool IncludeConfigs,
    string RwVersion,
    HashSet<int> DebugOnlySyncCmds,
    HashSet<int> HostOnlySyncCmds,
    (RoundModeEnum, RoundModeEnum) RoundModes,
    Dictionary<string, DefInfo> DefInfos
)
{
    private List<ClientInitDataPacket.ModData>? mods;

    /// The hash of the mod list the server pins; empty until one is set.
    public string ModsHash { get; init; } = "";

    /// The mod list decoded from RawData, on first use and then kept. Throws if RawData is not a valid list or
    /// inflates beyond the cap.
    public List<ClientInitDataPacket.ModData> Mods =>
        mods ??= ClientInitDataPacket.ModData.ListBinder.Deserialize(RawData);

    /// Decodes the mod list, so a list that cannot be read throws here and is never stored.
    public static ServerInitData FromNet(ClientInitDataPacket packet)
    {
        var initData = new ServerInitData(
            packet.rawMods, packet.includeConfigs, packet.rwVersion,
            packet.debugOnlySyncCmds.ToHashSet(),
            packet.hostOnlySyncCmds.ToHashSet(),
            (packet.modCtorRoundMode, packet.staticCtorRoundMode),
            packet.defInfos.ToDictionary(info => info.name,
                info => new DefInfo { count = info.count, hash = info.hash }));
        _ = initData.Mods;
        return initData;
    }
}
