using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class DigestCompareTest
{
    private string dir = "";

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "digest-compare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    private static string L(int t, int w, string m0) => $"t={t} w={w} m0={m0} ids=100:20\n";

    private string Write(string name, string text)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private (string a, string b) FirstDiffFiles() =>
        (Write("a.txt", L(4, 1, "30:9") + L(5, 1, "30:9")), Write("b.txt", L(4, 1, "30:9") + L(5, 1, "30:8")));

    private (string a, string b) EqualFiles()
    {
        var text = L(1, 1, "1:1") + L(2, 1, "2:1") + L(3, 1, "3:1");
        return (Write("a.txt", text), Write("b.txt", text));
    }

    [Test]
    public void EqualFiles_GiveNoDiffAndCountCommonTicks()
    {
        var (a, b) = EqualFiles();
        var s = DigestComparer.FromFiles(a, b);
        s.FirstDiff.Should().BeNull();
        s.Level0Ticks.Should().Be(3);
    }

    [Test]
    public void FirstDiff_NamesTickLevelAndField()
    {
        var s = DigestComparer.FromText(L(5, 1, "30:9"), L(5, 1, "30:8"));
        s.FirstDiff.Should().Be(new DigestDiff(5, 0, "m0", "30:9", "30:8", "pair"));
    }

    [Test]
    public void FirstDiff_IsTheSmallestTick_EvenWhenFoundLater()
    {
        var a = L(3, 1, "1:1") + "t=7 w=2 m0=1:1 ids=100:20\n";
        var b = L(7, 1, "1:1") + "t=3 w=1 m0=1:1 ids=101:20\n";
        var s = DigestComparer.FromText(a, b);
        s.FirstDiff!.Tick.Should().Be(3);
        s.FirstDiff.Field.Should().Be("ids");
    }

    [Test]
    public void OnlyCommonTicksAreCompared()
    {
        var a = string.Concat(Enumerable.Range(1, 10).Select(t => L(t, 1, "1:1")));
        var b = string.Concat(Enumerable.Range(1, 5).Select(t => L(t, 1, "1:1")));
        var s = DigestComparer.FromText(a, b);
        s.Level0Ticks.Should().Be(5);
        s.FirstDiff.Should().BeNull();
    }

    [Test]
    public void MapOnOneSideOnly_IsADifference()
    {
        var a = "t=4 w=1 m0=1:1 m1=24:3 ids=100:20\n";
        var b = "t=4 w=1 m0=1:1 ids=100:20\n";
        var s = DigestComparer.FromText(a, b);
        s.FirstDiff.Should().Be(new DigestDiff(4, 0, "m1", "24:3", DigestComparer.Missing, "pair"));
    }

    [Test]
    public void RepeatedTickThatMatches_IsEqual()
    {
        var a = L(1, 1, "1:1") + L(2, 1, "1:1") + L(3, 1, "1:1");
        var b = L(1, 1, "1:1") + L(2, 1, "1:1") + L(3, 1, "1:1") + L(3, 1, "1:1");
        var s = DigestComparer.FromText(a, b);
        s.RepeatsB.Should().Be(1);
        s.Level0Ticks.Should().Be(3);
        s.FirstDiff.Should().BeNull();
    }

    [Test]
    public void RepeatedTickThatDiffers_IsARepeatDiff()
    {
        var a = "t=3 w=1 m0=18:9\n";
        var b = "t=3 w=1 m0=18:9\nt=3 w=1 m0=18:5\n";
        var s = DigestComparer.FromText(a, b);
        s.FirstDiff.Should().Be(new DigestDiff(3, 0, "m0", "18:9", "18:5", "repeat-b"));
    }

    [Test]
    public void Level1LinesCompareSeparately()
    {
        const string sa = "s t=600 m0.things=3:00000000000000aa:00000000000000bb\n";
        var s = DigestComparer.FromText(sa, "t=600 w=1 m0=1:1\n");
        s.Level1Ticks.Should().Be(0);

        s = DigestComparer.FromText(sa, sa);
        s.Level1Ticks.Should().Be(1);
        s.FirstDiff.Should().BeNull();

        s = DigestComparer.FromText(sa, "s t=600 m0.things=3:00000000000000aa:00000000000000bc\n");
        s.FirstDiff!.Level.Should().Be(1);
        s.FirstDiff.Field.Should().Be("m0.things");
    }

    [Test]
    public void FromText_DropsALastLineWithoutLineFeed()
    {
        var a = "t=1 w=1:7 m0=1\nt=2 w=2:7 m0=1\n";
        var b = "t=1 w=1:7 m0=1\nt=2 w=2:7 m0=1";
        var cut = DigestComparer.FromText(a, b);
        cut.Level0Ticks.Should().Be(1);
        cut.FirstDiff.Should().BeNull();
        cut.BadLines.Should().Be(0);
    }

    [Test]
    public void FromText_DropsAShorterCutLastLineThatStillParses()
    {
        var a = "t=1 w=1:7 m0=1\nt=2 w=2:7 m0=1\n";
        var b = "t=1 w=1:7 m0=1\nt=2 w=2:7";
        var cut = DigestComparer.FromText(a, b);
        cut.Level0Ticks.Should().Be(1);
        cut.FirstDiff.Should().BeNull();
        cut.BadLines.Should().Be(0);
    }

    [Test]
    public void BadLines_AreCountedAndSkipped()
    {
        var s = DigestComparer.FromText("garbage\nt=x\n", "");
        s.BadLines.Should().Be(2);
    }

    private static void Feed(DigestComparer c, int from, int to, string side)
    {
        for (var t = from; t <= to; t++)
            c.Add(side, L(t, 1, "1:1").TrimEnd((char)10));
    }

    [Test]
    public void WindowZero_KeepsEverything()
    {
        var c = new DigestComparer();
        Feed(c, 1, 100000, "a");
        Feed(c, 1, 100000, "b");
        c.Add("a", L(1, 1, "9:9").TrimEnd((char)10));
        c.Summary().RepeatsUnchecked.Should().Be(0);
        c.FirstDiff.Should().NotBeNull();
        c.FirstDiff!.Kind.Should().Be("repeat-a");
    }

    [Test]
    public void Window_DropsOldRecords()
    {
        var c = new DigestComparer(1000);
        for (var t = 1; t <= 5000; t++)
        {
            c.Add("a", L(t, 1, "1:1").TrimEnd((char)10));
            c.Add("b", L(t, 1, "1:1").TrimEnd((char)10));
        }

        c.Add("a", L(100, 1, "9:9").TrimEnd((char)10));
        c.FirstDiff.Should().BeNull();
        c.Summary().RepeatsUnchecked.Should().Be(1);
    }

    [Test]
    public void Window_KeepsALatePairInside()
    {
        var c = new DigestComparer(1000);
        Feed(c, 1, 5000, "a");
        for (var t = 1; t <= 5000; t++)
            if (t != 4500)
                c.Add("b", L(t, 1, "1:1").TrimEnd((char)10));

        c.Add("b", L(4500, 1, "2:2").TrimEnd((char)10));
        c.FirstDiff.Should().Be(new DigestDiff(4500, 0, "m0", "1:1", "2:2", "pair"));
        c.Summary().RepeatsUnchecked.Should().Be(0);
    }

    [Test]
    public void Window_WaitsForTheSlowerSide()
    {
        var c = new DigestComparer(1000);
        Feed(c, 1, 5000, "a");
        for (var t = 1; t <= 5000; t++)
            c.Add("b", L(t, 1, t == 100 ? "2:2" : "1:1").TrimEnd((char)10));

        c.FirstDiff!.Tick.Should().Be(100);
        c.Summary().RepeatsUnchecked.Should().Be(0);
        c.HeldRecords.Should().BeLessThanOrEqualTo(2 * 1001);
    }

    [Test]
    public void ForEnd_WindowsOnlyAboveTwoHundredThousand()
    {
        foreach (var (end, unchecked_) in new[] { (200000, 0), (200001, 1) })
        {
            var c = DigestComparer.ForEnd(end);
            Feed(c, 1, 40000, "a");
            Feed(c, 1, 40000, "b");
            c.Add("a", L(3000, 1, "9:9").TrimEnd((char)10));
            if (unchecked_ == 1)
            {
                c.FirstDiff.Should().BeNull();
                c.Summary().RepeatsUnchecked.Should().Be(1);
            }
            else
            {
                c.FirstDiff!.Kind.Should().Be("repeat-a");
                c.Summary().RepeatsUnchecked.Should().Be(0);
            }
        }
    }

    [Test]
    public void Window_BoundsMemory()
    {
        var c = new DigestComparer(36000);
        for (var t = 1; t <= 1000000; t++)
        {
            c.Add("a", "t=" + t + " w=1");
            c.Add("b", "t=" + t + " w=1");
            if (t % 1000 == 0)
                c.HeldRecords.Should().BeLessThanOrEqualTo(4 * 36000);
        }

        c.HeldRecords.Should().BeLessThanOrEqualTo(4 * 36000);
        c.Summary().Level0Ticks.Should().Be(1000000);
    }

    [Test]
    public void Add_RefusesAnUnknownSide()
    {
        var c = new DigestComparer();
        var act = () => c.Add("c", "t=1");
        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void CompareVerb_PrintsTheFirstDifferenceAndExitsOne()
    {
        var (a, b) = FirstDiffFiles();
        var w = new StringWriter();
        HarnessMain.Run(new[] { "compare", a, b }, w).Should().Be(1);
        w.ToString().Should().Contain("first difference at tick 5 level 0 m0: 30:9 | 30:8 (pair)");
    }

    [Test]
    public void CompareVerb_EqualExitsZero()
    {
        var (a, b) = EqualFiles();
        var w = new StringWriter();
        HarnessMain.Run(new[] { "compare", a, b }, w).Should().Be(0);
        w.ToString().Should().StartWith("equal over 3 ticks at level 0");
    }

    [Test]
    public void CompareVerb_MissingFileExitsThree()
    {
        var (a, _) = EqualFiles();
        var missing = Path.Combine(dir, "nope.txt");
        var w = new StringWriter();
        HarnessMain.Run(new[] { "compare", a, missing }, w).Should().Be(3);
        w.ToString().Should().Contain($"cannot read {missing}");
    }

    [Test]
    public void VisitLinkMismatch_IsReportedByName()
    {
        var a = "t=7 w=1 m0=30:9 ids=100:20 visitlink=111\n";
        var b = "t=7 w=1 m0=30:9 ids=100:20 visitlink=222\n";
        var s = DigestComparer.FromText(a, b);
        s.FirstDiff.Should().Be(new DigestDiff(7, 0, "visitlink", "111", "222", "pair"));
        DigestComparer.Describe(s.FirstDiff!).Should().Contain("visitlink");
    }
}
