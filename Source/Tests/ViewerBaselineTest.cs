using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ViewerBaselineTest
{
    private static (int, int)[] Decode(IEnumerable<byte[]> payloads) =>
        payloads.Select(p => { var r = new ByteReader(p); return (r.ReadInt32(), r.ReadInt32()); }).ToArray();

    [Test]
    public void Payloads_AreOneMoveFromNoMapPerViewer_InPlayerIdOrder()
    {
        var payloads = ViewerBaseline.Payloads([(7, 0), (2, -2), (5, 0)]);

        Assert.That(Decode(payloads), Is.EqualTo(new[] { (-1, -2), (-1, 0), (-1, 0) }));
    }

    [Test]
    public void Payloads_LeaveOutAPlayerWithNoView()
    {
        Assert.That(ViewerBaseline.Payloads([(1, -1), (2, -5), (3, 1)]), Has.Count.EqualTo(1));
    }

    [TestCase(-1, -1)]
    [TestCase(-2, -2)]
    [TestCase(0, 0)]
    [TestCase(12, 12)]
    [TestCase(-3, -1)]
    [TestCase(int.MinValue, -1)]
    public void Sanitize_KeepsAMapAndTheWorld_AndMakesAnythingElseNoView(int reported, int stored) =>
        Assert.That(ViewerBaseline.Sanitize(reported), Is.EqualTo(stored));

    private static byte[] Stored(CommandType t, byte[] data) =>
        ScheduledCommand.Serialize(new ScheduledCommand(t, 1, 0, ScheduledCommand.Global, 1, data));

    private static byte[] Count(int from, int to) => Stored(CommandType.PlayerCount, ByteWriter.GetBytes(from, to));

    [Test]
    public void ClosingPayloads_OfABalancedLog_AreNone() =>
        Assert.That(ViewerBaseline.ClosingPayloads([Count(-1, 0), Count(-1, 1), Count(0, -1), Count(1, -1)]), Is.Empty);

    [Test]
    public void ClosingPayloads_OfABaselineAndAMoveWithoutALeave_CloseTheOpenView()
    {
        // One viewer of map 0 in the baseline, then a move to map 1 and no leave.
        var closing = ViewerBaseline.ClosingPayloads([Count(-1, 0), Count(0, 1)]);

        Assert.That(Decode(closing), Is.EqualTo(new[] { (1, -1) }));
    }

    [Test]
    public void ClosingPayloads_CloseOnePerViewer_PerId_InAscendingOrder_TheWorldFirst()
    {
        var closing = ViewerBaseline.ClosingPayloads(
            [Count(-1, 3), Count(-1, 0), Count(-1, 3), Count(-1, ViewerBaseline.WorldMapId), Count(-1, 0), Count(0, -1)]);

        Assert.That(Decode(closing), Is.EqualTo(new[] { (-2, -1), (0, -1), (3, -1), (3, -1) }));
    }

    [Test]
    public void ClosingPayloads_ClampAtZero_ALeaveBeforeAnyJoinCountsNothing()
    {
        // Applied by a client: map 2 stays 0 after the first leave, and the enter makes it 1; the world stays 0.
        var closing = ViewerBaseline.ClosingPayloads([Count(2, -1), Count(-1, 2), Count(ViewerBaseline.WorldMapId, -1)]);

        Assert.That(Decode(closing), Is.EqualTo(new[] { (2, -1) }));
    }

    // The model below mirrors the client: AsyncWorldTimeComp.ApplyPlayerCount (a move out of a map or the world lowers its count,
    // a move into one raises it, a map the client does not hold counts nothing) and AsyncTimeComp.DecreasePlayerCount (never
    // below 0). The next test reads that client source, so a change of the rule there fails here and not silently.
    [Test]
    public void TheClientRule_TheModelMirrors_IsPinnedInTheClientSource()
    {
        var apply = System.Text.RegularExpressions.Regex.Replace(
            ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ApplyPlayerCount").ToString(), @"\s+", " ");
        Assert.That(apply, Does.Contain("if (previousMapId >= 0)"));
        Assert.That(apply, Does.Contain("DecreasePlayerCount() ?? -1"));
        Assert.That(apply, Does.Contain("else if (previousMapId == VTRSync.WorldMapId)"));
        Assert.That(apply, Does.Contain("Math.Max(0, Multiplayer.AsyncWorldTime.CurrentPlayerCount - 1)"));
        Assert.That(apply, Does.Contain("if (newMapId >= 0)"));
        Assert.That(apply, Does.Contain("IncreasePlayerCount() ?? -1"));
        Assert.That(apply, Does.Contain("else if (newMapId == VTRSync.WorldMapId)"));
        Assert.That(apply, Does.Contain("Multiplayer.AsyncWorldTime.CurrentPlayerCount += 1"));
        Assert.That(apply, Does.Contain("Find.Maps.FirstOrDefault(x => x.uniqueID == previousMapId)"));
        Assert.That(apply, Does.Contain("Find.Maps.FirstOrDefault(x => x.uniqueID == newMapId)"));

        var time = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(ClientSource.File("AsyncTime/AsyncTimeComp.cs")), @"\s+", " ");
        Assert.That(time, Does.Contain("DecreasePlayerCount() => CurrentPlayerCount = Math.Max(0, CurrentPlayerCount - 1);"));
        Assert.That(time, Does.Contain("IncreasePlayerCount() => CurrentPlayerCount += 1;"));
    }

    [Test]
    public void ClosingPayloads_AreRightForAClient_ThatHoldsFewerMapsThanTheServerCounted()
    {
        // The server's count is never below a client's (a client counts nothing on a map it does not hold, and both clamp at
        // 0), and a closing command on a count that is already 0 changes nothing. Model both over every short log.
        int[] ids = [-2, 0, 1];
        var moves = from f in new[] { -1, -2, 0, 1 } from t in new[] { -1, -2, 0, 1 } where f != t select (f, t);
        var all = moves.ToArray();
        var rng = new Random(7);
        for (var run = 0; run < 500; run++)
        {
            var log = Enumerable.Range(0, rng.Next(1, 9)).Select(_ => all[rng.Next(all.Length)]).ToList();
            var holds = new HashSet<int>(ids.Where(_ => rng.Next(2) == 0)) { -2 };
            var client = ids.ToDictionary(i => i, _ => 0);
            foreach (var (f, t) in log)
            {
                if (client.ContainsKey(f) && holds.Contains(f)) client[f] = Math.Max(0, client[f] - 1);
                if (client.ContainsKey(t) && holds.Contains(t)) client[t]++;
            }

            foreach (var (f, t) in Decode(ViewerBaseline.ClosingPayloads(log.Select(m => Count(m.f, m.t)))))
            {
                Assert.That(t, Is.EqualTo(-1));
                if (client.ContainsKey(f) && holds.Contains(f)) client[f] = Math.Max(0, client[f] - 1);
            }

            Assert.That(client.Values, Is.All.EqualTo(0), string.Join(",", log));
        }
    }

    [Test]
    public void ClosingPayloads_SkipWhatIsNotAReadablePlayerCount()
    {
        var unreadable = new byte[] { 1 };
        var shortData = Stored(CommandType.PlayerCount, [1, 2, 3]);
        var closing = ViewerBaseline.ClosingPayloads(
            [Stored(CommandType.Sync, ByteWriter.GetBytes(-1, 5)), unreadable, shortData, Count(-1, 4)]);

        Assert.That(Decode(closing), Is.EqualTo(new[] { (4, -1) }));
    }
}
