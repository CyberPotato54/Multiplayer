using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Tests;

// Addendum 3.9 (Task 24): the visit link changes what a tick computes, so the fork protocol revision rises past T4's
// 5701. It adds no packet and no command type. ProtocolNumberTest is the one place that pins the digits.
[TestFixture]
public class VisitLinkProtocolTest
{
    [Test]
    public void ForkProtocol_IsRaisedBeyondT4()
    {
        Assert.That(MpVersion.Protocol, Is.GreaterThanOrEqualTo(5702));
        Assert.That(MpVersion.Protocol % 100, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Packets_AreUnchanged()
    {
        // 61: the visit link adds none; the 53rd is the quit save's Server_QuitSave (protocol 5703), the planned
        // mod list adds two and the login adds four (ProtocolPinTest) and the pages add two.
        Assert.That((int)Packets.Count, Is.EqualTo(61));
        Assert.That((int)Packets.Max, Is.EqualTo(63));
    }

    [Test]
    public void CommandType_HasTheTwelveValuesInOrder()
    {
        Assert.That(Enum.GetNames<CommandType>(), Is.EqualTo(new[]
        {
            "GlobalTimeSpeed", "TimeSpeedVote", "PauseAll", "CreateJoinPoint", "InitPlayerData", "Sync", "DebugTools",
            "MapTimeSpeed", "Designator", "PlayerCount", "UnsafeActions", "Sitters",
        }));
        Assert.That(Enum.GetValues<CommandType>().Select(v => (int)v), Is.EqualTo(Enumerable.Range(0, 12)));
    }

    // A record of how the hash reacts, not a RED: it passes on any code. The real handler list exists only in the game
    // process, so FourMethods_AreSyncMethods pins the four names in the client's source, and a client of an older build
    // is refused at the def check.
    [Test]
    public void HandlerHash_ChangesWithTheFourEntries()
    {
        HandlerEntry[] today =
        [
            new(0, "SyncMethod", "Multiplayer.Client.TradingWindow", "CancelTradeSession",
                ["Multiplayer.Client.MpTradeSession"]),
            new(1, "SyncMethod", "Multiplayer.Client.Comp.MultiplayerGameComp", "SetGodMode",
                ["System.Int32", "System.Boolean"]),
            new(2, "SyncField", "RimWorld.Quest", "dismissed", []),
        ];
        string[] pair = ["System.Int32", "System.Int32"];
        HandlerEntry[] four =
        [
            new(3, "SyncMethod", "Multiplayer.Client.VisitLinkComp", "EndLink", pair),
            new(4, "SyncMethod", "Multiplayer.Client.VisitLinkComp", "KeepLink", pair),
            new(5, "SyncMethod", "Multiplayer.Client.VisitLinkComp", "LinkAgain", pair),
            new(6, "SyncMethod", "Multiplayer.Client.Comp.MultiplayerGameComp", "SetVisitLink", ["System.Boolean"]),
        ];

        var before = HandlerListHash.Compute(today, []);
        var after = HandlerListHash.Compute([..today, ..four], []);

        Assert.That(after.Count, Is.EqualTo(before.Count + 4));
        Assert.That(after.Hash, Is.Not.EqualTo(before.Hash));

        // Each of the four alone changes it too, so a build that lacks any one of them is told apart.
        foreach (var entry in four)
            Assert.That(HandlerListHash.Compute([..today, entry with { Position = 3 }], []).Hash,
                Is.Not.EqualTo(before.Hash), entry.Member);
    }
}
