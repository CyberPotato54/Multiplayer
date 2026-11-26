using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class SpeedCommandTest
{
    // The group {X, H}: an edge hosted on H with X as the visitor's home.
    private const int X = 1, H = 10, Y = 2, Fac = 100, Fac2 = 200;
    private static readonly VisitKey Key = new(H, Fac);

    private static VisitLinkState Group()
    {
        var s = new VisitLinkState();
        s.Edges[Key] = new VisitEdge { HomeMapIds = [X] };
        return s;
    }

    private static VisitLinkState Alone() => new();

    private static List<KeyValuePair<int, byte>> Votes(params (int Id, byte Vote)[] votes) =>
        votes.Select(v => new KeyValuePair<int, byte>(v.Id, v.Vote)).ToList();

    private static SortedDictionary<int, byte> Map(VisitLinkState s, int id, int timer, byte speed,
        bool server = false) =>
        VisitLinkRules.ApplyMapSpeed(s, id, timer, speed, server);

    private static SortedDictionary<int, byte> Vote(VisitLinkState s, int id, int timer, byte vote, bool server,
        params (int Id, byte Vote)[] votes) =>
        VisitLinkRules.ApplyVote(s, id, timer, vote, server, Votes(votes));

    private static void Apply(Dictionary<int, byte> speeds, SortedDictionary<int, byte> result)
    {
        foreach (var p in result) speeds[p.Key] = p.Value;
    }

    private static readonly int[][] SixOrders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];

    [Test]
    public void ServerPause_MarksTheMap_SuspendsItsEdges_WritesTheMapAlone()
    {
        var s = Group();
        var r = Map(s, H, 100, 0, true);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [H] = 0 }));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void ServerPause_Twice_IsIdempotent()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        var once = VisitLinkRules.Describe(s);
        Map(s, H, 100, 0, true);
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo(once));
    }

    [Test]
    public void PlayerResume_OnAHeldMap_ClearsTheMark_WritesTheMapAlone_EdgeStaysSuspended()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        var r = Map(s, H, 101, 2);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [H] = 2 }));
        Assert.That(s.HeldMaps, Is.Empty);
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void PlayerPause_OnAHeldMap_LeavesTheMark()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        Map(s, H, 101, 0);
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void PlayerSpeed_InAGroup_WritesEveryMapOfTheGroup()
    {
        var r = Map(Group(), X, 100, 2);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [X] = 2, [H] = 2 }));
    }

    [TestCase(2, 1)]
    [TestCase(0, 3)]
    [TestCase(3, 2)]
    public void TwoCommandsOfOneTimer_EveryOrder_GiveTheLowest(int a, int b)
    {
        var s1 = Group();
        Map(s1, X, 100, (byte)a);
        var r1 = Map(s1, H, 100, (byte)b);
        var s2 = Group();
        Map(s2, H, 100, (byte)b);
        var r2 = Map(s2, X, 100, (byte)a);
        var low = (byte)Math.Min(a, b);
        Assert.That(r1, Is.EqualTo(new SortedDictionary<int, byte> { [X] = low, [H] = low }));
        Assert.That(r2, Is.EqualTo(r1));
    }

    [Test]
    public void ThreeCommandsOfOneTimer_AllSixOrders_GiveTheLowest()
    {
        byte[] speeds = [3, 1, 2];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (var o in orders)
        {
            var s = Group();
            SortedDictionary<int, byte> r = null!;
            foreach (var i in o) r = Map(s, X, 100, speeds[i]);
            Assert.That(r[X], Is.EqualTo(1));
            Assert.That(r[H], Is.EqualTo(1));
        }
    }

    [Test]
    public void CommandOfALaterTimer_OverwritesTheRequest()
    {
        var s = Group();
        Map(s, X, 100, 1);
        Assert.That(Map(s, X, 101, 3)[X], Is.EqualTo(3));
    }

    [Test]
    public void CommandForALoneMap_RecordsItsRequest()
    {
        var s = Alone();
        Map(s, Y, 100, 2);
        Assert.That(s.Requests[Y].Timer, Is.EqualTo(100));
        Assert.That(s.Requests[Y].Lowest, Is.EqualTo(2));
        Assert.That(Map(s, Y, 100, 3)[Y], Is.EqualTo(2));
    }

    [Test]
    public void ServerPause_RecordsARequestOfZeroWithTheFlag()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        Assert.That(s.Requests[H].Timer, Is.EqualTo(100));
        Assert.That(s.Requests[H].Lowest, Is.EqualTo(0));
        Assert.That(s.Requests[H].ServerPause, Is.True);
        Assert.That(VisitLinkRules.HasServerPause(s, H, 100), Is.True);
        Assert.That(VisitLinkRules.HasServerPause(s, H, 101), Is.False);
    }

    [Test]
    public void ServerPauseAndAPlayerCommandOnAnotherMap_OfOneTimer_AnyOrder_GiveTheSameSpeeds()
    {
        var a = Group();
        var speedsA = new Dictionary<int, byte>();
        foreach (var p in Map(a, H, 100, 0, true)) speedsA[p.Key] = p.Value;
        var ra = Map(a, X, 100, 2);
        foreach (var p in ra) speedsA[p.Key] = p.Value;
        var b = Group();
        var speedsB = new Dictionary<int, byte>();
        foreach (var p in Map(b, X, 100, 2)) speedsB[p.Key] = p.Value;
        var rb = Map(b, H, 100, 0, true);
        foreach (var p in rb) speedsB[p.Key] = p.Value;
        Assert.That(ra[X], Is.EqualTo(2));
        Assert.That(rb[H], Is.EqualTo(0));
        Assert.That(a.HeldMaps, Is.EqualTo(new[] { H }));
        Assert.That(b.HeldMaps, Is.EqualTo(new[] { H }));
        Assert.That(ra.ContainsKey(H), Is.False);
        // Final speeds per map after both commands: X at 2, H at 0, in both orders.
        Assert.That(speedsA[X], Is.EqualTo(2));
        Assert.That(speedsA[H], Is.EqualTo(0));
        Assert.That(speedsB[X], Is.EqualTo(2));
        Assert.That(speedsB[H], Is.EqualTo(0));
    }

    [Test]
    public void ServerPauseThenTwoPlayerResumesOfOneTimer_StaysHeld()
    {
        var s = Group();
        var first = Map(s, H, 100, 0, true);
        Map(s, H, 100, 2);
        var last = Map(s, H, 100, 3);
        Assert.That(first[H], Is.EqualTo(0));
        Assert.That(last[H], Is.EqualTo(0));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
        Assert.That(s.Requests[H].ServerPause, Is.True);
    }

    [Test]
    public void ServerPauseThenTwoPlayerVotesOfOneTimer_StaysHeld()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        Vote(s, H, 100, 2, false, (H, 2));
        Vote(s, H, 100, 3, false, (H, 3));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void CommandOfALaterTimerForAnotherMapOfTheGroup_IgnoresTheOlderEntry()
    {
        var s = Group();
        Map(s, H, 100, 1);
        Assert.That(Map(s, X, 101, 3), Is.EqualTo(new SortedDictionary<int, byte> { [X] = 3, [H] = 3 }));
    }

    [Test]
    public void ServerCommandAbovePause_NeverChangesTheMark()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        Map(s, H, 101, 2, true);
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void TwoPlayerCommandsAndAPause_AllSixOrders_GiveOneResult()
    {
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (var o in orders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte>();
            foreach (var i in o)
            {
                var r = i switch
                {
                    0 => Map(s, X, 100, 2),
                    1 => Map(s, X, 100, 3),
                    _ => Map(s, H, 100, 0, true),
                };
                foreach (var p in r) speeds[p.Key] = p.Value;
            }

            Assert.That(speeds[X], Is.EqualTo(2), string.Join(",", o));
            Assert.That(speeds[H], Is.EqualTo(0), string.Join(",", o));
            Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
        }
    }

    // The per-map key: both player commands name H, which is not the group's lowest id, and the server pauses X, which
    // is. A request kept under the group's lowest id would leave H at 3 in the order (2 for H, pause X, 3 for H).
    [Test]
    public void TwoPlayerCommandsForTheHigherIdAndAPauseOfTheLowestId_AllSixOrders_GiveOneResult()
    {
        foreach (var o in SixOrders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte>();
            foreach (var i in o)
                Apply(speeds, i switch
                {
                    0 => Map(s, H, 100, 2),
                    1 => Map(s, H, 100, 3),
                    _ => Map(s, X, 100, 0, true),
                });

            Assert.That(speeds[H], Is.EqualTo(2), string.Join(",", o));
            Assert.That(speeds[X], Is.EqualTo(0), string.Join(",", o));
            Assert.That(s.HeldMaps, Is.EqualTo(new[] { X }));
        }
    }

    // Ruling A132 with the per-map key: a vote and a MapTimeSpeed for H and the server pause of X, the group's lowest
    // id. The votes are under H only. Every order ends with H at the lower of the speed and the union and X held at 0.
    // A vote mark kept only under the lowest id, or a request kept under it, gives another value in some order.
    [TestCase(3, 1)]
    [TestCase(1, 3)]
    public void AVoteAndAMapTimeSpeedForTheHigherIdAndAPauseOfTheLowestId_AllSixOrders_GiveOneResult(int speed,
        int union)
    {
        foreach (var o in SixOrders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte>();
            foreach (var i in o)
                Apply(speeds, i switch
                {
                    0 => Vote(s, H, 100, (byte)union, false, (H, (byte)union)),
                    1 => Map(s, H, 100, (byte)speed),
                    _ => Map(s, X, 100, 0, true),
                });

            Assert.That(speeds[H], Is.EqualTo(Math.Min(speed, union)), string.Join(",", o));
            Assert.That(speeds[X], Is.EqualTo(0), string.Join(",", o));
            Assert.That(s.HeldMaps, Is.EqualTo(new[] { X }));
        }
    }

    // Two players vote for H (P Fast, Q Superfast) and the server pauses X. The votes share the global queue, so each
    // order is one client's order; the stored votes after each vote follow it. Every order ends with H at the union, 2.
    [Test]
    public void TwoPlayersVotesForTheHigherIdAndAPauseOfTheLowestId_AllSixOrders_GiveTheUnion()
    {
        foreach (var o in SixOrders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte>();
            var stored = new List<(int Id, byte Vote)>();
            foreach (var i in o)
            {
                if (i == 2)
                {
                    Apply(speeds, Map(s, X, 100, 0, true));
                    continue;
                }

                var vote = (byte)(i == 0 ? 2 : 3);
                stored.Add((H, vote));
                Apply(speeds, Vote(s, H, 100, vote, false, stored.ToArray()));
            }

            Assert.That(speeds[H], Is.EqualTo(2), string.Join(",", o));
            Assert.That(speeds[X], Is.EqualTo(0), string.Join(",", o));
        }
    }

    // Ruling A132, the review's probe E: a lone map, another player's stored vote is Normal and P votes Superfast, so
    // the union (1) is below the vote's own value. A MapTimeSpeed of 2 in the same Timer value: both orders give 1.
    [TestCase(false)]
    [TestCase(true)]
    public void MapTimeSpeedAndAVoteAboveTheUnion_ForALoneMap_BothOrders_GiveTheUnion(bool voteFirst)
    {
        var s = Alone();
        SortedDictionary<int, byte> last;
        if (voteFirst)
        {
            Vote(s, X, 100, 3, false, (X, 1), (X, 3));
            last = Map(s, X, 100, 2);
        }
        else
        {
            Map(s, X, 100, 2);
            last = Vote(s, X, 100, 3, false, (X, 1), (X, 3));
        }

        Assert.That(last, Is.EqualTo(new SortedDictionary<int, byte> { [X] = 1 }));
    }

    // The review's probe F: the same in the group {X, H}, a vote for X and a MapTimeSpeed for H.
    [TestCase(false)]
    [TestCase(true)]
    public void MapTimeSpeedAndAVoteAboveTheUnion_InAGroup_BothOrders_GiveTheUnion(bool voteFirst)
    {
        var s = Group();
        var speeds = new Dictionary<int, byte>();
        if (voteFirst)
        {
            Apply(speeds, Vote(s, X, 100, 3, false, (H, 1), (X, 3)));
            Apply(speeds, Map(s, H, 100, 2));
        }
        else
        {
            Apply(speeds, Map(s, H, 100, 2));
            Apply(speeds, Vote(s, X, 100, 3, false, (H, 1), (X, 3)));
        }

        Assert.That(speeds[X], Is.EqualTo(1));
        Assert.That(speeds[H], Is.EqualTo(1));
    }

    public enum PairLayout { LoneX, GroupVoteXSpeedX, GroupVoteXSpeedH, GroupVoteHSpeedX, GroupVoteHSpeedH }

    // Ruling A132: every pair of a MapTimeSpeed and a vote of one Timer value gives one result in both orders, the
    // lower of the speed and the union after the vote. Player Q's stored vote is Fast (2), under X for the lone map and
    // under H for the group, where the vote and the speed name X or H in all four pairings. Player P's vote is 0 to 4
    // (below, equal to or above the union), or a reset that a client sends for a map tickable: 5 (PlayerResetTickable)
    // removes P's earlier Superfast vote, 7 (ResetTickable, the host's) removes every vote of the tickable. The server
    // sends 6 and 8 only for the world tickable, and 8 goes to SetTimeEverywhere: the two tests below take those paths.
    [Test]
    public void MapTimeSpeedAndAVote_OfOneTimer_BothOrders_GiveOneResult([Values(0, 1, 2, 3, 4)] int speed,
        [Values(0, 1, 2, 3, 4, 5, 7)] int vote, [Values] PairLayout layout)
    {
        var lone = layout == PairLayout.LoneX;
        var voteMap = layout is PairLayout.LoneX or PairLayout.GroupVoteXSpeedX or PairLayout.GroupVoteXSpeedH ? X : H;
        var speedMap = layout is PairLayout.LoneX or PairLayout.GroupVoteXSpeedX or PairLayout.GroupVoteHSpeedX ? X : H;
        var qMap = lone ? X : H;
        (int Id, byte Vote)[] before = vote <= 4 ? [(qMap, 2)] : [(qMap, 2), (voteMap, 3)];
        (int Id, byte Vote)[] after = vote switch
        {
            <= 4 => [(qMap, 2), (voteMap, (byte)vote)],
            5 => [(qMap, 2)],
            _ => before.Where(v => v.Id != voteMap).ToArray(),
        };
        var union = after.Length == 0 ? 0 : after.Min(v => v.Vote);
        var expected = (byte)Math.Min(speed, union);

        foreach (var voteFirst in new[] { true, false })
        {
            var s = lone ? Alone() : Group();
            var speeds = new Dictionary<int, byte>();
            if (voteFirst)
            {
                Apply(speeds, Vote(s, voteMap, 100, (byte)vote, false, after));
                Apply(speeds, Map(s, speedMap, 100, (byte)speed));
            }
            else
            {
                Apply(speeds, Map(s, speedMap, 100, (byte)speed));
                Apply(speeds, Vote(s, voteMap, 100, (byte)vote, false, after));
            }

            Assert.That(speeds[X], Is.EqualTo(expected), $"voteFirst={voteFirst}");
            if (!lone) Assert.That(speeds[H], Is.EqualTo(expected), $"voteFirst={voteFirst}");
        }
    }

    // The round 3 review's probe P1. P's stored vote is Normal; Q votes Fast for the map, and the server resets P's
    // votes with a PlayerResetGlobal for the world tickable (-1: P left, desynced or asked to rejoin). Task 22 keeps
    // that reset on the world line, so it reaches no rule and only removes P's stored votes. The vote and the reset
    // share the global queue; the MapTimeSpeed of 3 runs from the map's queue before, between or after them, and a
    // loader runs it last. Every order gives the union the vote saw: 1 when the vote ran before the reset, 2 when it
    // ran after. In the group {X, H}, P's vote is under X and both commands name H.
    [Test]
    public void WorldResetAroundAVoteAndAMapTimeSpeed_OfOneTimer_EveryOrder_GiveOneResult([Values] bool group,
        [Values] bool resetFirst)
    {
        var target = group ? H : X;
        var expected = resetFirst ? 2 : 1;
        for (var mapAt = 0; mapAt <= 2; mapAt++)
        {
            var s = group ? Group() : Alone();
            var speeds = new Dictionary<int, byte>();
            var p = new List<(int Id, byte Vote)> { (X, 1) };
            var q = new List<(int Id, byte Vote)>();
            var order = (resetFirst ? new[] { "reset", "vote" } : new[] { "vote", "reset" }).ToList();
            order.Insert(mapAt, "map");
            foreach (var c in order)
            {
                if (c == "vote")
                {
                    q.Add((target, 2));
                    Apply(speeds, Vote(s, target, 100, 2, false, p.Concat(q).ToArray()));
                }
                else if (c == "reset")
                    p.Clear();
                else
                    Apply(speeds, Map(s, target, 100, 3));
            }

            var o = string.Join(",", order);
            Assert.That(speeds[target], Is.EqualTo(expected), o);
            if (group) Assert.That(speeds[X], Is.EqualTo(expected), o);
        }
    }

    // The round 3 review's minor (probe P3): a vote for X and the hold pause of H, in the group {X, H}, in one Timer
    // value. Both orders give X 2 and H 0 and one record: a held map of its Timer value carries no Voted mark, so a
    // vote that ran before the pause leaves H's entry as the pause alone writes it.
    [Test]
    public void AVoteAndTheHoldPauseOfAnotherMapOfItsGroup_BothOrders_GiveOneRecord()
    {
        var a = Group();
        var speedsA = new Dictionary<int, byte>();
        Apply(speedsA, Vote(a, X, 100, 2, false, (X, 2)));
        Apply(speedsA, Map(a, H, 100, 0, true));
        var b = Group();
        var speedsB = new Dictionary<int, byte>();
        Apply(speedsB, Map(b, H, 100, 0, true));
        Apply(speedsB, Vote(b, X, 100, 2, false, (X, 2)));
        Assert.That(speedsA, Is.EqualTo(new Dictionary<int, byte> { [X] = 2, [H] = 0 }));
        Assert.That(speedsB, Is.EqualTo(speedsA));
        Assert.That(VisitLinkRules.Describe(b), Is.EqualTo(VisitLinkRules.Describe(a)));
        Assert.That(VisitLinkRules.Digest(b, speedsB), Is.EqualTo(VisitLinkRules.Digest(a, speedsA)));
    }

    // A held map of its Timer value carries no Voted mark: the hold pause clears it and a later vote skips it. The vote
    // still writes the held map at 0.
    [TestCase(false)]
    [TestCase(true)]
    public void AHeldMapOfItsTimerValue_CarriesNoVotedMark(bool pauseFirst)
    {
        var s = Group();
        SortedDictionary<int, byte> last;
        if (pauseFirst)
        {
            Map(s, H, 100, 0, true);
            last = Vote(s, H, 100, 2, false, (H, 2));
        }
        else
        {
            Vote(s, H, 100, 2, false, (H, 2));
            last = Map(s, H, 100, 0, true);
        }

        Assert.That(last[H], Is.EqualTo(0));
        Assert.That(s.Requests[H], Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 0, ServerPause = true }));
    }

    // The server's ResetGlobal (the PauseAll of LowestWins, tickable -1) goes to SetTimeEverywhere on every client, as
    // Task 22 keeps it: it clears every stored vote, writes every map at Paused and reaches no rule, so the record is
    // the same in both orders. With a MapTimeSpeed of the same Timer value the speeds follow the order, the world queue
    // first class that PauseAll has today: a live client that ran the MapTimeSpeed first ends at 0, a loader at the
    // request. The plan's residual paragraph names it.
    [Test]
    public void ResetGlobal_GoesToSetTimeEverywhere_ReachesNoRule()
    {
        static void SetTimeEverywhere(Dictionary<int, byte> speeds)
        {
            foreach (var id in speeds.Keys.ToList()) speeds[id] = 0;
        }

        var live = Alone();
        var liveSpeeds = new Dictionary<int, byte> { [X] = 2 };
        Apply(liveSpeeds, Map(live, X, 100, 3));
        SetTimeEverywhere(liveSpeeds);
        var loader = Alone();
        var loaderSpeeds = new Dictionary<int, byte> { [X] = 2 };
        SetTimeEverywhere(loaderSpeeds);
        Apply(loaderSpeeds, Map(loader, X, 100, 3));
        Assert.That(VisitLinkRules.Describe(loader), Is.EqualTo(VisitLinkRules.Describe(live)));
        Assert.That(liveSpeeds[X], Is.EqualTo(0));
        Assert.That(loaderSpeeds[X], Is.EqualTo(3));
    }

    // The DesiredTimeSpeed setter of a map while a map command executes (ruling A150 and the Task 21 round 3 review):
    // the setter passes the write and the map's current group to ApplySetterWrite and writes the result to every map
    // of that group. The rule records the write when the map lies in an edge of the record, a suspended edge
    // included, so a map that a hold pause cut off records it as well; a map in no edge records nothing and writes
    // itself alone.
    private static SortedDictionary<int, byte> SetterInACommand(VisitLinkState s, int id, int timer, byte speed)
    {
        var group = VisitLinkRules.GroupOf(s, id);
        var write = VisitLinkRules.ApplySetterWrite(s, group, id, timer, speed);
        return new SortedDictionary<int, byte>(group.ToDictionary(m => m, _ => write));
    }

    // Every interleaving of two queues that keeps each queue's own order: a live client runs the commands of one Timer
    // value in arrival order and a loader one map's queue after the other, so each of them runs one of these.
    private static IEnumerable<List<string>> Interleavings(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            yield return a.Concat(b).ToList();
            yield break;
        }

        foreach (var rest in Interleavings(a.Skip(1).ToList(), b))
            yield return rest.Prepend(a[0]).ToList();
        foreach (var rest in Interleavings(a, b.Skip(1).ToList()))
            yield return rest.Prepend(b[0]).ToList();
    }

    // Ruling A150 (open question 18, option b). A command on X that raises a pausing letter writes X's speed through
    // the DesiredTimeSpeed setter inside the command. The setter records the write as X's request of the Timer value
    // and writes the group the group's lowest request, as a MapTimeSpeed does. With a MapTimeSpeed of 1 for H of the
    // same Timer value both orders end with the group at 0 and one record. The two commands lie in two map queues: a
    // live client runs them in arrival order and a loader in the order of AllTickables. Before the ruling the setter
    // reached no rule and the order decided: the pause first gave {1, 1}, the MapTimeSpeed first {0, 0}.
    [Test]
    public void SetterWriteInACommandForX_AndAMapTimeSpeedForH_OfOneTimer_BothOrders_GiveOneResult()
    {
        var pauseFirst = Group();
        var pauseFirstSpeeds = new Dictionary<int, byte> { [X] = 2, [H] = 2 };
        Apply(pauseFirstSpeeds, SetterInACommand(pauseFirst, X, 100, 0));
        Apply(pauseFirstSpeeds, Map(pauseFirst, H, 100, 1));

        var speedFirst = Group();
        var speedFirstSpeeds = new Dictionary<int, byte> { [X] = 2, [H] = 2 };
        Apply(speedFirstSpeeds, Map(speedFirst, H, 100, 1));
        Apply(speedFirstSpeeds, SetterInACommand(speedFirst, X, 100, 0));

        Assert.That(pauseFirstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(speedFirstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(Reqs(pauseFirst), Is.EqualTo("1/100/0|10/100/1"));
        Assert.That(VisitLinkRules.Describe(speedFirst), Is.EqualTo(VisitLinkRules.Describe(pauseFirst)));
    }

    // Ruling A150 with a vote: a letter pause in a command on H and a player's vote of 2 for the group (the votes are
    // under X or under H) in one Timer value. The vote shares the global queue, so a live client runs the two in
    // arrival order and a loader runs the vote first. Both orders end with the group at 0 and one record, and the
    // letter's request is kept under H, the map of the command.
    [Test]
    public void SetterWriteInACommandForH_AndAVoteOfItsGroup_OfOneTimer_BothOrders_GiveOneResult(
        [Values] bool votesUnderX)
    {
        var under = votesUnderX ? X : H;

        var pauseFirst = Group();
        var pauseFirstSpeeds = new Dictionary<int, byte> { [X] = 3, [H] = 3 };
        Apply(pauseFirstSpeeds, SetterInACommand(pauseFirst, H, 100, 0));
        Apply(pauseFirstSpeeds, Vote(pauseFirst, under, 100, 2, false, (under, 2)));

        var voteFirst = Group();
        var voteFirstSpeeds = new Dictionary<int, byte> { [X] = 3, [H] = 3 };
        Apply(voteFirstSpeeds, Vote(voteFirst, under, 100, 2, false, (under, 2)));
        Apply(voteFirstSpeeds, SetterInACommand(voteFirst, H, 100, 0));

        Assert.That(pauseFirstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(voteFirstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(Reqs(pauseFirst), Is.EqualTo("1/100/-/v2|10/100/0/v2"));
        Assert.That(VisitLinkRules.Describe(voteFirst), Is.EqualTo(VisitLinkRules.Describe(pauseFirst)));
    }

    // Ruling A150: a setter write in a command on X, a MapTimeSpeed for H and a vote of the group in one Timer value
    // end at the lowest of the three, with one record, in all six orders. The letter pause writes 0 (the first case);
    // the other cases pin the rule for any value, the vote's union included.
    [TestCase(0, 1, 2)]
    [TestCase(3, 1, 2)]
    [TestCase(3, 2, 1)]
    [TestCase(2, 3, 1)]
    [TestCase(1, 3, 2)]
    public void SetterWriteAMapTimeSpeedAndAVote_OfOneTimer_AllSixOrders_GiveTheLowest(int write, int speed, int vote)
    {
        var low = (byte)Math.Min(write, Math.Min(speed, vote));
        string? record = null;
        foreach (var o in SixOrders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte> { [X] = 4, [H] = 4 };
            foreach (var i in o)
                Apply(speeds, i switch
                {
                    0 => SetterInACommand(s, X, 100, (byte)write),
                    1 => Map(s, H, 100, (byte)speed),
                    _ => Vote(s, X, 100, (byte)vote, false, (X, (byte)vote)),
                });

            var order = string.Join(",", o);
            Assert.That(speeds, Is.EqualTo(new Dictionary<int, byte> { [X] = low, [H] = low }), order);
            record ??= VisitLinkRules.Describe(s);
            Assert.That(VisitLinkRules.Describe(s), Is.EqualTo(record), order);
            Assert.That(Reqs(s), Is.EqualTo($"1/100/{write}/v{vote}|10/100/{speed}/v{vote}"), order);
        }
    }

    // The setter rule alone: it records the write as the map's own request of the Timer value (the minimum, keeping
    // the vote mark), leaves the other maps' entries and the speeds to the caller, and returns the group's lowest
    // request of that Timer value, and after a vote of it no more than the union that vote wrote. An entry of an
    // earlier Timer value is replaced.
    [Test]
    public void ApplySetterWrite_RecordsTheMapsRequest_ReturnsTheGroupsSpeed()
    {
        var s = Group();
        Map(s, X, 99, 1);
        Assert.That(VisitLinkRules.ApplySetterWrite(s, [X, H], X, 100, 3), Is.EqualTo(3));
        Assert.That(s.Requests[X], Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 3 }));
        Assert.That(s.Requests.ContainsKey(H), Is.False);

        Map(s, H, 100, 2);
        Assert.That(VisitLinkRules.ApplySetterWrite(s, [X, H], X, 100, 4), Is.EqualTo(2));
        Assert.That(s.Requests[X], Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 3 }));

        Vote(s, H, 100, 1, false, (H, 1));
        Assert.That(VisitLinkRules.ApplySetterWrite(s, [X, H], X, 100, 3), Is.EqualTo(1));
        Assert.That(s.Requests[X],
            Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 3, Voted = true, VoteUnion = 1 }));
        Assert.That(VisitLinkRules.ApplySetterWrite(s, [X, H], X, 100, 0), Is.EqualTo(0));
        Assert.That(s.Requests[H],
            Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 2, Voted = true, VoteUnion = 1 }));
    }

    // The rule alone for a map that its group does not explain (the Task 21 round 3 review): a map in no edge records
    // nothing and gets its value back, so the feature-off changes stay three; a map whose edges a hold pause suspended
    // is alone in its group and still lies in an edge of the record, as the home or as the host, so its write is its
    // request of the Timer value.
    [Test]
    public void ApplySetterWrite_ForAMapInNoEdge_RecordsNothing_ForAMapInASuspendedEdge_RecordsItsRequest()
    {
        var none = Group();
        Assert.That(VisitLinkRules.ApplySetterWrite(none, [Y], Y, 100, 0), Is.EqualTo(0));
        Assert.That(VisitLinkRules.ApplySetterWrite(none, [Y], Y, 100, 3), Is.EqualTo(3));
        Assert.That(none.Requests, Is.Empty);

        var home = Group();
        Map(home, H, 100, 0, true);
        Assert.That(VisitLinkRules.GroupOf(home, X), Is.EqualTo(new[] { X }));
        Assert.That(VisitLinkRules.ApplySetterWrite(home, [X], X, 100, 0), Is.EqualTo(0));
        Assert.That(VisitLinkRules.ApplySetterWrite(home, [X], X, 100, 3), Is.EqualTo(0));
        Assert.That(home.Requests[X], Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 0 }));

        var host = Group();
        Map(host, X, 100, 0, true);
        Assert.That(VisitLinkRules.GroupOf(host, H), Is.EqualTo(new[] { H }));
        Assert.That(VisitLinkRules.ApplySetterWrite(host, [H], H, 100, 2), Is.EqualTo(2));
        Assert.That(host.Requests[H], Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 2 }));
        Assert.That(host.HeldMaps, Is.EqualTo(new[] { X }));
    }

    // Ruling A150 and the hold pause: a letter pause in a command on X and the hold pause of H in one Timer value. The
    // server sends the pause last in its Timer value, so a live client runs the command first; a loader that runs H's
    // queue before X's runs the pause first, and X is alone after it. The setter records the write whenever X lies in
    // an edge of the record, a suspended edge included (the Task 21 round 3 review), so both orders end with both maps
    // at 0 and one record.
    [Test]
    public void SetterWriteInACommandForX_AndTheHoldPauseOfH_OfOneTimer_BothOrders_GiveOneResult()
    {
        var first = Group();
        var firstSpeeds = new Dictionary<int, byte> { [X] = 2, [H] = 2 };
        Apply(firstSpeeds, SetterInACommand(first, X, 100, 0));
        Apply(firstSpeeds, Map(first, H, 100, 0, true));

        var last = Group();
        var lastSpeeds = new Dictionary<int, byte> { [X] = 2, [H] = 2 };
        Apply(lastSpeeds, Map(last, H, 100, 0, true));
        Apply(lastSpeeds, SetterInACommand(last, X, 100, 0));

        Assert.That(firstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(lastSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }));
        Assert.That(Reqs(first), Is.EqualTo("1/100/0|10/100/0/p"));
        Assert.That(VisitLinkRules.Describe(last), Is.EqualTo(VisitLinkRules.Describe(first)));
    }

    // The Task 21 round 3 review: in the group {X, H} at 2, a command on X raises a pausing letter (the setter writes 0)
    // and the player then sends MapTimeSpeed 3 for X, both in X's queue; H's queue holds the hold pause of H, after a
    // player's MapTimeSpeed of 2 for H or alone. All in one Timer value (a held value, such as a lag wait). Every
    // interleaving of the two queues ends with X and H at 0 and one record: the letter's request of 0 stays X's
    // request when the pause ran first, so the later MapTimeSpeed for X takes it. When the setter recorded nothing for
    // a map that the pause cut off, a loader that ran H's queue first ended with X at 3 (or at 2, the request the
    // pause carried) and a live client with X at 0.
    [Test]
    public void SetterWriteAndAMapTimeSpeedForX_AndTheHoldPauseOfH_OfOneTimer_EveryOrder_GiveOneResult(
        [Values] bool requestForH)
    {
        var orders = Interleavings(["letter", "x"], requestForH ? ["h", "pause"] : ["pause"]).ToList();
        Assert.That(orders, Has.Count.EqualTo(requestForH ? 6 : 3));
        foreach (var order in orders)
        {
            var s = Group();
            var speeds = new Dictionary<int, byte> { [X] = 2, [H] = 2 };
            foreach (var c in order)
                Apply(speeds, c switch
                {
                    "letter" => SetterInACommand(s, X, 100, 0),
                    "x" => Map(s, X, 100, 3),
                    "h" => Map(s, H, 100, 2),
                    _ => Map(s, H, 100, 0, true),
                });

            var o = string.Join(",", order);
            Assert.That(speeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [H] = 0 }), o);
            Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }), o);
            Assert.That(Reqs(s), Is.EqualTo("1/100/0|10/100/0/p"), o);
        }
    }

    // The group {X, Y, H} of ruling A135: H hosts two visiting factions whose homes are X and Y, or one faction with
    // both homes. The hold pause of H suspends every edge, so it cuts the group into three maps of their own.
    private static VisitLinkState GroupOfThree(bool oneFaction)
    {
        var s = new VisitLinkState();
        if (oneFaction)
            s.Edges[Key] = new VisitEdge { HomeMapIds = [X, Y] };
        else
        {
            s.Edges[Key] = new VisitEdge { HomeMapIds = [X] };
            s.Edges[new VisitKey(H, Fac2)] = new VisitEdge { HomeMapIds = [Y] };
        }

        return s;
    }

    private static string Reqs(VisitLinkState s) => VisitLinkRules.Describe(s).Split(";q=")[1];

    private static Dictionary<int, byte> AllAtThree() => new() { [X] = 3, [Y] = 3, [H] = 3 };

    // Ruling A135, the residual of a cut (the round 2 review of round 3): a hold pause that cuts a group of three or
    // more maps, in the Timer value of a player's MapTimeSpeed for another map of that group. All three maps run at 3;
    // the player sends 1 for X and the server pauses H. The command reaches Y only when it ran before the pause,
    // because after the pause X is alone: X 1, Y 1, H 0 when the command ran first, X 1, Y 3, H 0 when the pause ran
    // first.
    // The two commands lie in two map queues. The server sends the pause last in its Timer value, so a live client
    // runs the command first; only a loader that runs H's queue before X's takes the second order. The requests are
    // per map, so the record is the same in both orders. The plan's residual paragraph states the case, which the
    // lead accepted.
    [Test]
    public void HoldPauseCutsAGroupOfThree_AMapTimeSpeedForAnotherMap_ReachesTheCutOffMapOnlyWhenFirst(
        [Values] bool oneFaction)
    {
        var first = GroupOfThree(oneFaction);
        var firstSpeeds = AllAtThree();
        Apply(firstSpeeds, Map(first, X, 100, 1));
        Apply(firstSpeeds, Map(first, H, 100, 0, true));
        var last = GroupOfThree(oneFaction);
        var lastSpeeds = AllAtThree();
        Apply(lastSpeeds, Map(last, H, 100, 0, true));
        Apply(lastSpeeds, Map(last, X, 100, 1));
        Assert.That(firstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [Y] = 1, [H] = 0 }));
        Assert.That(lastSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [Y] = 3, [H] = 0 }));
        Assert.That(VisitLinkRules.Describe(last), Is.EqualTo(VisitLinkRules.Describe(first)));
        Assert.That(Reqs(first), Is.EqualTo("1/100/1|10/100/0/p"));
    }

    // Ruling A135, the same cut with a vote: a player's vote of 1 for X (the votes are under X only) and the hold pause
    // of H in one Timer value. The vote shares the global queue and the pause H's queue. The speeds follow the order as
    // above, and so does the record: the vote marks Y only when it ran before the pause, so Y's entry, Describe and
    // Digest differ by order. No client runs the pause first: the server sends it last in its Timer value and a loader
    // runs the global queue first, so the second order is an order of the pure rules only.
    [Test]
    public void HoldPauseCutsAGroupOfThree_AVoteForAnotherMap_ReachesTheCutOffMapOnlyWhenFirst(
        [Values] bool oneFaction)
    {
        var first = GroupOfThree(oneFaction);
        var firstSpeeds = AllAtThree();
        Apply(firstSpeeds, Vote(first, X, 100, 1, false, (X, 1)));
        Apply(firstSpeeds, Map(first, H, 100, 0, true));
        var last = GroupOfThree(oneFaction);
        var lastSpeeds = AllAtThree();
        Apply(lastSpeeds, Map(last, H, 100, 0, true));
        Apply(lastSpeeds, Vote(last, X, 100, 1, false, (X, 1)));
        Assert.That(firstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [Y] = 1, [H] = 0 }));
        Assert.That(lastSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [Y] = 3, [H] = 0 }));
        Assert.That(Reqs(first), Is.EqualTo("1/100/-/v1|2/100/-/v1|10/100/0/p"));
        Assert.That(Reqs(last), Is.EqualTo("1/100/-/v1|10/100/0/p"));
    }

    // Ruling A135 with the setter write of ruling A150: a letter pause in a command on X and the hold pause of H, which
    // cuts the group of three, in one Timer value. All three maps run at 3. The command first writes the whole group
    // at 0; after the pause X is alone and its setter writes X alone, so Y keeps 3. The server sends the pause last in
    // its Timer value, so only a loader that runs H's queue before X's takes the second order. This is the A135 cut,
    // which the setter's write had before the ruling as well. X still lies in an edge after the pause, so the setter
    // records its request in both orders and the record is the same (the Task 21 round 3 review).
    [Test]
    public void HoldPauseCutsAGroupOfThree_ASetterWriteInACommandForAnotherMap_ReachesTheCutOffMapOnlyWhenFirst(
        [Values] bool oneFaction)
    {
        var first = GroupOfThree(oneFaction);
        var firstSpeeds = AllAtThree();
        Apply(firstSpeeds, SetterInACommand(first, X, 100, 0));
        Apply(firstSpeeds, Map(first, H, 100, 0, true));
        var last = GroupOfThree(oneFaction);
        var lastSpeeds = AllAtThree();
        Apply(lastSpeeds, Map(last, H, 100, 0, true));
        Apply(lastSpeeds, SetterInACommand(last, X, 100, 0));
        Assert.That(firstSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [Y] = 0, [H] = 0 }));
        Assert.That(lastSpeeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 0, [Y] = 3, [H] = 0 }));
        Assert.That(Reqs(first), Is.EqualTo("1/100/0|10/100/0/p"));
        Assert.That(VisitLinkRules.Describe(last), Is.EqualTo(VisitLinkRules.Describe(first)));
    }

    // The order of the three commands of a pause's Timer value: "own" (a player's MapTimeSpeed of 1 for the paused
    // map) runs before "pause" on every client, because they share the paused map's queue and the server sends the
    // pause last in its Timer value; the third command runs before, between or after them.
    private static IEnumerable<List<string>> AroundOwnAndPause(string third)
    {
        for (var at = 0; at <= 2; at++)
        {
            var order = new List<string> { "own", "pause" };
            order.Insert(at, third);
            yield return order;
        }
    }

    // Round 5 (the review of the A135 round, option b): in the group {X, H} a player's MapTimeSpeed of 1 for the map
    // the server pauses, a player's MapTimeSpeed of 3 for the other map and the hold pause, in one Timer value, both
    // maps at 3 before. A live client runs the other map's command first; a loader whose map order runs the paused
    // map's queue first runs it last. The pause records the paused map's request on the other map of its group, so
    // every order ends with the other map at 1, the paused map held at 0 and one record; before, the loader's order
    // left the other map at 3. The pause names the higher id H or the lowest id X, which pins the per-map key.
    [Test]
    public void HoldPauseAfterARequestForItsMap_CarriesItToTheGroup_EveryOrder_GivesOneResult([Values] bool pauseLowest)
    {
        var paused = pauseLowest ? X : H;
        var other = pauseLowest ? H : X;
        foreach (var order in AroundOwnAndPause("other"))
        {
            var s = Group();
            var speeds = new Dictionary<int, byte> { [X] = 3, [H] = 3 };
            foreach (var c in order)
                Apply(speeds, c switch
                {
                    "own" => Map(s, paused, 100, 1),
                    "other" => Map(s, other, 100, 3),
                    _ => Map(s, paused, 100, 0, true),
                });

            var o = string.Join(",", order);
            Assert.That(speeds[other], Is.EqualTo(1), o);
            Assert.That(speeds[paused], Is.EqualTo(0), o);
            Assert.That(s.HeldMaps, Is.EqualTo(new[] { paused }), o);
            Assert.That(Reqs(s), Is.EqualTo(pauseLowest ? "1/100/0/p|10/100/1" : "1/100/1|10/100/0/p"), o);
        }
    }

    // Round 5 in the group {X, Y, H} of ruling A135: the same with the pause of H, which cuts the group. The pause
    // records H's request on X and on Y, so the command for X that runs after it takes it as well: X 1, Y 1, H 0 and
    // one record in every order. The cut residual of A135 (a command for X reaches Y only when it ran first) is
    // unchanged.
    [Test]
    public void HoldPauseAfterARequestForItsMap_CarriesItAcrossTheCut_EveryOrder_GivesOneResult(
        [Values] bool oneFaction)
    {
        foreach (var order in AroundOwnAndPause("x"))
        {
            var s = GroupOfThree(oneFaction);
            var speeds = AllAtThree();
            foreach (var c in order)
                Apply(speeds, c switch
                {
                    "own" => Map(s, H, 100, 1),
                    "x" => Map(s, X, 100, 3),
                    _ => Map(s, H, 100, 0, true),
                });

            var o = string.Join(",", order);
            Assert.That(speeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [Y] = 1, [H] = 0 }), o);
            Assert.That(Reqs(s), Is.EqualTo("1/100/1|2/100/1|10/100/0/p"), o);
        }
    }

    // Round 5, the vote form of the review's probe: a vote of 3 for X (the votes are under X only), the player's
    // MapTimeSpeed of 1 for H and the hold pause of H. A vote runs before the pause on every client (a live client gets
    // the pause last and a loader runs the global queue first); the order of the pure rules that runs it after the
    // pause gives the same result and record, because the pause recorded H's request on X.
    [Test]
    public void HoldPauseAfterARequestForItsMap_AVoteForAnotherMap_EveryOrder_GivesOneResult()
    {
        foreach (var order in AroundOwnAndPause("vote"))
        {
            var s = Group();
            var speeds = new Dictionary<int, byte> { [X] = 3, [H] = 3 };
            foreach (var c in order)
                Apply(speeds, c switch
                {
                    "own" => Map(s, H, 100, 1),
                    "vote" => Vote(s, X, 100, 3, false, (X, 3)),
                    _ => Map(s, H, 100, 0, true),
                });

            var o = string.Join(",", order);
            Assert.That(speeds, Is.EqualTo(new Dictionary<int, byte> { [X] = 1, [H] = 0 }), o);
            Assert.That(Reqs(s), Is.EqualTo("1/100/1/v3|10/100/0/p"), o);
        }
    }

    // Round 5: the pause carries only a MapTimeSpeed request of its own Timer value. A request of an earlier Timer
    // value, or an entry that holds only a vote's mark (built by hand: a vote marks the whole group, so the rules
    // never leave one on the paused map alone), reaches no other map.
    [Test]
    public void HoldPause_CarriesOnlyARequestOfItsTimerValue()
    {
        var earlier = Group();
        Map(earlier, H, 99, 1);
        Map(earlier, H, 100, 0, true);
        Assert.That(earlier.Requests.ContainsKey(X), Is.False);
        Assert.That(Map(earlier, X, 100, 3), Is.EqualTo(new SortedDictionary<int, byte> { [X] = 3 }));
        var marked = Group();
        marked.Requests[H] = new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 2,
        };
        Map(marked, H, 100, 0, true);
        Assert.That(marked.Requests.ContainsKey(X), Is.False);
    }

    // A MapTimeSpeed takes a union only from a vote of its own Timer value that marked its group: with none, with a
    // vote of an earlier Timer value, or with a vote for a map outside its group, it writes its request.
    [Test]
    public void MapTimeSpeed_WithoutAVoteOfItsTimerValue_WritesItsRequest()
    {
        Assert.That(Map(Alone(), X, 100, 2)[X], Is.EqualTo(2));
        var other = Alone();
        Vote(other, Y, 100, 0, false, (Y, 0));
        Assert.That(Map(other, X, 100, 2)[X], Is.EqualTo(2));
        var g = Group();
        Vote(g, X, 99, 1, false, (X, 1));
        Assert.That(Map(g, H, 100, 3), Is.EqualTo(new SortedDictionary<int, byte> { [X] = 3, [H] = 3 }));
    }

    // Ruling A132: a vote records no Lowest. It marks each map of its group for its Timer value with the union it
    // wrote, keeps the request a MapTimeSpeed of that Timer value recorded, and replaces an entry of an earlier Timer
    // value.
    [Test]
    public void Vote_MarksEveryMapOfItsGroup_AndRecordsNoLowest()
    {
        var s = Group();
        Map(s, H, 100, 2);
        Map(s, X, 99, 1);
        Vote(s, X, 100, 3, false, (X, 3));
        Assert.That(s.Requests[H],
            Is.EqualTo(new SpeedRequest { Timer = 100, Lowest = 2, Voted = true, VoteUnion = 3 }));
        Assert.That(s.Requests[X], Is.EqualTo(new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 3,
        }));
        Assert.That(VisitLinkRules.GroupRequest(s, [X], 100), Is.Null);
        Assert.That(VisitLinkRules.GroupRequest(s, [X, H], 100), Is.EqualTo(2));
    }

    // The minor of the round 2 review: Ultrafast (4) is a player speed vote, so it lifts the mark of a held map.
    [Test]
    public void UltrafastVote_IsAPlayerSpeedVote_ClearsTheMark()
    {
        var s = Group();
        Map(s, H, 90, 0, true);
        var r = Vote(s, H, 100, 4, false, (H, 4));
        Assert.That(s.HeldMaps, Is.Empty);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [H] = 4 }));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void VoteForALoneMap_AfterACommandOfOneTimer_TakesTheRequest()
    {
        var s = Alone();
        Map(s, X, 100, 1);
        Assert.That(Vote(s, X, 100, 3, false, (X, 3))[X], Is.EqualTo(1));
    }

    // Ruling A132: a server vote records no Lowest and no hold flag; it sets only the Voted mark and its union.
    [Test]
    public void ServerVote_RecordsNoLowest_OnlyTheVotedMark()
    {
        var s = Alone();
        Vote(s, X, 100, 1, true, (X, 1));
        Assert.That(s.Requests[X], Is.EqualTo(new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 1,
        }));
        Assert.That(VisitLinkRules.GroupRequest(s, [X], 100), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ServerPauseAndPlayerResumeOfTheSameMap_OfOneTimer_BothOrders_LeaveItHeldAtZero(bool pauseFirst)
    {
        var s = Group();
        SortedDictionary<int, byte> last;
        if (pauseFirst)
        {
            Map(s, H, 100, 0, true);
            last = Map(s, H, 100, 2);
        }
        else
        {
            Map(s, H, 100, 2);
            last = Map(s, H, 100, 0, true);
        }

        Assert.That(last[H], Is.EqualTo(0));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ServerPauseAndPlayerVoteResumeOfTheSameMap_OfOneTimer_BothOrders_LeaveItHeldAtZero(bool pauseFirst)
    {
        var s = Group();
        SortedDictionary<int, byte> last;
        if (pauseFirst)
        {
            Map(s, H, 100, 0, true);
            last = Vote(s, H, 100, 2, false, (H, 2));
        }
        else
        {
            Vote(s, H, 100, 2, false, (H, 2));
            last = Map(s, H, 100, 0, true);
        }

        Assert.That(last[H], Is.EqualTo(0));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void ServerPauseThenResumeOfALaterTimer_ClearsTheMark()
    {
        var s = Group();
        Map(s, H, 100, 0, true);
        Map(s, H, 101, 2);
        Assert.That(s.HeldMaps, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PlayerPauseAndPlayerResumeOfAHeldMap_BothOrders_ClearTheMark(bool pauseFirst)
    {
        var s = Group();
        Map(s, H, 90, 0, true);
        if (pauseFirst)
        {
            Map(s, H, 100, 0);
            Map(s, H, 100, 2);
        }
        else
        {
            Map(s, H, 100, 2);
            Map(s, H, 100, 0);
        }

        Assert.That(s.HeldMaps, Is.Empty);
    }

    // Ruling A132: votes record no Lowest, so the last vote of the Timer value writes the union after it, and its
    // union replaces the one an earlier vote stored. Revision 2 stored the union as a request and kept Q's stale 0;
    // revision 3 stored each vote's own value.
    [Test]
    public void Vote_RecordsNoLowest_TheLastVoteWritesTheUnion()
    {
        var s = Alone();
        // Player Q's stored vote is 0; P votes 2 (union 0).
        Assert.That(Vote(s, X, 100, 2, false, (X, 0), (X, 2))[X], Is.EqualTo(0));
        // Q then votes 3: the union is 2.
        var r = Vote(s, X, 100, 3, false, (X, 2), (X, 3));
        Assert.That(s.Requests[X], Is.EqualTo(new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 2,
        }));
        Assert.That(r[X], Is.EqualTo(2));
        // A MapTimeSpeed after both takes the last union, not the stale 0.
        Assert.That(Map(s, X, 100, 3)[X], Is.EqualTo(2));
    }

    [Test]
    public void ResetVote_RecordsNoLowest_AndLeavesTheMark()
    {
        var s = Group();
        s.HeldMaps.Add(X);
        var r = Vote(s, X, 100, 5, false, (X, 3));
        Assert.That(VisitLinkRules.GroupRequest(s, [X, H], 100), Is.Null);
        Assert.That(s.Requests[X].Voted, Is.True);
        Assert.That(s.Requests[H].Voted, Is.True);
        Assert.That(s.Requests[X].VoteUnion, Is.EqualTo(3));
        Assert.That(s.Requests[H].VoteUnion, Is.EqualTo(3));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { X }));
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [X] = 3, [H] = 3 }));
    }

    [Test]
    public void Vote_InAGroup_WritesTheLowestVoteOfTheUnion()
    {
        var r = Vote(Group(), X, 100, 2, false, (X, 2), (H, 1));
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [X] = 1, [H] = 1 }));
    }

    [Test]
    public void Vote_ResumeOfAHeldMap_ClearsTheMark()
    {
        var s = Group();
        s.HeldMaps.Add(H);
        Vote(s, H, 100, 1, false, (H, 1));
        Assert.That(s.HeldMaps, Is.Empty);
    }

    [Test]
    public void Vote_PauseOfAHeldMap_LeavesIt()
    {
        var s = Group();
        s.HeldMaps.Add(H);
        Vote(s, H, 100, 0, false, (H, 0));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void Vote_ServerReset_NeverMarksOrResumes()
    {
        var s = Group();
        s.HeldMaps.Add(H);
        Vote(s, H, 100, 2, true, (H, 2));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { H }));
    }

    [Test]
    public void Vote_NoVotesLeft_GivesPaused()
    {
        var r = Vote(Alone(), X, 100, 7, false);
        Assert.That(r[X], Is.EqualTo(0));
    }

    [Test]
    public void LinkThenUnlink_EachMapTakesItsOwnVotes()
    {
        var s = Group();
        var before = VisitLinkRules.Groups(s);
        var votes = new List<KeyValuePair<int, byte>> { new(X, 0), new(H, 1) };
        s.Edges.Clear();
        var r = VisitLinkRules.SplitSpeedsFromVotes(before, VisitLinkRules.Groups(s), votes);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [X] = 0, [H] = 1 }));
    }

    [Test]
    public void SplitSpeeds_ListsEveryMapWhoseGroupSetChanged()
    {
        var votes = new List<KeyValuePair<int, byte>> { new(1, 3), new(2, 2), new(3, 1) };
        var r = VisitLinkRules.SplitSpeedsFromVotes([[1, 2, 3]], [[1, 2]], votes);
        Assert.That(r, Is.EqualTo(new SortedDictionary<int, byte> { [1] = 2, [2] = 2, [3] = 1 }));
        Assert.That(VisitLinkRules.SplitSpeedsFromVotes([[1, 2, 3]], [[1, 2, 3]], votes), Is.Empty);
    }

    [Test]
    public void SplitSpeeds_AMapThatWasAlone_IsNotListed() =>
        Assert.That(VisitLinkRules.SplitSpeedsFromVotes([], [[1, 2]], [new(1, 1)]), Is.Empty);
}
