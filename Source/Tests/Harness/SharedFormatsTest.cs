using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SharedFormatsTest
{
    private static readonly DateTime Stamp = new(2026, 11, 14, 18, 5, 29, 84, DateTimeKind.Utc);

    [Test]
    public void Fnv64_MatchesPublishedVectors()
    {
        Fnv64.Of("").Should().Be(0xcbf29ce484222325UL);
        Fnv64.Of("a").Should().Be(0xaf63dc4c8601ec8cUL);
        Fnv64.Of("foobar").Should().Be(0x85944171f73967e8UL);
    }

    [Test]
    public void Fnv64_AddInt_HashesFourLittleEndianBytes()
    {
        Fnv64.Add(Fnv64.Start(), 0x64636261).Should().Be(Fnv64.Of("abcd"));
    }

    [Test]
    public void Fnv64_OfInts_EqualsAddingEachInOrder()
    {
        Fnv64.OfInts(1, -1, 65535).Should().Be(Fnv64.Add(Fnv64.Add(Fnv64.Add(Fnv64.Start(), 1), -1), 65535));
        Fnv64.OfInts().Should().Be(Fnv64.Start());
    }

    [Test]
    public void SetHash_IsTheSameForEveryOrder()
    {
        var values = new ulong[] { 3, 1, 4, 1, 5, 9, 2, 6 };
        var forward = Hash(values);
        var reversed = Hash(values.Reverse().ToArray());
        var rotated = Hash(values.Skip(3).Concat(values.Take(3)).ToArray());

        reversed.Should().Be(forward);
        rotated.Should().Be(forward);
        forward.Count.Should().Be(8);

        var wrap = new SetHash();
        wrap.Add(ulong.MaxValue);
        wrap.Add(2);
        wrap.Sum.Should().Be(1UL);

        new SetHash { Count = 2, Sum = 0xab, Xor = 1 }.ToString().Should().Be("2:00000000000000ab:0000000000000001");
    }

    private static SetHash Hash(ulong[] values)
    {
        var h = new SetHash();
        foreach (var v in values)
            h.Add(v);
        return h;
    }

    [Test]
    public void ErrorKey_Normalize_TakesTheFirstLineAndReplacesTheDataFolder()
    {
        ErrorKey.Normalize("Could not read D:\\rwmp-harness\\runs\\r1\\a\\Config\\x.xml\r\n  at Foo()",
                @"D:\rwmp-harness\runs\r1\a")
            .Should().Be(@"Could not read <data>\Config\x.xml");

        ErrorKey.Normalize("Could not read d:/rwmp-harness/runs/r1/a/Config/x.xml", @"D:\rwmp-harness\runs\r1\a")
            .Should().Be("Could not read <data>/Config/x.xml");
    }

    [Test]
    public void ErrorKey_Of_IsEqualForTwoInstances()
    {
        var a = ErrorKey.Of(@"Could not read D:\rwmp-harness\runs\r1\a\Config\x.xml", @"D:\rwmp-harness\runs\r1\a");
        var b = ErrorKey.Of(@"Could not read D:\rwmp-harness\runs\r2\b\Config\x.xml", @"D:\rwmp-harness\runs\r2\b");

        a.Should().Be(b);
        a.Should().Be(Fnv64.Of(@"Could not read <data>\Config\x.xml"));
        ErrorKey.Hex(0xABCUL).Should().Be("0000000000000abc");
    }

    [Test]
    public void EventLine_Format_WritesUtcNameAndFieldsInOrder()
    {
        var e = HarnessEvent.Create(Stamp, "beat", ("timer", "600"), ("behind", "2"), ("valid", "570"));
        EventLine.Format(e).Should().Be("2026-11-14T18:05:29.084Z beat timer=600 behind=2 valid=570");
    }

    [Test]
    public void EventLine_Text_MayHoldSpaces_AndIsWrittenLast()
    {
        var e = HarnessEvent.Create(Stamp, "error", ("text", "a b  c"), ("key", "00ff"));
        EventLine.Format(e).Should().Be("2026-11-14T18:05:29.084Z error key=00ff text=a b  c");

        var broken = HarnessEvent.Create(Stamp, "error", ("key", "00ff"), ("text", "a\r\nb"));
        EventLine.Format(broken).Should().Be("2026-11-14T18:05:29.084Z error key=00ff text=a  b");
    }

    [Test]
    public void EventLine_Format_RejectsWhitespaceOutsideText()
    {
        var e = HarnessEvent.Create(Stamp, "window", ("type", "Dialog Box"));
        var act = () => EventLine.Format(e);
        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void EventLine_TryParse_RoundTrips()
    {
        var events = new[]
        {
            HarnessEvent.Create(Stamp, "beat", ("timer", "600"), ("behind", "2"), ("valid", "570")),
            HarnessEvent.Create(Stamp, "error", ("key", "00ff"), ("text", "a b  c")),
            HarnessEvent.Create(Stamp, "done"),
        };
        foreach (var e in events)
        {
            EventLine.TryParse(EventLine.Format(e), out var parsed).Should().BeTrue();
            parsed.Utc.Should().Be(e.Utc);
            parsed.Name.Should().Be(e.Name);
            parsed.Fields.Should().Equal(e.Fields);
        }

        EventLine.TryParse("2026-11-14T18:05:29.084Z beat timer=600 behind=2", out var beat).Should().BeTrue();
        beat.GetInt("timer").Should().Be(600);
        beat.Get("missing").Should().BeNull();
    }

    [Test]
    public void EventLine_TryParse_RejectsBadLines()
    {
        EventLine.TryParse("beat timer=1", out _).Should().BeFalse();
        EventLine.TryParse("2026-11-14T18:05:29.084Z beat timer", out _).Should().BeFalse();
    }

    [Test]
    public void DigestLine_RoundTrips()
    {
        foreach (var line in new[]
                 {
                     "t=420 w=2505:4334324965826 m0=2505:156344461941627",
                     "s t=600 m0.things=8259:00000000000000ab:0000000000000001"
                 })
        {
            DigestLine.TryParse(line, out var r).Should().BeTrue();
            r.Sampled.Should().Be(line.StartsWith("s "));
            DigestLine.Format(r).Should().Be(line);
        }

        DigestLine.TryParse("t=420 w=2505:1", out var plain).Should().BeTrue();
        plain.Timer.Should().Be(420);
        DigestLine.TryParse("w=1:2", out _).Should().BeFalse();
    }

    [Test]
    public void SharedAssembly_ReferencesNoGameAssembly()
    {
        var names = typeof(PlanParser).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();
        names.Should().NotContain("Assembly-CSharp");
        names.Should().NotContain("UnityEngine");
        names.Should().NotContain("UnityEngine.CoreModule");
    }
}
