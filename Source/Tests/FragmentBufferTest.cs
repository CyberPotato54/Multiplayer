using Multiplayer.Common;

namespace Tests;

/// Final sweep L-14: a fragment buffer grows with the bytes that arrive, on the server and on a client.
[TestFixture]
public class FragmentBufferTest
{
    [Test]
    public void Buffer_StartsSmallAndEndsAtTheDeclaredTotal()
    {
        const uint total = 300_000;
        var packet = FragmentedPacket.Create(Packets.Client_WorldDataUpload, 300, total);
        Assert.That(packet.Data.Capacity, Is.EqualTo(FragmentedPacket.InitialCapacity));

        var part = new byte[1000];
        for (var i = 0; i < total / part.Length; i++)
            packet.Append(part, 0, part.Length);

        Assert.That(packet.Data.Capacity, Is.EqualTo(total));
        Assert.That(packet.Data.GetBuffer(), Has.Length.EqualTo(total));
    }

    [Test]
    public void ClientSide_AllocatesNothingForAServersClaim()
    {
        // A client takes the header from the server it joins, which may be a stranger's.
        var packet = FragmentedPacket.Create(Packets.Server_WorldData, 2, ConnectionBase.MaxFragmentPacketTotalSize);

        Assert.That(packet.Data.Capacity, Is.LessThanOrEqualTo(FragmentedPacket.InitialCapacity));
    }
}
