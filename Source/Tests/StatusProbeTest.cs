using System.Net;
using System.Text;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class StatusProbeTest
{
    private static readonly byte[] Nonce = { 1, 2, 3, 4, 5, 6, 7, 8 };

    // ---- request ----

    [Test]
    public void TheRequest_IsExactly48Bytes_WithTheMagicFormatProtocolAndNonce()
    {
        var request = StatusProbe.EncodeRequest(0x01020304, Nonce);

        Assert.That(request, Has.Length.EqualTo(48));
        Assert.That(request.Take(10), Is.EqualTo(new byte[] { 0x52, 0x57, 0x4D, 0x50, 0x51, 1, 4, 3, 2, 1 }));
        Assert.That(request.Skip(10).Take(8), Is.EqualTo(Nonce));
        Assert.That(request.Skip(18), Is.All.EqualTo((byte)0), "the padding is zero");
    }

    [Test]
    public void DecodeRequest_ReturnsTheNonce()
    {
        Assert.That(StatusProbe.DecodeRequest(StatusProbe.EncodeRequest(5711, Nonce)), Is.EqualTo(Nonce));
    }

    [Test]
    public void DecodeRequest_RejectsTheWrongMagic_TheWrongLength_Format2_AndAShortBuffer()
    {
        var good = StatusProbe.EncodeRequest(5711, Nonce);

        var magic = (byte[])good.Clone();
        magic[4] = (byte)'X';
        Assert.That(StatusProbe.DecodeRequest(magic), Is.Null);

        var answerMagic = (byte[])good.Clone();
        answerMagic[4] = (byte)'R';
        Assert.That(StatusProbe.DecodeRequest(answerMagic), Is.Null);

        var format = (byte[])good.Clone();
        format[5] = 2;
        Assert.That(StatusProbe.DecodeRequest(format), Is.Null);

        Assert.That(StatusProbe.DecodeRequest(good.Take(47).ToArray()), Is.Null);
        Assert.That(StatusProbe.DecodeRequest(good.Concat(new byte[] { 0 }).ToArray()), Is.Null);
        Assert.That(StatusProbe.DecodeRequest(Array.Empty<byte>()), Is.Null);
        Assert.That(StatusProbe.DecodeRequest(good, 0, 40), Is.Null);
        Assert.That(StatusProbe.DecodeRequest(good, 4, 48), Is.Null, "a window that runs past the buffer");
    }

    [Test]
    public void DecodeRequest_ReadsAtAnOffset()
    {
        var good = StatusProbe.EncodeRequest(1, Nonce);
        var padded = new byte[] { 9, 9 }.Concat(good).ToArray();
        Assert.That(StatusProbe.DecodeRequest(padded, 2, 48), Is.EqualTo(Nonce));
    }

    // ---- answer: exact bytes ----

    private static byte[] Expect(byte state, byte reveal, byte lo, byte hi, int protocol, string version)
    {
        var bytes = new List<byte> { 0x52, 0x57, 0x4D, 0x50, 0x52, 1 };
        bytes.AddRange(Nonce);
        bytes.AddRange(new[] { state, reveal, lo, hi });
        bytes.AddRange(BitConverter.GetBytes(protocol));
        bytes.Add((byte)version.Length);
        bytes.AddRange(Encoding.ASCII.GetBytes(version));
        return bytes.ToArray();
    }

    [Test]
    public void AtRevealCounts_TheAnswerHoldsTheCount()
    {
        var answer = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, 3, 5711, "0.1.2+abc1234");
        Assert.That(answer, Is.EqualTo(Expect(1, 0, 3, 0, 5711, "0.1.2+abc1234")));
        Assert.That(answer.Length, Is.EqualTo(36));
    }

    [Test]
    public void AtRevealState_TheCountIsNotRevealed()
    {
        var answer = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 7, 5711, "0.1.2+abc1234");
        Assert.That(answer, Is.EqualTo(Expect(1, 1, 0xFF, 0xFF, 5711, "0.1.2+abc1234")));
    }

    [Test]
    public void AStartingServer_EncodesAsStarting_AtBothLevels()
    {
        Assert.That(StatusProbe.EncodeAnswer(Nonce, ProbeState.Starting, ProbeReveal.Counts, 0, 5711, "v"),
            Is.EqualTo(Expect(2, 0, 0, 0, 5711, "v")));
        Assert.That(StatusProbe.EncodeAnswer(Nonce, ProbeState.Starting, ProbeReveal.State, 0, 5711, "v"),
            Is.EqualTo(Expect(2, 1, 0xFF, 0xFF, 5711, "v")));
    }

    [TestCase(65534, 65534)]
    [TestCase(65535, 65534)]
    [TestCase(1000000, 65534)]
    [TestCase(-4, 0)]
    public void ACountOverTheField_IsCapped(int count, int expected)
    {
        var answer = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, count, 1, "v");
        var decoded = StatusProbe.DecodeAnswer(answer, 0, answer.Length, Nonce)!;
        Assert.That(decoded.Count, Is.EqualTo(expected));
    }

    [Test]
    public void EveryAnswer_IsAtMost40Bytes_AndSmallerThanTheRequest()
    {
        var longest = new string('x', 100);
        foreach (var state in new[] { ProbeState.Up, ProbeState.Starting })
        foreach (var reveal in new[] { ProbeReveal.Counts, ProbeReveal.State })
        foreach (var version in new[] { "", "0.1.2", longest })
        {
            var answer = StatusProbe.EncodeAnswer(Nonce, state, reveal, int.MaxValue, int.MaxValue, version);
            Assert.That(answer.Length, Is.LessThanOrEqualTo(StatusProbe.MaxAnswerLength));
            Assert.That(answer.Length, Is.LessThan(StatusProbe.RequestLength));
        }
    }

    [Test]
    public void TheVersion_IsCutAt16_AndMadePrintableAscii()
    {
        var answer = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 1, "0.1.2+é\n" + new string('z', 30));
        var decoded = StatusProbe.DecodeAnswer(answer, 0, answer.Length, Nonce)!;
        Assert.That(decoded.Version, Has.Length.EqualTo(16));
        Assert.That(decoded.Version, Does.StartWith("0.1.2+__z"));
    }

    [Test]
    public void TheAnswer_HoldsNoByteOfAnyNameOfTheServer()
    {
        var names = new[] { "BenTheFounder", "cid_colony", "Test Game", "my-server" };
        var answer = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, 3, 5711, "0.1.2+abc1234");
        var text = Encoding.ASCII.GetString(answer);
        foreach (var name in names) Assert.That(text, Does.Not.Contain(name));
    }

    // ---- decode ----

    [Test]
    public void DecodeAnswer_RoundTripsEveryLevel()
    {
        var a = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, 12, 5711, "0.1.2+abc1234");
        var d = StatusProbe.DecodeAnswer(a, 0, a.Length, Nonce)!;
        Assert.That((d.State, d.Reveal, d.Count, d.Protocol, d.Version),
            Is.EqualTo((ProbeState.Up, ProbeReveal.Counts, (int?)12, 5711, "0.1.2+abc1234")));

        var b = StatusProbe.EncodeAnswer(Nonce, ProbeState.Starting, ProbeReveal.State, 12, 5711, "0.1.2");
        var e = StatusProbe.DecodeAnswer(b, 0, b.Length, Nonce)!;
        Assert.That((e.State, e.Reveal, e.Count), Is.EqualTo((ProbeState.Starting, ProbeReveal.State, (int?)null)));
    }

    [Test]
    public void DecodeAnswer_RejectsAWrongNonce_Magic_Format_Length_AndValues()
    {
        var good = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.Counts, 1, 1, "v");
        Assert.That(StatusProbe.DecodeAnswer(good, 0, good.Length, new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }), Is.Null);
        Assert.That(StatusProbe.DecodeAnswer(good, 0, good.Length, new byte[3]), Is.Null);

        byte[] Mutate(int at, byte value)
        {
            var copy = (byte[])good.Clone();
            copy[at] = value;
            return copy;
        }

        Assert.That(StatusProbe.DecodeAnswer(Mutate(0, 0), 0, good.Length, Nonce), Is.Null, "magic");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(5, 2), 0, good.Length, Nonce), Is.Null, "format");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(14, 0), 0, good.Length, Nonce), Is.Null, "state 0");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(14, 3), 0, good.Length, Nonce), Is.Null, "state 3");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(15, 2), 0, good.Length, Nonce), Is.Null, "reveal");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(22, 9), 0, good.Length, Nonce), Is.Null, "version length");
        Assert.That(StatusProbe.DecodeAnswer(Mutate(23, 0x07), 0, good.Length, Nonce), Is.Null, "a control byte");
        Assert.That(StatusProbe.DecodeAnswer(good, 0, good.Length - 1, Nonce), Is.Null, "short");
        Assert.That(StatusProbe.DecodeAnswer(good.Concat(new byte[] { 0 }).ToArray(), 0, good.Length + 1, Nonce), Is.Null);
        Assert.That(StatusProbe.DecodeAnswer(new byte[41], 0, 41, Nonce), Is.Null, "over 40 bytes");
        Assert.That(StatusProbe.DecodeAnswer(good, 0, 10, Nonce), Is.Null);
    }

    [Test]
    public void ABuildMatch_NeedsTheSameProtocolAndTheSameVersionString()
    {
        var a = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 5711, "0.1.2+abc1234");
        var d = StatusProbe.DecodeAnswer(a, 0, a.Length, Nonce)!;
        Assert.That(StatusProbe.ReadsAsSameBuild(d, 5711, "0.1.2+abc1234"), Is.True);
        Assert.That(StatusProbe.ReadsAsSameBuild(d, 5710, "0.1.2+abc1234"), Is.False);
        Assert.That(StatusProbe.ReadsAsSameBuild(d, 5711, "0.1.2+def5678"), Is.False);
    }

    // ---- limiter ----

    private long clock;

    private StatusProbeLimiter NewLimiter()
    {
        clock = 1_000_000;
        return new StatusProbeLimiter(() => clock);
    }

    private static IPAddress Ip(int n) => new(new byte[] { 10, 0, (byte)(n >> 8), (byte)n });

    [Test]
    public void PerAddress_ThreeAtOnce_ThenOnePerTwoSeconds()
    {
        var limiter = NewLimiter();
        var a = Ip(1);
        Assert.That(new[] { limiter.Allow(a), limiter.Allow(a), limiter.Allow(a) }, Is.All.True);
        Assert.That(limiter.Allow(a), Is.False);

        clock += 1999;
        Assert.That(limiter.Allow(a), Is.False);
        clock += 1;
        Assert.That(limiter.Allow(a), Is.True);
        Assert.That(limiter.Allow(a), Is.False);
    }

    [Test]
    public void OneAddressDoesNotSpendAnothers()
    {
        var limiter = NewLimiter();
        for (var i = 0; i < 10; i++) limiter.Allow(Ip(1));
        Assert.That(limiter.Allow(Ip(2)), Is.True);
    }

    [Test]
    public void Overall_BurstOf80_Then40ASecond()
    {
        var limiter = NewLimiter();
        var allowed = 0;
        for (var i = 0; i < 200; i++)
            if (limiter.Allow(Ip(i))) allowed++;
        Assert.That(allowed, Is.EqualTo(80));

        clock += 1000;
        allowed = 0;
        for (var i = 200; i < 400; i++)
            if (limiter.Allow(Ip(i))) allowed++;
        Assert.That(allowed, Is.EqualTo(40));

        clock += 10_000;
        allowed = 0;
        for (var i = 400; i < 600; i++)
            if (limiter.Allow(Ip(i))) allowed++;
        Assert.That(allowed, Is.EqualTo(80), "the burst refills, and no more");
    }

    [Test]
    public void AtMost256Addresses_AreRemembered()
    {
        var limiter = NewLimiter();
        for (var i = 0; i < 1000; i++)
        {
            limiter.Allow(Ip(i));
            clock += 100;
        }

        Assert.That(limiter.AddressCount, Is.LessThanOrEqualTo(StatusProbeLimiter.MaxAddresses));
    }

    [Test]
    public void AnIPv4MappedAddress_IsTheSameAsTheIPv4()
    {
        var limiter = NewLimiter();
        var v4 = Ip(5);
        for (var i = 0; i < 3; i++) limiter.Allow(v4);
        Assert.That(limiter.Allow(v4.MapToIPv6()), Is.False);
    }

    // ---- texts ----

    [Test]
    public void TheTexts_AreTheExactSentences()
    {
        Assert.That(GlanceTexts.Checking, Is.EqualTo("Checking the server..."));
        Assert.That(GlanceTexts.Up(true, 3), Is.EqualTo("Up, same build, 3 online."));
        Assert.That(GlanceTexts.Up(true, null), Is.EqualTo("Up, same build."));
        Assert.That(GlanceTexts.OtherBuild("0.1.1"), Is.EqualTo("Up, but on another build (0.1.1). Update before joining."));
        Assert.That(GlanceTexts.Starting, Is.EqualTo("The server is starting."));
        Assert.That(GlanceTexts.NoAnswer, Is.EqualTo("No answer. The server may be off, or too old to answer."));
        Assert.That(GlanceTexts.Tooltip(12), Is.EqualTo(
            "Checked 12 s ago. The server tells strangers only its state, its build and, if the owner allows it, how many players are in."));
    }

    [TestCase("<size=400>x")]
    [TestCase("a b")]
    [TestCase("v<b>")]
    [TestCase("v?")]
    [TestCase("v&amp;")]
    [TestCase("\u00e9")]
    public void AHostileVersionText_MakesTheAnswerMalformed(string version)
    {
        // Built by hand: the encoder would already turn these into underscores.
        var text = System.Text.Encoding.UTF8.GetBytes(version);
        var good = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 1, "v");
        var bytes = good.Take(22).Append((byte)text.Length).Concat(text).ToArray();
        Assert.That(StatusProbe.DecodeAnswer(bytes, 0, bytes.Length, Nonce), Is.Null);
    }

    [Test]
    public void TheEncoder_TurnsUnsafeVersionBytesIntoUnderscores_SoAnAnswerIsAlwaysReadable()
    {
        var a = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 1, "1.2+a<b>c d");
        Assert.That(StatusProbe.DecodeAnswer(a, 0, a.Length, Nonce)!.Version, Is.EqualTo("1.2+a_b_c_d"));
    }

    [Test]
    public void EverySafeVersionByte_IsAccepted()
    {
        var all = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz.+_-".Substring(0, 16);
        var a = StatusProbe.EncodeAnswer(Nonce, ProbeState.Up, ProbeReveal.State, 0, 1, all);
        Assert.That(StatusProbe.DecodeAnswer(a, 0, a.Length, Nonce)!.Version, Is.EqualTo(all));
        Assert.That("-_.+".All(c => StatusProbe.IsVersionByte((byte)c)), Is.True);
    }
}
