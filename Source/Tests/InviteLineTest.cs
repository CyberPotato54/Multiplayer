using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class InviteLineTest
{
    private const string Build = "0.1.2+a1b2c3d";
    private const ulong Item = 3845506957;

    private const string NamedExample =
        "rwmp1:AB3SMAAAAAAOKNOHRUIHA3DBPEXGK6DBNVYGYZJON5ZGODJQFYYS4MRLMEYWEMTDGNSMTBWOWY";

    private const string AddressExample =
        "rwmp1:AB3SMAAAAAAAAAAAAAFTEMBTFYYC4MJRGMXDODJQFYYS4MRLMEYWEMTDGNSHBUD4KQ";

    // Test-side encoder, written separately from the one under test: a body with a valid check but any field values.
    private static string Raw(byte flags, int port, ulong item, string address, string build)
    {
        var body = new List<byte> { flags, (byte)(port >> 8), (byte)port };
        for (var shift = 56; shift >= 0; shift -= 8) body.Add((byte)(item >> shift));
        body.Add((byte)address.Length);
        body.AddRange(Encoding.ASCII.GetBytes(address));
        body.Add((byte)build.Length);
        body.AddRange(Encoding.ASCII.GetBytes(build));
        return RawBody(body.ToArray());
    }

    private static string RawBody(byte[] body)
    {
        var all = body.Concat(SHA256.HashData(body).Take(4)).ToArray();
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new StringBuilder("rwmp1:");
        var bits = string.Concat(all.Select(b => Convert.ToString(b, 2).PadLeft(8, '0')));
        while (bits.Length % 5 != 0) bits += "0";
        for (var i = 0; i < bits.Length; i += 5) sb.Append(alphabet[Convert.ToInt32(bits.Substring(i, 5), 2)]);
        return sb.ToString();
    }

    private static InviteError ErrorOf(string? text)
    {
        Assert.That(InviteLine.TryDecode(text, out var data, out var error), Is.False, text);
        Assert.That(data, Is.Null);
        return error;
    }

    [Test]
    public void TheWorkedExamples_EncodeExactly()
    {
        Assert.That(InviteLine.Encode(new InviteData("play.example.org", 30502, Build, Item)), Is.EqualTo(NamedExample));
        Assert.That(InviteLine.Encode(new InviteData("203.0.113.7", 30502, Build, 0)), Is.EqualTo(AddressExample));
    }

    [Test]
    public void TheWorkedExamples_DecodeToTheirFields()
    {
        Assert.That(InviteLine.TryDecode(NamedExample, out var named, out _), Is.True);
        Assert.That(named, Is.EqualTo(new InviteData("play.example.org", 30502, Build, Item)));
        Assert.That(InviteLine.TryDecode(AddressExample, out var ip, out _), Is.True);
        Assert.That(ip, Is.EqualTo(new InviteData("203.0.113.7", 30502, Build, 0)));
    }

    [TestCase("play.example.org")]
    [TestCase("localhost")]
    [TestCase("203.0.113.7")]
    [TestCase("2001:db8::1")]
    [TestCase("a-b.c-d.example")]
    public void RoundTrip_ForHostNamesIPv4AndIPv6(string address)
    {
        var invite = new InviteData(address, 1234, Build, Item);
        var line = InviteLine.Encode(invite);
        Assert.That(line, Does.StartWith("rwmp1:"));
        Assert.That(InviteLine.TryDecode(line, out var back, out var error), Is.True);
        Assert.That(error, Is.EqualTo(InviteError.Empty));
        Assert.That(back, Is.EqualTo(invite));
    }

    [Test]
    public void Decoding_IgnoresWhiteSpaceAndCase()
    {
        var lower = NamedExample.ToLowerInvariant();
        var wrapped = lower.Substring(0, 20) + "\n" + lower.Substring(20, 25) + "\t " + lower.Substring(45) + "\r\n";
        Assert.That(InviteLine.TryDecode(wrapped, out var data, out _), Is.True);
        Assert.That(data, Is.EqualTo(new InviteData("play.example.org", 30502, Build, Item)));
        Assert.That(InviteLine.TryDecode("RWMP1:" + NamedExample.Substring(6), out var upper, out _), Is.True);
        Assert.That(upper, Is.EqualTo(data));
    }

    [Test]
    public void Empty_IsReported()
    {
        foreach (var text in new[] { null, "", "  ", "\n\t" })
            Assert.That(ErrorOf(text), Is.EqualTo(InviteError.Empty));
    }

    [TestCase("hello")]
    [TestCase("rwmp:AAAA")]
    [TestCase("rwmpx1:AAAA")]
    [TestCase("http://x")]
    [TestCase("rwmp1")]
    [TestCase("rwmp0:AAAAAAAA")]
    [TestCase("rwmp1234:AAAAAAAA")]
    public void NotAnInvite_IsReported(string text) =>
        Assert.That(ErrorOf(text), Is.EqualTo(InviteError.NotAnInvite));

    [Test]
    public void ANewerVersion_IsReported()
    {
        Assert.That(ErrorOf("rwmp2:AAAAAAAA"), Is.EqualTo(InviteError.NewerVersion));
        Assert.That(ErrorOf(Raw(1, 30502, Item, "play.example.org", Build)), Is.EqualTo(InviteError.NewerVersion));
    }

    [Test]
    public void ADamagedLine_IsReported()
    {
        var changed = NamedExample.Substring(0, 30) + (NamedExample[30] == 'A' ? 'B' : 'A') + NamedExample.Substring(31);
        Assert.That(ErrorOf(changed), Is.EqualTo(InviteError.Damaged));
        Assert.That(ErrorOf(NamedExample.Substring(0, NamedExample.Length / 2)), Is.EqualTo(InviteError.Damaged));
        Assert.That(ErrorOf(NamedExample.Substring(0, 30) + "1" + NamedExample.Substring(31)),
            Is.EqualTo(InviteError.Damaged));
        Assert.That(ErrorOf(NamedExample + "A"), Is.EqualTo(InviteError.Damaged));
        Assert.That(ErrorOf("rwmp1:" + new string('A', 500)), Is.EqualTo(InviteError.Damaged));
        Assert.That(ErrorOf(new string(' ', 5000) + NamedExample + new string('A', 400)), Is.EqualTo(InviteError.Damaged));
    }

    [TestCase(0, "play.example.org", "0.1.2+a")]
    [TestCase(30502, "1", "0.1.2+a")]
    [TestCase(30502, "a..b", "0.1.2+a")]
    [TestCase(30502, "bad host", "0.1.2+a")]
    [TestCase(30502, "1.2.3.256", "0.1.2+a")]
    [TestCase(30502, "a.b.123", "0.1.2+a")]
    [TestCase(30502, "play.example.org", "bad build")]
    [TestCase(30502, "play.example.org", "<b>x</b>")]
    [TestCase(30502, "-bad.example.org", "0.1.2+a")]
    [TestCase(30502, "[::1]", "0.1.2+a")]
    [TestCase(30502, "fe80::1%eth0", "0.1.2+a")]
    [TestCase(30502, "play.example.org/x", "0.1.2+a")]
    [TestCase(30502, "user@example.org", "0.1.2+a")]
    [TestCase(30502, "010.0.0.1", "0.1.2+a")]
    [TestCase(30502, "0x7f.0x0.0x0.0x1", "0.1.2+a")]
    [TestCase(30502, "1.2.3.04", "0.1.2+a")]
    [TestCase(30502, "example.xn--", "0.1.2+a")]
    public void ABadField_IsReported(int port, string address, string build) =>
        Assert.That(ErrorOf(Raw(0, port, Item, address, build)), Is.EqualTo(InviteError.BadField));

    [Test]
    public void ABadFieldFromRawBytes_IsReported()
    {
        // A control character, a byte above 127 and an empty address, each inside a body with a valid check.
        Assert.That(ErrorOf(Raw(0, 30502, Item, "play\u0001.example.org", Build)), Is.EqualTo(InviteError.BadField));
        var high = new List<byte> { 0, 0x77, 0x26, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0xC3, 0xA9, 0x41, 1, (byte)'1' };
        Assert.That(ErrorOf(RawBody(high.ToArray())), Is.EqualTo(InviteError.BadField));
        var noAddress = new List<byte> { 0, 0x77, 0x26, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, (byte)'1' };
        Assert.That(ErrorOf(RawBody(noAddress.ToArray())), Is.EqualTo(InviteError.Damaged));
    }

    [Test]
    public void Encode_Refuses_AnInvalidInvite()
    {
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("bad host", 30502, Build, Item)));
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("play.example.org", 0, Build, Item)));
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("play.example.org", 70000, Build, Item)));
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("play.example.org", 1, "a b", Item)));
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("play.example.org", 1, "", Item)));
    }

    // The invite and the join text must agree on what an IPv6 address is, or Update now restarts into no join.
    [TestCase("::ffff:01.2.3.4", false)]
    [TestCase("::ffff:1.2.3.4", true)]
    [TestCase("2001:db8::1", true)]
    [TestCase("1.2.3.4", true)]
    [TestCase("play.example.net", true)]
    public void TheInviteAndTheJoinTextAgreeOnIPv6(string address, bool valid)
    {
        Assert.That(InviteLine.IsValidAddress(address), Is.EqualTo(valid));
        if (valid && address.IndexOf(':') >= 0) Assert.That(LnlAddress.IsIPv6Literal(address), Is.True);
    }

    [Test]
    public void AnIPv6WithAZone_IsRefused()
    {
        Assert.That(InviteLine.IsValidAddress("fe80::1%eth0"), Is.False);
        Assert.That(InviteLine.IsValidAddress("[::1]"), Is.False);
        Assert.That(InviteLine.IsValidAddress("::1"), Is.True);
        Assert.Throws<ArgumentException>(() => InviteLine.Encode(new InviteData("fe80::1%eth0", 30502, Build, 0)));
    }

    [Test]
    public void AnAddressWithNonAsciiDigits_IsRefusedWithoutThrowing()
    {
        // Arabic-Indic digits match \d in .NET and fail int.Parse; the address check must not throw on them.
        Assert.DoesNotThrow(() => InviteLine.IsValidAddress("\u0661.\u0662.\u0663.\u0664"));
        Assert.That(InviteLine.IsValidAddress("\u0661.\u0662.\u0663.\u0664"), Is.False);
        Assert.That(InviteLine.IsValidAddress("\u0661\u0662::1"), Is.False);
    }

    [Test]
    public void WorkshopItemId_MatchesTheFile()
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "About", "About.xml")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        var text = File.ReadAllText(Path.Combine(dir, "About", "PublishedFileId.txt")).Trim();
        Assert.That(ulong.Parse(text), Is.EqualTo(ForkIds.WorkshopItemId));
    }

    [Test]
    public void NoDecodedFieldCanHoldAControlCharacterOrMarkup()
    {
        var random = new Random(7);
        var address = new Regex(@"^[A-Za-z0-9.:-]+\z");
        var build = new Regex(@"^[0-9A-Za-z.+_-]+\z");
        string[] pieces = { "play", "example", "org", "a-b", "x1", "net", "<b>", "\u0007", "x y", "%", "[", "::1", "\u00e9", "{0}" };
        string[] builds = { "0.1.2+a1b2c3d", "0.1.2", "bad build", "<i>", "a\nb", "v_1-2", "{x}", "\u001b[0m" };
        var accepted = 0;
        for (var i = 0; i < 300; i++)
        {
            var parts = Enumerable.Range(0, random.Next(1, 4)).Select(_ => pieces[random.Next(pieces.Length)]);
            var line = Raw(0, random.Next(0, 70000) & 0xFFFF, (ulong)random.Next(), string.Join(".", parts),
                builds[random.Next(builds.Length)]);
            if (!InviteLine.TryDecode(line, out var data, out _)) continue;
            accepted++;
            Assert.That(data!.Address, Does.Match(address));
            Assert.That(data.Build, Does.Match(build));
            Assert.That(data.Port, Is.InRange(1, 65535));
        }

        Assert.That(accepted, Is.GreaterThan(10), "the generator must reach the accepted branch");
        Assert.That(accepted, Is.LessThan(300), "and the refused one");
    }

    [Test]
    public void AChatLineOfAPlayer_NeverStartsWithThePrefix()
    {
        // A chat line shows "name: text"; a player name holds no space, and the prefix starts with a word and a colon
        // and then a space, so only the server's own reply starts with it.
        Assert.That(MultiplayerServer.UsernamePattern.IsMatch("Invite line"), Is.False);
        foreach (var name in new[] { "Invite", "invite_line", "Invite_line", "a" })
        {
            var shown = $"{name}: {InviteTexts.ChatPrefix}rwmp1:AAAA";
            Assert.That(shown.StartsWith(InviteTexts.ChatPrefix, StringComparison.Ordinal), Is.False, shown);
        }
    }

    // The decoder reads text pasted from anywhere. It must not throw and must accept nothing that is not exact.
    [Test]
    public void MalformedInput_NeverThrows_AndIsNeverAccepted()
    {
        var inputs = new List<string?> { null, "", " ", "\0", "\u001b[31mrwmp1:", "rwmp1:", "rwmp1:====", "rwmp1:\0\0\0" };
        inputs.Add(new string('A', 1_000_000));
        inputs.Add("rwmp1:" + new string('A', 1_000_000));
        inputs.Add(new string(' ', 2_000_000) + "rwmp1:A");
        inputs.Add(new string('\n', 100_000));
        inputs.Add("rwmp" + new string('9', 5000) + ":AAAA");
        inputs.Add("rwmp1:" + NamedExample.Substring(6) + "\0");
        inputs.Add(NamedExample.Replace("rwmp1:", "rwmp1:\u202e"));
        inputs.Add("\ud800rwmp1:AAAA");
        inputs.Add("rwmp1:\ud83d\ude00");
        inputs.Add(NamedExample.Replace("rwmp1:", "rwmp\u0661:"));

        // Truncated at every length of valid lines, and each valid line with every single character changed.
        foreach (var valid in new[] { NamedExample, AddressExample })
        {
            for (var n = 0; n < valid.Length; n++) inputs.Add(valid.Substring(0, n));
            for (var n = 1; n < valid.Length; n++) inputs.Add(valid.Substring(n));
            for (var n = 6; n < valid.Length; n++)
                foreach (var c in new[] { 'A', 'B', '1', '=', '\0', '<', ' ' })
                    if (c != valid[n] && c != ' ') inputs.Add(valid.Substring(0, n) + c + valid.Substring(n + 1));
        }

        var random = new Random(11);
        for (var i = 0; i < 2000; i++)
        {
            var bytes = new byte[random.Next(0, 300)];
            random.NextBytes(bytes);
            inputs.Add(Encoding.Latin1.GetString(bytes));
            inputs.Add("rwmp1:" + Encoding.Latin1.GetString(bytes));
            inputs.Add("rwmp1:" + new string(Enumerable.Range(0, random.Next(0, 140))
                .Select(_ => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"[random.Next(32)]).ToArray()));
        }

        foreach (var text in inputs)
        {
            bool ok = true;
            InviteData? data = null;
            Assert.DoesNotThrow(() => ok = InviteLine.TryDecode(text, out data, out _));
            Assert.That(ok, Is.False, "accepted: " + (text == null ? "null" : text.Length > 80 ? text.Substring(0, 80) : text));
            Assert.That(data, Is.Null);
        }
    }

    [TestCase("0.0.0.0")]
    [TestCase("10.0.0.1")]
    [TestCase("255.255.255.255")]
    [TestCase("example.xn--p1ai")]
    [TestCase("EXAMPLE.ORG")]
    [TestCase("nas1")]
    [TestCase("pc2")]
    [TestCase("DESKTOP-4F2K9Q1")]
    [TestCase("server-01.lan1")]
    [TestCase("1.a")]
    [TestCase("1.2.3.4a")]
    [TestCase("example.c0m")]
    [TestCase("foo.0xg")]
    public void ValidAddresses_StayAccepted(string address) =>
        Assert.That(InviteLine.IsValidAddress(address), Is.True);

    [Test]
    public void Confirm_BracketsAnIPv6Address_AndNotAHostName()
    {
        var v6 = InviteTexts.Confirm(new InviteData("2001:db8::1", 30502, Build, 0));
        Assert.That(v6, Does.StartWith("Join [2001:db8::1]:30502?"));
        var name = InviteTexts.Confirm(new InviteData("play.example.org", 30502, Build, 0));
        Assert.That(name, Does.StartWith("Join play.example.org:30502?"));
    }

    // The server must never issue a line its own decoder refuses: every valid publicAddress value round-trips.
    [TestCase("play.example.org", "play.example.org", 30502)]
    [TestCase("play.example.org:30503", "play.example.org", 30503)]
    [TestCase("203.0.113.10", "203.0.113.10", 30502)]
    [TestCase("203.0.113.10:1", "203.0.113.10", 1)]
    [TestCase("[2001:db8::1]", "2001:db8::1", 30502)]
    [TestCase("[2001:db8::1]:65535", "2001:db8::1", 65535)]
    [TestCase("localhost", "localhost", 30502)]
    [TestCase("a-b.example.xn--p1ai:8080", "a-b.example.xn--p1ai", 8080)]
    [TestCase("DESKTOP-4F2K9Q1", "DESKTOP-4F2K9Q1", 30502)]
    [TestCase("nas1:30600", "nas1", 30600)]
    public void AValidPublicAddress_AlwaysGivesALineTheDecoderAccepts(string value, string address, int port)
    {
        Assert.That(OpsSettings.TryParsePublicAddress(value, out var host, out var parsedPort), Is.True);
        var line = InviteLine.Encode(new InviteData(host, parsedPort ?? 30502, Build, ForkIds.WorkshopItemId));

        Assert.That(InviteLine.TryDecode(line, out var back, out _), Is.True);
        Assert.That(back, Is.EqualTo(new InviteData(address, port, Build, ForkIds.WorkshopItemId)));
    }

    [Test]
    public void MoreHostileLines_AreRefused_AndNeverThrow()
    {
        string Mid(string a, char c) => a.Substring(0, 4) + c + a.Substring(4);
        var hosts = new List<string>
        {
            "play\\example.org", "play.example.org?x", "play.example.org#x", "play%41.example.org", "play.example.org.",
            Mid("play.example.org", (char)0x202e), Mid("play.example.org", (char)0x200b),
            "play.exampl" + (char)0x0435 + ".org", "010.0.0.1", "0x7f.0x0.0x0.0x1", "0x7f.0.0.1", "127.1",
            "2130706433", "a.0xff", "[::1]", "::1%1"
        };
        var lines = new List<string>();
        foreach (var host in hosts) lines.Add(Raw(0, 30502, Item, host, Build));
        lines.Add(Raw(0, 30502, Item, "play.example.org", new string('a', 65)));
        lines.Add("rwmp01:" + NamedExample.Substring(6));
        lines.Add("RWMP001:" + NamedExample.Substring(6));
        foreach (var text in lines)
        {
            var ok = true;
            Assert.DoesNotThrow(() => ok = InviteLine.TryDecode(text, out _, out _));
            Assert.That(ok, Is.False, text);
        }
    }

    // A host name is refused when its last label is a number: decimal digits only, or 0x and hex digits.
    [TestCase("010.0.0.1")]
    [TestCase("1.2.3")]
    [TestCase("1.2.3.4.5")]
    [TestCase("foo.123")]
    [TestCase("foo.0x1f")]
    [TestCase("foo.0X1F")]
    [TestCase("0x7f.0x0.0x0.0x1")]
    [TestCase("foo.0x")]
    [TestCase("256.1.1.1")]
    [TestCase("1.2.3.04")]
    [TestCase("2130706433")]
    public void ANameThatEndsInANumber_IsRefused(string address)
    {
        Assert.That(InviteLine.IsValidAddress(address), Is.False);
        Assert.That(OpsSettings.TryParsePublicAddress(address, out _, out _), Is.False);
        Assert.That(ErrorOf(Raw(0, 30502, Item, address, Build)), Is.EqualTo(InviteError.BadField));
    }

    [TestCase("nas1")]
    [TestCase("pc2")]
    [TestCase("DESKTOP-4F2K9Q1")]
    [TestCase("server-01.lan1")]
    [TestCase("1.a")]
    [TestCase("1.2.3.4a")]
    [TestCase("example.org")]
    public void AnOrdinaryName_IsAccepted_OnBothSides(string address)
    {
        Assert.That(OpsSettings.TryParsePublicAddress(address, out var host, out _), Is.True);
        Assert.That(host, Is.EqualTo(address));
        Assert.That(InviteLine.TryDecode(Raw(0, 30502, Item, address, Build), out var data, out _), Is.True);
        Assert.That(data!.Address, Is.EqualTo(address));
    }
}
