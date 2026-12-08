using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class RejoinTargetTest
{
    [TestCase("lnl:play.example.net:30502", "play.example.net")]
    [TestCase("lnl:10.0.0.5:30502", "10.0.0.5")]
    [TestCase("lnl:play.example.net", "play.example.net")]
    [TestCase("lnl:[::1]:30502", "[::1]")]
    [TestCase("lnl:[2001:db8::1]", "[2001:db8::1]")]
    // 0.1.2 saved an IPv6 server's text without brackets: the host is the address, not the part up to its first colon.
    [TestCase("lnl:2001:db8::1:5100", "[2001:db8::1]")]
    [TestCase("lnl:::1:30502", "[::1]")]
    [TestCase("lnl:2001:db8::1", "[2001:db8::1]")]
    [TestCase("lnl:1.2.3.4:5100", "1.2.3.4")]
    [TestCase("lnl:host.example", "host.example")]
    [TestCase("steam:76561190000000000", "Steam")]
    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase("xyz", null)]
    public void HostOf(string? connect, string? expected) =>
        Assert.That(ConnectionText.HostOf(connect), Is.EqualTo(expected));

    [Test]
    public void ShouldRemember()
    {
        Assert.That(RejoinTarget.ShouldRemember(true, "lnl:a:1"), Is.True);
        Assert.That(RejoinTarget.ShouldRemember(false, "lnl:a:1"), Is.False);
        Assert.That(RejoinTarget.ShouldRemember(true, "steam:1"), Is.False);
        Assert.That(RejoinTarget.ShouldRemember(true, null), Is.False);
    }

    [Test]
    public void MenuName_StripsTagsAndBreaks() =>
        Assert.That(RejoinTarget.MenuName("<color=red>Red</color>\nBase", "lnl:a:1"), Is.EqualTo("Red Base"));

    [Test]
    public void MenuName_CutsLongNames()
    {
        var name = RejoinTarget.MenuName(new string('x', 300), "lnl:a:1");
        Assert.That(name, Is.EqualTo(new string('x', 37) + "..."));
        Assert.That(name, Has.Length.EqualTo(RejoinTarget.MaxNameLength));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("<b></b>")]
    [TestCase(null)]
    public void MenuName_FallsBackToTheHost(string? name) =>
        Assert.That(RejoinTarget.MenuName(name, "lnl:play.example.net:30502"), Is.EqualTo("play.example.net"));

    [Test]
    public void MenuLabel_AndTooltip()
    {
        Assert.That(RejoinTexts.MenuLabel("Red Base"), Is.EqualTo("Join Red Base"));
        var tip = RejoinTexts.Tooltip("play.example.net");
        Assert.That(tip, Is.EqualTo("Joins play.example.net with your saved login. Hold Shift to open the login window."));
        Assert.That(tip, Does.Not.Contain("—"));
    }

    [Test]
    public void OpensOnDirect()
    {
        Assert.That(RejoinTarget.OpensOnDirect(""), Is.False);
        Assert.That(RejoinTarget.OpensOnDirect(null), Is.False);
        Assert.That(RejoinTarget.OpensOnDirect("lnl:a:1"), Is.True);
    }
}
