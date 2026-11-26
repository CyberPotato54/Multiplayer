using Multiplayer.Common;

namespace Tests;

// Item 4 part 3: the last player's quit marks their colonies as leaving. A leaving colony is held while its member is still
// connected, so its pauses (reason leave) go out before the server stores the world.
[TestFixture]
public class LeaveHoldTest
{
    private LeaveFixture f = null!;
    [SetUp] public void SetUp() => f = new LeaveFixture();
    [TearDown] public void TearDown() => f.Dispose();

    [Test]
    public void BeginLeave_HoldsTheColony_WhileItsMemberIsConnected()
    {
        Assert.That(f.Policy.BeginLeave(f.Ann), Is.EqualTo(new[] { 14 }));
        Assert.That(f.Policy.IsAttended(14), Is.True);
        Assert.That(f.Policy.IsLeaving(14), Is.True);
        Assert.That(f.Policy.AnyLeaving, Is.True);
        Assert.That(f.Policy.IsColonyHeld(14), Is.True);
        Assert.That(f.Policy.PendingReason(6), Is.EqualTo("leave"));
        Assert.That(f.Policy.PendingReason(7), Is.EqualTo("leave"));
        Assert.That(f.Policy.LeavePausesPending([14]), Is.True);
    }

    [Test]
    public void BeginLeave_SendsR30AndANamedL417_Once()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Server.playerManager.SetDisconnected(f.Ann.conn, MpDisconnectReason.ClientLeft);
        Assert.That(f.Info.Count(l => l == OfflineTexts.L417(14, "ann", "6, 7")), Is.EqualTo(1));
        Assert.That(f.Info.Count(l => l.StartsWith("Offline: faction 14 has no player")), Is.EqualTo(1));
        Assert.That(AccountTestPlayers.Conn(f.Ann).ChatMessages.Count(m => m == "ann's colony is held while ann is away."),
            Is.EqualTo(1));
    }

    [Test]
    public void LeavePauses_GoOutInTheNextTicks_WithTheLeaveReason()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Tick(); f.Tick();
        Assert.That(f.Pauses(6), Has.Count.EqualTo(1));
        Assert.That(f.Pauses(7), Has.Count.EqualTo(1));
        Assert.That(f.Info.Count(l => l.StartsWith("Offline: sent a pause for map ") && l.EndsWith("(leave).")), Is.EqualTo(2));
        Assert.That(f.Policy.LeavePausesPending([14]), Is.False);
    }

    [Test]
    public void LeavePausesPending_IsOnlyForTheNamedColonies()
    {
        f.Policy.BeginLeave(f.Ann);
        Assert.That(f.Policy.LeavePausesPending([17]), Is.False);
        Assert.That(f.Policy.LeavePausesPending([]), Is.False);
    }

    [Test]
    public void NoMark_WithoutHoldMaps()
    {
        f.Dispose();
        f = new LeaveFixture(holdMaps: false);
        Assert.That(f.Policy.BeginLeave(f.Ann), Is.Empty);
        Assert.That(f.Policy.IsColonyHeld(14), Is.False);
        Assert.That(f.Policy.AnyLeaving, Is.False);
    }

    [Test]
    public void NoMark_WhenThePolicyIsInactive()
    {
        f.Dispose();
        f = new LeaveFixture(async: false);
        Assert.That(f.Policy.BeginLeave(f.Ann), Is.Empty);
        Assert.That(f.Policy.AnyLeaving, Is.False);
    }

    // Release needs a held colony: ann leaves, an admin releases their colony, and ann comes back on a new connection.
    [Test]
    public void NoMark_ForAReleasedColony()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Server.playerManager.SetDisconnected(f.Ann.conn, MpDisconnectReason.ClientLeft);
        Assert.That(f.Policy.Release(14, "console"), Is.True);
        var again = AccountTestPlayers.AddPlaying(f.Server, "ann");
        f.Pass(1);
        Assert.That(f.Policy.BeginLeave(again), Is.Empty);
        Assert.That(f.Policy.IsLeaving(14), Is.False);
    }

    [Test]
    public void TheMarkEnds_AtTheDisconnect_AndTheHoldStays()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Server.playerManager.SetDisconnected(f.Ann.conn, MpDisconnectReason.ClientLeft);
        Assert.That(f.Policy.IsLeaving(14), Is.False);
        Assert.That(f.Policy.IsColonyHeld(14), Is.True);
        Assert.That(f.Policy.PendingReason(6), Is.EqualTo("leave"));
    }

    [Test]
    public void TheMarkEnds_AfterTheGuard_WithALogLine_AndTheColonyIsAttendedAgain()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Pass(OfflinePolicy.LeaveGuardSeconds - 1);
        Assert.That(f.Policy.IsLeaving(14), Is.True);
        f.Pass(1);
        Assert.That(f.Policy.IsLeaving(14), Is.False);
        Assert.That(f.Policy.IsColonyHeld(14), Is.False);
        Assert.That(f.Info, Does.Contain(OfflineTexts.LeaveEnded(14, "ann", 300)));
    }

    // Review Focus 3.
    [Test]
    public void AnotherMemberPlaying_EndsTheMark()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Server.factionMemory!.AddMember("cid", "cid", 14, "test");
        AccountTestPlayers.AddPlaying(f.Server, "cid");
        f.Pass(1);
        Assert.That(f.Policy.IsLeaving(14), Is.False);
        Assert.That(f.Policy.IsColonyHeld(14), Is.False);
        Assert.That(f.Info, Does.Contain(OfflineTexts.LeaveTakenOver(14, "cid")));
    }

    [Test]
    public void TheMarkerHimself_PlayingOn_DoesNotEndTheMark()
    {
        f.Policy.BeginLeave(f.Ann);
        f.Pass(3);
        Assert.That(f.Policy.IsLeaving(14), Is.True);
        Assert.That(f.Policy.IsColonyHeld(14), Is.True);
    }
}
