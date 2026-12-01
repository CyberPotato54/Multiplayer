using Multiplayer.Common;
using System.Reflection;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The drift heal asks a client to reload with ServerRequestRejoinPacket. The client cannot be referenced from this
// project, so these tests read its source and pin the answer, so that a change by another branch cannot break the
// heal silently. RejoinWiringTest pins the rejoin menu.
[TestFixture]
public class DriftHealWiringTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ClientPlayingState_AnswersTheRejoinPacketWithDoRejoin()
    {
        var body = Squash(ClientSource.Method("Networking/State/ClientPlayingState.cs", "ClientPlayingState",
            "HandleRequestRejoin").ToString());

        Assert.That(body, Does.Contain("Rejoiner.DoRejoin()"));
    }

    [Test]
    public void DoRejoin_SendsTheRejoinRequestBeforeLeavingTheGame()
    {
        var calls = ClientSource.Calls(ClientSource.Method("Session/Rejoiner.cs", "Rejoiner", "DoRejoin"));

        Assert.That(calls.IndexOf("Multiplayer.Client.Send"), Is.GreaterThanOrEqualTo(0));
        Assert.That(calls.IndexOf("ReturnToEntry"), Is.GreaterThan(calls.IndexOf("Multiplayer.Client.Send")));
    }

    [Test]
    public void ServerRequestRejoinPacket_IsBoundToItsPacketNumber()
    {
        var definition = typeof(ServerRequestRejoinPacket).GetCustomAttribute<PacketDefinitionAttribute>();

        Assert.That(definition, Is.Not.Null);
        Assert.That(definition!.packet, Is.EqualTo(Packets.Server_RequestRejoin));
    }
}
