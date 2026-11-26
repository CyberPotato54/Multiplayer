using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class DesyncSummaryTest
{
    private static List<uint> States(int n, int changeAt = -1)
    {
        var list = Enumerable.Range(0, n).Select(i => (uint)(i + 1)).ToList();
        if (changeAt >= 0) list[changeAt] += 1000;
        return list;
    }

    private static SyncOpinion Opinion(int mapThreeChange, int traces, int shift = 1) => new()
    {
        startTick = 1230450,
        commandRandomStates = States(4),
        worldRandomStates = States(30),
        mapRandomStates =
        [
            new MapRandomState { mapId = 0, randomStates = States(30) },
            new MapRandomState { mapId = 3, randomStates = States(30, mapThreeChange) }
        ],
        traceHashes = Enumerable.Range(0, traces).Select(i => i < 41077 ? i : i + shift).ToList(),
        roundMode = RoundModeEnum.ToNearest
    };

    [Test]
    public void RendersTheSpecExample()
    {
        const string expected =
            "Incident 000007-20261114T203322Z\n" +
            "anna differs from reference dylan in the window starting at tick 1230450.\n" +
            "First difference: Wrong random state on map 3\n" +
            "\n" +
            "list                    reference   player      first index that differs\n" +
            "round mode              ToNearest   ToNearest   -\n" +
            "map ids                 0, 3        0, 3        -\n" +
            "map 0 random states     30          30          -\n" +
            "map 3 random states     30          30          17\n" +
            "world random states     30          30          -\n" +
            "command random states   4           4           -\n" +
            "trace hashes            58211       58190       41077\n";

        var text = DesyncSummary.Render("000007-20261114T203322Z", "anna", "dylan", 1230450,
            "Wrong random state on map 3", Opinion(-1, 58211), Opinion(17, 58190, 2));

        Assert.That(text, Is.EqualTo(expected));
        Assert.That(text, Does.Not.Contain(" \n"));
    }

    [Test]
    public void EachKindOfDifference()
    {
        var reference = Opinion(-1, 10);
        var other = Opinion(-1, 10);
        other.roundMode = RoundModeEnum.Downward;
        other.mapRandomStates = [new MapRandomState { mapId = 0, randomStates = States(30) }];
        other.worldRandomStates = States(30, 5);
        other.commandRandomStates = States(2);
        other.traceHashes = reference.traceHashes.Take(6).ToList();

        var lines = DesyncSummary.Render("x", "p", "r", 1, "m", reference, other).Split('\n');

        Assert.That(lines.Single(l => l.StartsWith("round mode")), Does.EndWith("ToNearest   Downward    differs"));
        Assert.That(lines.Single(l => l.StartsWith("map ids")), Does.EndWith("0, 3        0           differs"));
        Assert.That(lines.Single(l => l.StartsWith("map 3 random states")), Does.EndWith("30          -           0"));
        Assert.That(lines.Single(l => l.StartsWith("world random states")), Does.EndWith("30          30          5"));
        Assert.That(lines.Single(l => l.StartsWith("command random states")), Does.EndWith("4           2           2"));
        Assert.That(lines.Single(l => l.StartsWith("trace hashes")), Does.EndWith("10          6           6"));
    }

    [Test]
    public void EmptyAndMissingLists()
    {
        var lines = DesyncSummary.Render("x", "p", "r", 1, "m", new SyncOpinion(), Opinion(-1, 3))
            .Split('\n');

        Assert.That(lines.Single(l => l.StartsWith("world random states")), Does.EndWith("missing     30          0"));
        Assert.That(lines.Single(l => l.StartsWith("trace hashes")), Does.EndWith("missing     3           0"));
        Assert.That(lines.Single(l => l.StartsWith("map ids")), Does.EndWith("            0, 3        differs"));

        var bothMissing = DesyncSummary.Render("x", "p", "r", 1, "m", new SyncOpinion(),
            new SyncOpinion { worldRandomStates = [] }).Split('\n');
        Assert.That(bothMissing.Single(l => l.StartsWith("world random states")), Does.EndWith("missing     0           -"));
    }
}
