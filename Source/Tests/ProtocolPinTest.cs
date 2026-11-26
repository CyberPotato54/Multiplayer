using Multiplayer.Common;

namespace Tests;

// The packet half of the pin. The number half lives in ProtocolNumberTest.
[TestFixture]
public class ProtocolPinTest
{
    [Test]
    public void PacketIds_AreUnchanged()
    {
        Assert.That((int)Packets.Count, Is.EqualTo(55));
        Assert.That((int)Packets.Server_PlannedModList, Is.EqualTo(53));
        Assert.That((int)Packets.Client_PlannedModIds, Is.EqualTo(54));
        Assert.That((int)Packets.Max, Is.EqualTo(63));
    }
}
