using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class GlanceRulesTest
{
    private static readonly byte[] Nonce = { 1, 2, 3, 4, 5, 6, 7, 8 };

    [TestCase("play.example.net", "play.example.net", 30502)]
    [TestCase("play.example.net:1234", "play.example.net", 1234)]
    [TestCase("lnl:play.example.net:1234", "play.example.net", 1234)]
    [TestCase("lnl:10.0.0.5:30502", "10.0.0.5", 30502)]
    [TestCase("  10.0.0.5  ", "10.0.0.5", 30502)]
    [TestCase("[::1]", "::1", 30502)]
    [TestCase("[::1]:777", "::1", 777)]
    [TestCase("lnl:[2001:db8::5]:30502", "2001:db8::5", 30502)]
    [TestCase("2001:db8::5", "2001:db8::5", 30502)]
    [TestCase("host:65535", "host", 65535)]
    // The text 0.1.2 saved for an IPv6 server, without brackets: the probe goes where the join goes.
    [TestCase("lnl:2001:db8::1:5100", "2001:db8::1", 5100)]
    [TestCase("lnl:::1:30502", "::1", 30502)]
    [TestCase("lnl:2001:db8::1", "2001:db8::1", 30502)]
    [TestCase("lnl:1.2.3.4:5100", "1.2.3.4", 5100)]
    [TestCase("lnl:host.example", "host.example", 30502)]
    public void TheTarget_IsParsed(string text, string host, int port)
    {
        Assert.That(GlanceRules.TryParseTarget(text, out var h, out var p), Is.True);
        Assert.That((h, p), Is.EqualTo((host, port)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("steam:76561198000000000")]
    [TestCase("host:0")]
    [TestCase("host:65536")]
    [TestCase("host:abc")]
    [TestCase("host:")]
    [TestCase(":30502")]
    [TestCase("a b")]
    [TestCase("ho\nst")]
    [TestCase("[::1")]
    [TestCase("[]:5")]
    [TestCase("[10.0.0.1]:5")]
    [TestCase("[::1]x")]
    [TestCase("a:b:c")]
    public void ABadTarget_IsRefused(string? text) =>
        Assert.That(GlanceRules.TryParseTarget(text, out _, out _), Is.False);

    [Test]
    public void ATooLongTarget_IsRefused() =>
        Assert.That(GlanceRules.TryParseTarget(new string('a', 256), out _, out _), Is.False);

    private static ProbeAnswer Answer(ProbeState state, ProbeReveal reveal, int count, string version)
    {
        var bytes = StatusProbe.EncodeAnswer(Nonce, state, reveal, count, 5711, version);
        return StatusProbe.DecodeAnswer(bytes, 0, bytes.Length, Nonce)!;
    }

    [Test]
    public void Describe_GivesTheFiveLines()
    {
        Assert.That(GlanceRules.Describe(Answer(ProbeState.Up, ProbeReveal.Counts, 3, "0.1.2+abc"), 5711, "0.1.2+abc"),
            Is.EqualTo("Up, same build, 3 online."));
        Assert.That(GlanceRules.Describe(Answer(ProbeState.Up, ProbeReveal.State, 3, "0.1.2+abc"), 5711, "0.1.2+abc"),
            Is.EqualTo("Up, same build."));
        Assert.That(GlanceRules.Describe(Answer(ProbeState.Up, ProbeReveal.Counts, 3, "0.1.1"), 5711, "0.1.2+abc"),
            Is.EqualTo("Up, but on another build (0.1.1). Update before joining."));
        Assert.That(GlanceRules.Describe(Answer(ProbeState.Up, ProbeReveal.Counts, 3, "0.1.2+abc"), 5710, "0.1.2+abc"),
            Does.StartWith("Up, but on another build"));
        Assert.That(GlanceRules.Describe(Answer(ProbeState.Starting, ProbeReveal.Counts, 0, "0.1.2+abc"), 5711, "0.1.2+abc"),
            Is.EqualTo("The server is starting."));
        Assert.That(GlanceRules.Describe(null, 5711, "0.1.2+abc"),
            Is.EqualTo("No answer. The server may be off, or too old to answer."));
    }
}
