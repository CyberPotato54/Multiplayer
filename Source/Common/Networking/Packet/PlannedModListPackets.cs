namespace Multiplayer.Common.Networking.Packet;

public record struct PlannedModData : IPacketBufferable
{
    /// <summary>The wire cap of a package id in bytes, a little above the 60-character rule of the list file.</summary>
    public const int MaxPackageIdBytes = 64;

    public string packageId;
    public string name;
    // 0 means unknown
    public ulong workshopId;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref packageId, maxLength: PlannedModData.MaxPackageIdBytes);
        buf.Bind(ref name, maxLength: PlannedModListFile.MaxNameBytes);
        buf.Bind(ref workshopId);
    }
}

[PacketDefinition(Packets.Server_PlannedModList, allowFragmented: true)]
public record struct ServerPlannedModListPacket : IPacket
{
    public const int MaxMods = PlannedModListFile.MaxEntries;

    public bool askIds;
    public bool verified;
    public PlannedModData[] mods;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref askIds);
        buf.Bind(ref verified);
        buf.Bind(ref mods, BinderOf.Identity<PlannedModData>(), maxLength: MaxMods);
    }
}

public record struct ReportedModCopy : IPacketBufferable
{
    public string packageId;
    public string name;
    // 0 means unknown
    public ulong workshopId;
    public bool active;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref packageId, maxLength: PlannedModData.MaxPackageIdBytes);
        buf.Bind(ref name, maxLength: PlannedModListFile.MaxNameBytes);
        buf.Bind(ref workshopId);
        buf.Bind(ref active);
    }
}

[PacketDefinition(Packets.Client_PlannedModIds, allowFragmented: true)]
public record struct ClientPlannedModIdsPacket : IPacket
{
    public const int MaxCopies = 2000;

    public ReportedModCopy[] copies;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref copies, BinderOf.Identity<ReportedModCopy>(), maxLength: MaxCopies);
    }
}
