using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class TimingWindowTest
{
    [Test]
    public void Line_SumsCountTotalLongestAndBytes()
    {
        var window = new TimingWindow(0);
        window.Add(2.4, 1000);
        window.Add(10.6, 2500);
        window.Add(0.2, 0);
        Assert.That(window.TakeLine(61000),
            Is.EqualTo("Timing: sync opinions in the last 61 s: 3, 13 ms in all, longest 11 ms, bytes 3500."));
    }

    [Test]
    public void EmptyWindow_GivesNoLine_AndStartsANewWindow()
    {
        var window = new TimingWindow(0);
        Assert.That(window.TakeLine(60000), Is.Null);
        window.Add(5, 100);
        Assert.That(window.TakeLine(90000), Does.Contain("in the last 30 s: 1,"));
    }

    [Test]
    public void TakeLine_Resets()
    {
        var window = new TimingWindow(0);
        window.Add(1, 1);
        Assert.That(window.TakeLine(1000), Is.Not.Null);
        Assert.That(window.Count, Is.EqualTo(0));
        Assert.That(window.TakeLine(2000), Is.Null);
    }
}
