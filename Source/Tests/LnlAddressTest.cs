using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LnlAddressTest
{
    private const int Default = MultiplayerServer.DefaultPort;

    private static (bool ok, string host, int port) Parse(string text) =>
        (LnlAddress.TryParse(text, Default, out var host, out var port), host, port);

    [TestCase("", "127.0.0.1", Default)]
    [TestCase("host", "host", Default)]
    [TestCase("host:5100", "host", 5100)]
    [TestCase("host:", "host", Default)]
    [TestCase("1.2.3.4:5100", "1.2.3.4", 5100)]
    [TestCase("[::1]:5100", "::1", 5100)]
    [TestCase("[::1]", "::1", Default)]
    [TestCase("[2001:db8::1]:65535", "2001:db8::1", 65535)]
    [TestCase("[2001:db8::1]:1", "2001:db8::1", 1)]
    public void ReadsTheTexts012ReadAndTheBracketedForm(string text, string host, int port) =>
        Assert.That(Parse(text), Is.EqualTo((true, host, port)));

    [TestCase("[1.2.3.4]:5100")]
    [TestCase("[::1")]
    [TestCase("[::1]x")]
    [TestCase("[::1]:0")]
    [TestCase("[::1]:65536")]
    [TestCase("[::1]:")]
    [TestCase("[::1]:12a")]
    [TestCase("[host]:5100")]
    [TestCase("not:an:address")]
    [TestCase("a:b:5100")]
    public void RejectsWhatIsNotAnAddress(string text) => Assert.That(Parse(text).ok, Is.False);

    // 0.1.2 wrote an IPv6 host unbracketed, with ":port" last. The last-colon rule reads it as the writer meant.
    [TestCase("2001:db8::1:5100", "2001:db8::1", 5100)]
    [TestCase("::1:5100", "::1", 5100)]
    [TestCase("2001:db8::1", "2001:db8::1", Default)]
    [TestCase("::1", "::1", Default)]
    [TestCase("1:2:3:4:5:6:7:8", "1:2:3:4:5:6:7:8", Default)]
    public void ReadsAnOldUnbracketedText(string text, string host, int port) =>
        Assert.That(Parse(text), Is.EqualTo((true, host, port)));

    [Test]
    public void Format_BracketsAnIPv6Host()
    {
        Assert.That(LnlAddress.Format("::1", 5100), Is.EqualTo("[::1]:5100"));
        Assert.That(LnlAddress.Format("host", 5100), Is.EqualTo("host:5100"));
        Assert.That(LnlAddress.Format("1.2.3.4", 5100), Is.EqualTo("1.2.3.4:5100"));
        Assert.That(LnlAddress.Format("[::1]", 5100), Is.EqualTo("[::1]:5100"));
    }

    [TestCase("host", 5100)]
    [TestCase("1.2.3.4", 30502)]
    [TestCase("::1", 5100)]
    [TestCase("2001:db8::1", 65535)]
    [TestCase("2001:db8::1", 1)]
    [TestCase("fe80::1:2", 7)]
    public void RoundTrip(string host, int port) =>
        Assert.That(Parse(LnlAddress.Format(host, port)), Is.EqualTo((true, host, port)));

    [TestCase("lnl:2001:db8::1:5100", "lnl:[2001:db8::1]:5100")]
    [TestCase("lnl:::1", "lnl:[::1]:30502")]
    [TestCase("lnl:[::1]:5100", "lnl:[::1]:5100")]
    [TestCase("lnl:host:5100", "lnl:host:5100")]
    [TestCase("lnl:1.2.3.4:5100", "lnl:1.2.3.4:5100")]
    [TestCase("lnl:host", "lnl:host")]
    [TestCase("steam:123", "steam:123")]
    [TestCase("junk", "junk")]
    [TestCase("lnl:not:an:address", "lnl:not:an:address")]
    public void Canonical(string connect, string expected) =>
        Assert.That(ConnectionText.Canonical(connect), Is.EqualTo(expected));

    // ---- 0.1.2's parser dropped empty parts, so "host::5100" read as host and port 5100 (a sensible target): still read so.
    [TestCase("host::5100", "host", 5100)]
    [TestCase("host:5100:", "host", 5100)]
    [TestCase("host::", "host", Default)]
    [TestCase("play.example.net::30502", "play.example.net", 30502)]
    public void ReadsTheOddTextsThat012ReadAsHostAndPort(string text, string host, int port) =>
        Assert.That(Parse(text), Is.EqualTo((true, host, port)));

    // The same port rule on every path (1 to 65535, digits only), and no text whose host would be a port or a bracket.
    [TestCase("host:0")]
    [TestCase("host:99999")]
    [TestCase("host:65536")]
    [TestCase("host:-5")]
    [TestCase("host:12a")]
    [TestCase(":30502")]
    [TestCase("a]:1")]
    [TestCase("[]:1")]
    [TestCase("[fe80::1%eth0]:1")]
    [TestCase("[::1]:99999")]
    public void RejectsABadPortOrAHostThatIsNotOne(string text) => Assert.That(Parse(text).ok, Is.False);

    // A bare text that ends in a number reads as address plus port (the last-colon rule), because every 0.1.2 writer
    // appended ":port" to the address. The new writer always brackets, so only a hand-typed bare address meets this.
    [Test]
    public void ABareAddressWithANumericTail_ReadsAsAddressAndPort()
    {
        Assert.That(Parse("fe80::1:2"), Is.EqualTo((true, "fe80::1", 2)));
        Assert.That(Parse("[fe80::1:2]"), Is.EqualTo((true, "fe80::1:2", Default)), "brackets name the address itself");
    }

    [TestCase("::ffff:1.2.3.4", "::ffff:1.2.3.4", Default)]
    [TestCase("[::ffff:1.2.3.4]:5100", "::ffff:1.2.3.4", 5100)]
    [TestCase("::ffff:1.2.3.4:30502", "::ffff:1.2.3.4", 30502)]
    [TestCase("2001:DB8::1:5100", "2001:DB8::1", 5100)]
    public void ReadsAnAddressWithAnIPv4Tail(string text, string host, int port) =>
        Assert.That(Parse(text), Is.EqualTo((true, host, port)));

    [Test]
    public void ALongText_NeverThrows()
    {
        var shapes = new[]
        {
            new string('a', 400), "[" + new string(':', 400), new string(':', 400), string.Concat(Enumerable.Repeat("a:", 200)),
            "[" + string.Concat(Enumerable.Repeat("1:", 200)) + "]:5", string.Concat(Enumerable.Repeat("1", 400)) + ":5",
        };
        foreach (var text in shapes)
            Assert.DoesNotThrow(() => LnlAddress.TryParse(text, Default, out _, out _), text.Substring(0, 4));
    }

    // The IPv6 decision is the fork's own structure rule, not IPAddress.TryParse (the game runs on Mono, the tests on .NET).
    [TestCase("::", true)]
    [TestCase("::1", true)]
    [TestCase("1::", true)]
    [TestCase("2001:db8::1", true)]
    [TestCase("2001:DB8::FF", true)]
    [TestCase("1:2:3:4:5:6:7:8", true)]
    [TestCase("1:2:3:4:5:6:7::", true)]
    [TestCase("::2:3:4:5:6:7:8", true)]
    [TestCase("::ffff:1.2.3.4", true)]
    [TestCase("1:2:3:4:5:6:1.2.3.4", true)]
    [TestCase("64:ff9b::192.0.2.1", true)]
    [TestCase("", false)]
    [TestCase(":", false)]
    [TestCase(":::", false)]
    [TestCase("1::2::3", false)]
    [TestCase(":1:2:3:4:5:6:7", false)]
    [TestCase("1:2:3:4:5:6:7:", false)]
    [TestCase("1:2:3:4:5:6:7", false)]
    [TestCase("1:2:3:4:5:6:7:8:9", false)]
    [TestCase("1:2:3:4:5:6:7:8::", false)]
    [TestCase("12345::1", false)]
    [TestCase("g::1", false)]
    [TestCase("::1.2.3", false)]
    [TestCase("::1.2.3.256", false)]
    [TestCase("::01.2.3.4", false)]
    [TestCase("1.2.3.4::1", false)]
    [TestCase("1.2.3.4", false)]
    [TestCase("fe80::1%eth0", false)]
    [TestCase("[::1]", false)]
    [TestCase("host", false)]
    public void TheIPv6Rule(string text, bool expected) => Assert.That(LnlAddress.IsIPv6Literal(text), Is.EqualTo(expected));

    // Where .NET accepts an IPv6 literal without a zone, the fork's rule agrees, so a text reads the same on both runtimes.
    [TestCase("::")]
    [TestCase("::1")]
    [TestCase("1::")]
    [TestCase("2001:db8::1:5100")]
    [TestCase("1:2:3:4:5:6:7:8")]
    [TestCase("1:2:3:4:5:6:7::")]
    [TestCase("::2:3:4:5:6:7:8")]
    [TestCase("1:2:3:4:5:6:7:8:9")]
    [TestCase("1::2::3")]
    [TestCase("::ffff:1.2.3.4")]
    [TestCase("1:2:3:4:5:6:1.2.3.4")]
    [TestCase("1:2:3:4:5:6:7:1.2.3.4")]
    [TestCase(":::")]
    [TestCase("12345::1")]
    [TestCase("1:2:3:4:5:6:7:")]
    [TestCase(":1:2:3:4:5:6:7")]
    public void TheIPv6Rule_AgreesWithDotNetForAddressesWithoutAZone(string text)
    {
        var dotNet = System.Net.IPAddress.TryParse(text, out var address) &&
                     address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        Assert.That(LnlAddress.IsIPv6Literal(text), Is.EqualTo(dotNet));
    }

    // An invite's address is checked by InviteLine; every address it accepts reads back the same through the join text.
    [TestCase("2001:db8::1")]
    [TestCase("::1")]
    [TestCase("fe80::1:2")]
    [TestCase("::ffff:1.2.3.4")]
    [TestCase("1.2.3.4")]
    [TestCase("play.example.net")]
    public void AnInviteAddress_ReadsBackAsTheSameHostAndPort(string address)
    {
        Assert.That(InviteLine.IsValidAddress(address), Is.True);
        var text = ConnectionText.Canonical("lnl:" + LnlAddress.Format(address, 5100));
        Assert.That(Parse(text.Substring(4)), Is.EqualTo((true, address, 5100)));
        if (address.IndexOf(':') >= 0) Assert.That(LnlAddress.IsIPv6Literal(address), Is.True);
    }

    [TestCase("lnl:2001:DB8::1:5100", "lnl:[2001:DB8::1]:5100")]
    [TestCase("LNL:2001:db8::1:5100", "LNL:2001:db8::1:5100")]
    [TestCase("lnl:[::1]", "lnl:[::1]:30502")]
    [TestCase("lnl:host::5100", "lnl:host::5100")]
    public void Canonical_MoreCases(string connect, string expected) =>
        Assert.That(ConnectionText.Canonical(connect), Is.EqualTo(expected));
}
