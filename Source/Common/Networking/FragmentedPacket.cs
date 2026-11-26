using System;
using System.IO;

namespace Multiplayer.Common;

public record FragmentedPacket(
    Packets Id,
    MemoryStream Data,
    ushort ReceivedPartsCount,
    ushort ExpectedPartsCount,
    uint ReceivedSize,
    uint ExpectedSize)
{
    /// The buffer a packet starts with, on the server and on a client. It grows with the bytes that arrive, never past
    /// the declared total, so a header that claims a large total allocates nothing for it (final sweep L-14). A client
    /// takes the header from the server it joins, which may be a stranger's.
    internal const int InitialCapacity = 64 * 1024;

    internal MemoryStream Data { get; } = Data;
    public uint ReceivedSize { get; internal set; } = ReceivedSize;
    public ushort ReceivedPartsCount { get; internal set; } = ReceivedPartsCount;

    internal static FragmentedPacket Create(Packets id, ushort expectedPartsCount, uint expectedSize) =>
        new(id, new MemoryStream((int)Math.Min(expectedSize, InitialCapacity)), ReceivedPartsCount: 0,
            expectedPartsCount, 0, expectedSize);

    /// Appends one part. The caller has checked that it stays within ExpectedSize, so the buffer ends exactly at the
    /// declared total and GetBuffer returns the whole packet and nothing more.
    internal void Append(byte[] buffer, int offset, int count)
    {
        var needed = Data.Length + count;
        if (needed > Data.Capacity)
            Data.Capacity = (int)Math.Min(ExpectedSize, Math.Max(needed, 2L * Data.Capacity));
        Data.Write(buffer, offset, count);
        ReceivedSize += (uint)count;
        ReceivedPartsCount++;
    }
}
