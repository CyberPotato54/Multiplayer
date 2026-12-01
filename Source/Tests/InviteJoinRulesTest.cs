using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class InviteJoinRulesTest
{
    private const ulong Item = 3845506957;

    private static InviteData Invite(string build, ulong item = Item) => new("play.example.org", 30502, build, item);

    [Test]
    public void SameBuild_JoinsTheAddress()
    {
        var d = InviteJoinRules.Decide(Invite("0.1.2+aaa"), "0.1.2+aaa", true, Item, false);
        Assert.That(d, Is.EqualTo(new InviteJoinDecision(true, null)));
    }

    [Test]
    public void ServerNewer_WorkshopSameItem_OffersUpdate()
    {
        var d = InviteJoinRules.Decide(Invite("0.1.3+bbb"), "0.1.2+aaa", true, Item, false);

        Assert.That(d.JoinNow, Is.False);
        Assert.That(d.UpdateText, Does.StartWith(WorkshopTexts.Behind).And.Contain("0.1.3+bbb").And.Contain("0.1.2+aaa"));
    }

    [Test]
    public void ServerNewer_LocalInstall_JoinsAnyway() =>
        Assert.That(InviteJoinRules.Decide(Invite("0.1.3+bbb"), "0.1.2+aaa", false, Item, false).JoinNow, Is.True);

    [Test]
    public void ServerNewer_OtherItem_JoinsAnyway() =>
        Assert.That(InviteJoinRules.Decide(Invite("0.1.3+bbb", 1), "0.1.2+aaa", true, 2, false).JoinNow, Is.True);

    [Test]
    public void NoItemInTheInvite_JoinsAnyway() =>
        Assert.That(InviteJoinRules.Decide(Invite("0.1.3+bbb", 0), "0.1.2+aaa", true, 0, false).JoinNow, Is.True);

    [Test]
    public void ClientNewer_JoinsAnyway() =>
        Assert.That(InviteJoinRules.Decide(Invite("0.1.1+bbb"), "0.1.2+aaa", true, Item, false).JoinNow, Is.True);

    [Test]
    public void SteamLacksTheBuild_JoinsAnyway() =>
        Assert.That(InviteJoinRules.Decide(Invite("0.1.3+bbb"), "0.1.2+aaa", true, Item, true).JoinNow, Is.True);

    [Test]
    public void UnknownOrder_SameSimpleVersion_OffersUpdate()
    {
        var d = InviteJoinRules.Decide(Invite("0.1.2+aaa"), "0.1.2+bbb", true, Item, false);

        Assert.That(d.JoinNow, Is.False);
        Assert.That(d.UpdateText, Does.StartWith(WorkshopTexts.Differs));
    }

    [TestCase("2001:db8::1")]
    [TestCase("::1")]
    [TestCase("fe80::")]
    public void ServerNewer_IPv6_JoinsAnyway(string address)
    {
        // The pending join text cannot carry an IPv6 address, so no Update now is ever offered for one.
        var invite = new InviteData(address, 30502, "0.1.3+bbb", Item);
        Assert.That(InviteJoinRules.Decide(invite, "0.1.2+aaa", true, Item, false), Is.EqualTo(new InviteJoinDecision(true, null)));
    }
}
