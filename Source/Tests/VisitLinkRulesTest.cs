using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkRulesTest
{
    private const int HostMap = 10, HomeA = 1, HomeB = 2, FacA = 100, FacB = 200, FacC = 300;
    private static readonly VisitKey Key = new(HostMap, FacA);

    // B's colony owns the map 10 as a second home, so A visiting it and B visiting the map 11 form a chain.
    private static readonly Dictionary<int, int[]> ChainHomes =
        new() { [FacA] = [HomeA], [FacB] = [HomeB, HostMap], [FacC] = [3] };

    private static CensusInput Input(int timer = 60, bool enabled = true, IEnumerable<VisitKey>? visitors = null,
        IEnumerable<VisitKey>? hostile = null, IDictionary<int, byte>? speeds = null,
        Dictionary<int, int[]>? homes = null, IEnumerable<int>? maps = null, int? maxRunning = null)
    {
        var v = new Dictionary<VisitKey, int>();
        foreach (var k in visitors ?? []) v[k] = 1;
        return new CensusInput(timer, enabled, (maps ?? [1, 2, 3, 4, 10, 11, 12]).ToList(),
            new[] { FacA, FacB, FacC }, v,
            homes ?? new Dictionary<int, int[]> { [FacA] = [HomeA], [FacB] = [HomeB], [FacC] = [3] },
            (hostile ?? []).ToList(), speeds != null ? new Dictionary<int, byte>(speeds) : new Dictionary<int, byte>(),
            maxRunning ?? VisitLinkRules.MaxRunningTicks);
    }

    private static CensusResult Run(VisitLinkState s, CensusInput i) => VisitLinkRules.Census(s, i);

    private static VisitLinkState Linked(VisitKey? key = null)
    {
        var s = new VisitLinkState();
        var k = key ?? Key;
        Run(s, Input(visitors: [k]));
        return s;
    }

    private static IEnumerable<VisitChangeKind> Kinds(CensusResult r) => r.Changes.Select(c => c.Kind);

    [Test]
    public void Start_OnFirstCensusWithAVisitor()
    {
        var s = new VisitLinkState();
        var r = Run(s, Input(timer: 120, visitors: [Key]));
        Assert.That(s.Edges.Keys, Is.EqualTo(new[] { Key }));
        Assert.That(s.Edges[Key].HomeMapIds, Is.EqualTo(new[] { HomeA }));
        Assert.That(s.Edges[Key].StartedAtTimer, Is.EqualTo(120));
        Assert.That(Kinds(r), Is.EqualTo(new[] { VisitChangeKind.Started }));
    }

    [Test]
    public void NoStart_ForAHostilePair()
    {
        var s = new VisitLinkState();
        Run(s, Input(visitors: [Key], hostile: [Key]));
        Assert.That(s.Edges, Is.Empty);
    }

    [Test]
    public void NoStart_ForAFactionWithoutHomes()
    {
        var s = new VisitLinkState();
        Run(s, Input(visitors: [Key], homes: new Dictionary<int, int[]>()));
        Assert.That(s.Edges, Is.Empty);
    }

    [Test]
    public void NoStart_ForADismissedOrDeclinedPair()
    {
        var s = new VisitLinkState();
        s.Dismissed[Key] = 0;
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
        s = new VisitLinkState();
        s.Declined.Add(Key);
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
    }

    [Test]
    public void NoStart_WhenTheFeatureIsOff()
    {
        var s = new VisitLinkState();
        Run(s, Input(enabled: false, visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
    }

    [Test]
    public void SwitchedOff_RemovesEveryEdge()
    {
        var s = Linked();
        var r = Run(s, Input(enabled: false, visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
        Assert.That(r.Changes.Single().Reason, Is.EqualTo(VisitLinkRules.ReasonSwitchedOff));
    }

    [Test]
    public void Linger_299KeepsAndAt300Removes()
    {
        var s = Linked();
        s.Edges[Key].EmptyTicks = 239;
        Run(s, Input());
        Assert.That(s.Edges[Key].EmptyTicks, Is.EqualTo(299));
        Assert.That(s.Edges, Has.Count.EqualTo(1));
        var r = Run(s, Input());
        Assert.That(s.Edges, Is.Empty);
        Assert.That(r.Changes.Single().Reason, Is.EqualTo(VisitLinkRules.ReasonVisitorsLeft));
    }

    [Test]
    public void Linger_AVisitorInBetweenResetsTheCount()
    {
        var s = Linked();
        for (var i = 0; i < 4; i++) Run(s, Input());
        Assert.That(s.Edges[Key].EmptyTicks, Is.EqualTo(240));
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].EmptyTicks, Is.EqualTo(0));
        for (var i = 0; i < 4; i++) Run(s, Input());
        Assert.That(s.Edges, Has.Count.EqualTo(1));
    }

    [Test]
    public void TimeLimit_RemovesTheEdgeAndDismissesThePair()
    {
        var s = Linked();
        s.Edges[Key].RunningTicks = VisitLinkRules.MaxRunningTicks - 120;
        Run(s, Input(visitors: [Key]));
        var r = Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
        Assert.That(s.Dismissed.ContainsKey(Key));
        Assert.That(Kinds(r), Is.EqualTo(new[] { VisitChangeKind.Ended, VisitChangeKind.Dismissed }));
        Assert.That(r.Changes[0].Reason, Is.EqualTo(VisitLinkRules.ReasonTimeLimit));
    }

    [Test]
    public void TimeLimit_KeepLinkResetsTheCount()
    {
        var s = Linked();
        s.Edges[Key].RunningTicks = VisitLinkRules.MaxRunningTicks - 60;
        s.Edges[Key].RunningTicks = 0; // what KeepLink writes
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Has.Count.EqualTo(1));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(60));
    }

    [Test]
    public void Dismissal_ClearsAfter300EmptyTicksInARowOnly()
    {
        var s = new VisitLinkState();
        s.Dismissed[Key] = 0;
        for (var i = 0; i < 4; i++) Run(s, Input());
        Assert.That(s.Dismissed[Key], Is.EqualTo(240));
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Dismissed[Key], Is.EqualTo(0), "a returning visitor resets the count");
        Assert.That(s.Edges, Is.Empty, "and the pair stays dismissed");
        for (var i = 0; i < 4; i++) Run(s, Input());
        Assert.That(s.Dismissed.ContainsKey(Key));
        Run(s, Input());
        Assert.That(s.Dismissed, Is.Empty);
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Has.Count.EqualTo(1));
    }

    [Test]
    public void Decline_SurvivesAnyNumberOfEmptyCensuses()
    {
        var s = new VisitLinkState();
        s.Declined.Add(Key);
        for (var i = 0; i < 50; i++) Run(s, Input());
        Assert.That(s.Declined, Does.Contain(Key));
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Is.Empty);
        s.Declined.Remove(Key); // what LinkAgain writes
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Has.Count.EqualTo(1));
    }

    [Test]
    public void Decline_IsDroppedWhenTheHostMapOrFactionIsGone()
    {
        var s = new VisitLinkState();
        s.Declined.Add(Key);
        s.Declined.Add(new VisitKey(HostMap, 999));
        Run(s, Input());
        Assert.That(s.Declined, Is.EqualTo(new[] { Key }));
        Run(s, Input(maps: [1, 2]));
        Assert.That(s.Declined, Is.Empty);
    }

    [Test]
    public void End_TheHostAndTheVisitorInOneValue_TheHostDecides()
    {
        var s = Linked();
        s.Edges[Key].EndedBy = 1;
        s.Edges[Key].EndedBy = Math.Max(s.Edges[Key].EndedBy, (byte)2);
        var r = Run(s, Input(visitors: [Key]));
        Assert.That(s.Declined, Does.Contain(Key));
        Assert.That(s.Dismissed, Is.Empty);
        Assert.That(Kinds(r), Is.EqualTo(new[] { VisitChangeKind.Ended, VisitChangeKind.Declined }));
    }

    [Test]
    public void End_ByTheVisitor_Dismisses()
    {
        var s = Linked();
        s.Edges[Key].EndedBy = 1;
        var r = Run(s, Input(visitors: [Key]));
        Assert.That(s.Dismissed[Key], Is.EqualTo(0));
        Assert.That(s.Declined, Is.Empty);
        Assert.That(s.Edges, Is.Empty);
        Assert.That(Kinds(r), Is.EqualTo(new[] { VisitChangeKind.Ended, VisitChangeKind.Dismissed }));
    }

    [Test]
    public void War_RemovesTheEdgeAndDismissesThePair()
    {
        var s = Linked();
        var r = Run(s, Input(visitors: [Key], hostile: [Key]));
        Assert.That(s.Edges, Is.Empty);
        Assert.That(s.Dismissed.ContainsKey(Key));
        Assert.That(r.Changes[0].Reason, Is.EqualTo(VisitLinkRules.ReasonWar));
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges, Is.Empty, "dismissed while visitors stay");
    }

    [Test]
    public void Running_CountsOnlyWhileActiveAndNotAllPaused()
    {
        var s = Linked();
        var running = new Dictionary<int, byte> { [HomeA] = 1, [HostMap] = 0 };
        Run(s, Input(visitors: [Key], speeds: running));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(120), "start census counts too, one is already in the setup");
        var paused = new Dictionary<int, byte> { [HomeA] = 0, [HostMap] = 0 };
        Run(s, Input(visitors: [Key], speeds: paused));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(120));
    }

    [Test]
    public void Suspended_AddsNothing_AndResumesWhenNeitherEndIsHeld()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HomeA);
        Assert.That(s.Edges[Key].Suspended);
        var before = s.Edges[Key].RunningTicks;
        var r = Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(before));
        Assert.That(Kinds(r), Does.Not.Contain(VisitChangeKind.Resumed));
        VisitLinkRules.NoteResume(s, HomeA);
        r = Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended, Is.False);
        Assert.That(Kinds(r), Does.Contain(VisitChangeKind.Resumed));
    }

    [Test]
    public void Suspended_StaysWhileTheOtherEndIsStillHeld()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HomeA);
        VisitLinkRules.NoteServerPause(s, HostMap);
        VisitLinkRules.NoteResume(s, HomeA);
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended);
    }

    [Test]
    public void MapGone_RemovesTheEdge()
    {
        var s = Linked();
        var r = Run(s, Input(visitors: [Key], maps: [HostMap, 3]));
        Assert.That(s.Edges, Is.Empty);
        Assert.That(r.Changes.Single().Reason, Is.EqualTo(VisitLinkRules.ReasonMapGone));
    }

    [Test]
    public void HeldMarkAndRequest_OfAGoneMapAreDropped()
    {
        var s = new VisitLinkState();
        s.HeldMaps.Add(99);
        s.Requests[99] = new SpeedRequest { Timer = 1, Lowest = 2 };
        Run(s, Input());
        Assert.That(s.HeldMaps, Is.Empty);
        Assert.That(s.Requests, Is.Empty);
    }

    [Test]
    public void JoinedHome_IsReportedForANewHomeOfAnExistingEdge()
    {
        var s = Linked();
        var homes = new Dictionary<int, int[]> { [FacA] = [HomeA, 4] };
        var r = Run(s, Input(visitors: [Key], homes: homes));
        Assert.That(r.Changes.Single(), Is.EqualTo(new VisitChange(VisitChangeKind.JoinedHome, Key, "", 4)));
        Assert.That(s.Edges[Key].HomeMapIds, Is.EqualTo(new[] { HomeA, 4 }));
    }

    [Test]
    public void Groups_OneEdge()
    {
        var s = Linked();
        Assert.That(VisitLinkRules.GroupOf(s, HostMap), Is.EqualTo(new[] { HomeA, HostMap }));
        Assert.That(VisitLinkRules.GroupOf(s, HomeA), Is.EqualTo(new[] { HomeA, HostMap }));
        Assert.That(VisitLinkRules.GroupOf(s, 3), Is.EqualTo(new[] { 3 }));
        Assert.That(VisitLinkRules.Groups(s), Has.Count.EqualTo(1));
    }

    [Test]
    public void Groups_AChainOfThree()
    {
        var s = new VisitLinkState();
        var k1 = new VisitKey(HostMap, FacA);   // A visits the map 10 (B's)
        var k2 = new VisitKey(11, FacB);        // B visits the map 11 (C's)
        Run(s, Input(visitors: [k1, k2], homes: ChainHomes));
        Assert.That(VisitLinkRules.GroupOf(s, HomeA), Is.EqualTo(new[] { HomeA, HomeB, HostMap, 11 }));
        Assert.That(VisitLinkRules.Groups(s).Single(), Is.EqualTo(new[] { HomeA, HomeB, HostMap, 11 }));
    }

    [Test]
    public void Groups_MutualEdges_GiveOneGroup()
    {
        var s = new VisitLinkState();
        var k1 = new VisitKey(HostMap, FacA);
        var k2 = new VisitKey(HomeA, FacB);
        Run(s, Input(visitors: [k1, k2]));
        Assert.That(VisitLinkRules.Groups(s).Single(), Is.EqualTo(new[] { HomeA, HomeB, HostMap }));
        s.Edges[k2].Suspended = true;
        Assert.That(VisitLinkRules.Groups(s).Single(), Is.EqualTo(new[] { HomeA, HostMap }));
    }

    [Test]
    public void Groups_TwoEdgesOnOneHost()
    {
        var s = new VisitLinkState();
        Run(s, Input(visitors: [new VisitKey(HostMap, FacA), new VisitKey(HostMap, FacB)]));
        Assert.That(VisitLinkRules.Groups(s).Single(), Is.EqualTo(new[] { HomeA, HomeB, HostMap }));
    }

    [Test]
    public void Groups_ASplitWhenAnEdgeEnds()
    {
        var s = new VisitLinkState();
        var k1 = new VisitKey(HostMap, FacA);
        var k2 = new VisitKey(11, FacB);
        Run(s, Input(visitors: [k1, k2], homes: ChainHomes));
        for (var i = 0; i < 5; i++) Run(s, Input(visitors: [k2], homes: ChainHomes));
        var groups = VisitLinkRules.Groups(s);
        Assert.That(groups, Has.Count.EqualTo(1));
        Assert.That(groups[0], Is.EqualTo(new[] { HomeB, HostMap, 11 }));
    }

    [Test]
    public void Groups_AreOrderedByLowestId()
    {
        var s = new VisitLinkState();
        Run(s, Input(visitors: [new VisitKey(11, FacC), new VisitKey(HostMap, FacA)]));
        var g = VisitLinkRules.Groups(s);
        Assert.That(g.Select(x => x[0]), Is.EqualTo(new[] { 1, 3 }));
    }

    [TestCase(new byte[] { 1, 2 }, ExpectedResult = 1)]
    [TestCase(new byte[] { 3, 0, 2 }, ExpectedResult = 0)]
    [TestCase(new byte[] { 4 }, ExpectedResult = 4)]
    [TestCase(new byte[] { 2, 2 }, ExpectedResult = 2)]
    public int StartSpeed_AnyPausedGivesPaused_ElseTheLowest(byte[] speeds) => VisitLinkRules.StartSpeed(speeds);

    private static IReadOnlyList<int[]> G(params int[][] groups) => groups;

    private static Dictionary<int, byte> S(params (int id, byte speed)[] s) => s.ToDictionary(p => p.id, p => p.speed);

    [Test]
    public void StartRule_TwoLoneMaps_LowestRunning()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G(), G([1, 10]), S((1, 3), (10, 2)), new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [1] = 2 }));
    }

    [Test]
    public void StartRule_AnyPartPaused_GivesPaused()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G(), G([1, 10]), S((1, 3), (10, 0)), new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [1] = 0 }));
    }

    [Test]
    public void StartRule_AGroupCountsByItsSpeed_AndALoneMapByItsOwn()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 10]), G([1, 2, 10]), S((1, 3), (10, 3), (2, 1)),
            new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [1] = 1, [10] = 1 }));
    }

    [Test]
    public void StartRule_AMergeOfTwoGroups()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 10], [2, 11]), G([1, 2, 10, 11]),
            S((1, 4), (10, 4), (2, 2), (11, 2)), new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [1] = 2, [10] = 2 }));
    }

    [Test]
    public void StartRule_AResume_IsTheSameAsAStart()
    {
        // The suspended edge was no group before; its two maps are lone parts.
        var r = VisitLinkRules.SpeedsAfterCensus(G(), G([1, 10]), S((1, 0), (10, 2)), new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [10] = 0 }));
    }

    [Test]
    public void StartRule_AJoinedHome_TakesTheGroupSpeed()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 10]), G([1, 4, 10]), S((1, 2), (10, 2), (4, 0)),
            new List<int> { 4 });
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [4] = 2 }));
    }

    [Test]
    public void StartRule_ASplit_ChangesNothing()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 2, 10]), G([2, 10]), S((1, 3), (2, 3), (10, 3)),
            new List<int>());
        Assert.That(r, Is.Empty);
    }

    [Test]
    public void FixUp_AppliesWithoutAMembershipChange()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 10]), G([1, 10]), S((1, 3), (10, 2)), new List<int>());
        Assert.That(r, Is.EqualTo(new Dictionary<int, byte> { [1] = 2 }));
    }

    [Test]
    public void FixUp_DoesNotApplyWhenMembershipChanged()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G([1, 2, 10]), G([1, 10]), S((1, 3), (10, 2)), new List<int>());
        Assert.That(r, Is.Empty);
    }

    [Test]
    public void StartRule_ResultKeysAreSorted()
    {
        var r = VisitLinkRules.SpeedsAfterCensus(G(), G([5, 10, 20]), S((5, 4), (10, 3), (20, 2)), new List<int>());
        Assert.That(r.Keys, Is.EqualTo(new[] { 5, 10 }));
    }

    [TestCase(1, 2, 1, ExpectedResult = (byte)2)]
    [TestCase(1, 2, 2, ExpectedResult = (byte)1)]
    [TestCase(1, 2, 3, ExpectedResult = (byte)0)]
    [TestCase(1, 1, 1, ExpectedResult = (byte)2)]
    public byte CanEnd_HostVisitorAndAThirdFaction(int host, int visitor, int acting) =>
        VisitLinkRules.CanEnd(host, visitor, acting);

    [Test]
    public void CanKeep_OnlyTheHost()
    {
        Assert.That(VisitLinkRules.CanKeep(1, 1));
        Assert.That(VisitLinkRules.CanKeep(1, 2), Is.False);
        Assert.That(VisitLinkRules.CanKeep(1, 3), Is.False);
    }

    [Test]
    public void HoldMarker_ServerPauseMarksAndSuspends_PlayerNonPauseClears_PlayerPauseLeavesIt()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HostMap);
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { HostMap }));
        Assert.That(s.Edges[Key].Suspended);
        Assert.That(VisitLinkRules.GroupOf(s, HostMap), Is.EqualTo(new[] { HostMap }));
        // A player pause is not reported to the rules, so the mark stays.
        Assert.That(s.HeldMaps, Does.Contain(HostMap));
        VisitLinkRules.NoteResume(s, HostMap);
        Assert.That(s.HeldMaps, Is.Empty);
        Assert.That(s.Edges[Key].Suspended, "the edge waits for the next census");
    }

    [Test]
    public void KeyOrder_OfEveryOutputList()
    {
        var s = new VisitLinkState();
        var r = Run(s, Input(visitors: [new VisitKey(12, FacB), new VisitKey(HostMap, FacC), new VisitKey(HostMap, FacA)]));
        Assert.That(r.Changes.Select(c => c.Key), Is.Ordered);
        Assert.That(s.Edges.Keys, Is.Ordered);
        var keys = new[] { new VisitKey(2, 1), new VisitKey(1, 5), new VisitKey(1, 2) }.OrderBy(k => k).ToArray();
        Assert.That(keys, Is.EqualTo(new[] { new VisitKey(1, 2), new VisitKey(1, 5), new VisitKey(2, 1) }));
    }

    [Test]
    public void Census_ClearsTheRequests()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Request(s, 1, 60, 2);
        Run(s, Input());
        Assert.That(s.Requests, Is.Empty);
    }

    [TestCase(new[] { 1, 2 }, new byte[] { 1, 0 }, ExpectedResult = 0)]
    [TestCase(new[] { 2 }, new byte[] { 1, 0 }, ExpectedResult = 1)]
    [TestCase(new[] { 7 }, new byte[] { 1, 0 }, ExpectedResult = 0)]
    public int LowestVote_OverTheGivenIds(int[] ids, byte[] votes) =>
        VisitLinkRules.LowestVote(new[]
        {
            new KeyValuePair<int, byte>(1, votes[1]), new KeyValuePair<int, byte>(2, votes[0]),
        }, ids);

    [Test]
    public void Digest_ChangesWithEveryPartOfTheRecord()
    {
        var s = Linked();
        var sp = new Dictionary<int, byte> { [1] = 1 };
        var d0 = VisitLinkRules.Digest(s, sp);
        s.Edges[Key].RunningTicks++;
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(d0));
        s.Edges[Key].RunningTicks--;
        Assert.That(VisitLinkRules.Digest(s, sp), Is.EqualTo(d0));
        sp[1] = 2;
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(d0));
        sp[1] = 1;
        s.HeldMaps.Add(4);
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(d0));
        s.HeldMaps.Clear();
        s.Declined.Add(Key);
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(d0));
    }

    [Test]
    public void NewEdge_OnAHeldHostMap_StartsSuspended()
    {
        var s = new VisitLinkState();
        s.HeldMaps.Add(HostMap);
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended, Is.True);
        Assert.That(VisitLinkRules.GroupOf(s, HostMap), Is.EqualTo(new[] { HostMap }));
        Run(s, Input(timer: 120, visitors: [Key]));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(0));
    }

    [Test]
    public void NewEdge_WhenAHomeMapIsHeld_StartsSuspended()
    {
        var s = new VisitLinkState();
        s.HeldMaps.Add(HomeA);
        Run(s, Input(visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void SuspendedAtCreation_ResumesAtACensusWhenTheMarkIsGone()
    {
        var s = new VisitLinkState();
        s.HeldMaps.Add(HostMap);
        Run(s, Input(visitors: [Key]));
        VisitLinkRules.NoteResume(s, HostMap);
        var r = Run(s, Input(timer: 120, visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended, Is.False);
        Assert.That(Kinds(r), Does.Contain(VisitChangeKind.Resumed));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(VisitLinkRules.CensusInterval));
        var before = s.Edges[Key].RunningTicks;
        Run(s, Input(timer: 180, visitors: [Key]));
        Assert.That(s.Edges[Key].RunningTicks, Is.EqualTo(before + VisitLinkRules.CensusInterval));
    }

    [Test]
    public void JoinedHomeThatIsHeld_SuspendsTheEdge()
    {
        var s = Linked();
        s.HeldMaps.Add(4);
        var homes = new Dictionary<int, int[]> { [FacA] = [HomeA, 4], [FacB] = [HomeB], [FacC] = [3] };
        var r = Run(s, Input(timer: 120, visitors: [Key], homes: homes));
        Assert.That(Kinds(r), Does.Contain(VisitChangeKind.JoinedHome));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void Census_UsesTheLimitOfTheInput()
    {
        var s = Linked();
        var r = Run(s, Input(timer: 120, visitors: [Key], maxRunning: 600));
        var count = 1;
        while (s.Edges.ContainsKey(Key) && count < 20)
        {
            r = Run(s, Input(timer: 120 + 60 * count, visitors: [Key], maxRunning: 600));
            count++;
        }

        Assert.That(count, Is.EqualTo(9));
        Assert.That(r.Changes.Select(c => c.Reason), Does.Contain(VisitLinkRules.ReasonTimeLimit));
        Assert.That(s.Dismissed.ContainsKey(Key), Is.True);
        var t = Linked();
        for (var i = 1; i <= 12; i++) Run(t, Input(timer: 60 + 60 * i, visitors: [Key]));
        Assert.That(t.Edges.ContainsKey(Key), Is.True);
    }

    [Test]
    public void Census_DefaultLimitIsTheConstant()
    {
        var i = new CensusInput(0, true, new int[0], new int[0], new Dictionary<VisitKey, int>(),
            new Dictionary<int, int[]>(), new List<VisitKey>(), new Dictionary<int, byte>());
        Assert.That(i.MaxRunningTicks, Is.EqualTo(VisitLinkRules.MaxRunningTicks));
    }

    [Test]
    public void Reassert_OnAHeldMap_ChangesNothing()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HostMap);
        var once = VisitLinkRules.Describe(s);
        VisitLinkRules.NoteServerPause(s, HostMap);
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo(once));
        Assert.That(s.HeldMaps, Is.EqualTo(new[] { HostMap }));
        Assert.That(s.Edges[Key].Suspended, Is.True);
    }

    [Test]
    public void HoldLiftedAndReheldBeforeACensus_IsStillHeld()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HostMap);
        VisitLinkRules.NoteResume(s, HostMap);
        VisitLinkRules.NoteServerPause(s, HostMap);
        var r = Run(s, Input(timer: 120, visitors: [Key]));
        Assert.That(s.Edges[Key].Suspended, Is.True);
        Assert.That(Kinds(r), Does.Not.Contain(VisitChangeKind.Resumed));
    }

    // Task 22: the shell logs VL3 for each key that SuspendedKeys lists after a speed command and did not list before.
    [Test]
    public void SuspendedKeys_ListsOnlySuspendedEdgesInKeyOrder()
    {
        var s = new VisitLinkState();
        var hostB = new VisitKey(HostMap, FacB);
        var otherHost = new VisitKey(11, FacA);
        var active = new VisitKey(12, FacC);
        s.Edges[otherHost] = new VisitEdge { HomeMapIds = [HomeA], Suspended = true };
        s.Edges[active] = new VisitEdge { HomeMapIds = [3] };
        s.Edges[hostB] = new VisitEdge { HomeMapIds = [HomeB], Suspended = true };

        Assert.That(VisitLinkRules.SuspendedKeys(s), Is.EqualTo(new[] { hostB, otherHost }));
        Assert.That(VisitLinkRules.SuspendedKeys(new VisitLinkState()), Is.Empty);

        // The hold pause of a home suspends the edge that ends on it, as host or as home.
        var held = Linked();
        Assert.That(VisitLinkRules.SuspendedKeys(held), Is.Empty);
        VisitLinkRules.NoteServerPause(held, HomeA);
        Assert.That(VisitLinkRules.SuspendedKeys(held), Is.EqualTo(new[] { Key }));
    }

    [Test]
    public void SuspendedKeys_AfterReassert_IsUnchanged()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HostMap);
        var once = VisitLinkRules.SuspendedKeys(s);
        Assert.That(once, Is.EqualTo(new[] { Key }));
        VisitLinkRules.NoteServerPause(s, HostMap);
        Assert.That(VisitLinkRules.SuspendedKeys(s), Is.EqualTo(once), "a reassert suspends nothing new");

        // The same through the handler's rule: a second source-less pause of the held map in a later Timer value.
        VisitLinkRules.ApplyMapSpeed(s, HostMap, 400, 0, fromServer: true);
        Assert.That(VisitLinkRules.SuspendedKeys(s), Is.EqualTo(once));
    }

    // The Task 12 value (35df5831) of the state with one request (key 10, timer 100, lowest 2), no flag and no speeds.
    // It was taken from Task 12's own Digest and from an FNV-1a written apart from the code, so a byte that the
    // new flags mix unconditionally changes it.
    private const int Task12DigestOfOneRequest = -733509484;

    [Test]
    public void Digest_MixesTheServerPauseFlagOnlyWhenSet()
    {
        var s = new VisitLinkState();
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2 };
        var sp = new Dictionary<int, byte>();
        var d0 = VisitLinkRules.Digest(s, sp);
        Assert.That(d0, Is.EqualTo(Task12DigestOfOneRequest));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, ServerPause = true };
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(d0));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, ServerPause = false };
        Assert.That(VisitLinkRules.Digest(s, sp), Is.EqualTo(d0));
    }

    // Ruling A132: the Voted flag and its union are mixed only when the flag is set, apart from the hold flag, so a
    // request without it keeps the Task 12 value.
    [Test]
    public void Digest_MixesTheVotedFlagOnlyWhenSet()
    {
        var s = new VisitLinkState();
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2 };
        var sp = new Dictionary<int, byte>();
        var d0 = VisitLinkRules.Digest(s, sp);
        Assert.That(d0, Is.EqualTo(Task12DigestOfOneRequest));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true };
        var dv = VisitLinkRules.Digest(s, sp);
        Assert.That(dv, Is.Not.EqualTo(d0));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, ServerPause = true };
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(dv));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = false };
        Assert.That(VisitLinkRules.Digest(s, sp), Is.EqualTo(d0));
        s.Requests[HostMap] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true, VoteUnion = 1 };
        Assert.That(VisitLinkRules.Digest(s, sp), Is.Not.EqualTo(dv));
    }
}
