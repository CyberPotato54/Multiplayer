using Multiplayer.Common.Multifaction;

namespace Tests;

// The census input is assembled from plain observations (Task 19), so the rules that decide which map is a host, who
// is a visitor and which pair is hostile run here in every order, without a game type.
[TestFixture]
public class VisitLinkObservationsTest
{
    // Real factions 4, 5 and 6; 9 is the spectator, which is not real.
    private const int FacA = 4, FacB = 5, FacC = 6, Spectator = 9;
    private static readonly int[] Real = [FacA, FacB, FacC];

    private static readonly Func<int, int, bool> Peace = (_, _) => false;
    private static readonly IReadOnlyDictionary<int, byte> NoSpeeds = new Dictionary<int, byte>();

    private static MapObservation Home(int map, int faction, params int[] pawns) => new(map, faction, true, pawns);

    private static CensusInput Build(IEnumerable<MapObservation> maps, IEnumerable<VisitKey>? edgeKeys = null,
        Func<int, int, bool>? isHostile = null, IEnumerable<int>? real = null) =>
        VisitLinkObservations.Build(100, true, maps, real ?? Real, edgeKeys ?? Array.Empty<VisitKey>(),
            isHostile ?? Peace, NoSpeeds, VisitLinkRules.MaxRunningTicks);

    // Every collection in the order it enumerates, so a list that Build did not sort renders differently.
    private static string Render(CensusInput i) =>
        $"t={i.Timer};on={i.Enabled};max={i.MaxRunningTicks};m={string.Join(",", i.LiveMapIds)};" +
        $"f={string.Join(",", i.LiveFactionIds)};" +
        $"v={string.Join(",", i.Visitors.Select(p => $"{p.Key.HostMapId}/{p.Key.VisitorFactionId}/{p.Value}"))};" +
        $"h={string.Join(",", i.HomeMaps.Select(p => $"{p.Key}:{string.Join(".", p.Value)}"))};" +
        $"x={string.Join(",", i.HostilePairs.Select(k => $"{k.HostMapId}/{k.VisitorFactionId}"))}";

    [Test]
    public void HomeMaps_ListEveryHomeMapOfEachRealFaction()
    {
        var input = Build([Home(11, FacA), Home(20, FacB), Home(10, FacA)]);
        Assert.That(input.HomeMaps.Keys, Is.EqualTo(new[] { FacA, FacB }));
        Assert.That(input.HomeMaps[FacA], Is.EqualTo(new[] { 10, 11 }));
        Assert.That(input.HomeMaps[FacB], Is.EqualTo(new[] { 20 }));
    }

    [Test]
    public void NonHomeMap_IsNotAHostAndHasNoVisitors()
    {
        var input = Build([Home(10, FacA), new MapObservation(40, FacA, false, [FacB, FacB])]);
        Assert.That(input.Visitors, Is.Empty);
        Assert.That(input.HomeMaps[FacA], Is.EqualTo(new[] { 10 }));
        Assert.That(input.LiveMapIds, Is.EqualTo(new[] { 10, 40 }), "the map is still live");
    }

    [Test]
    public void MapOfTheSpectator_IsNotAHost()
    {
        var input = Build([Home(10, FacA), Home(90, Spectator, FacA, FacB)]);
        Assert.That(input.Visitors, Is.Empty);
        Assert.That(input.HomeMaps.ContainsKey(Spectator), Is.False);
        Assert.That(input.LiveFactionIds, Does.Not.Contain(Spectator));
    }

    [Test]
    public void MapWithoutAParent_IsNotAHost()
    {
        var input = Build([new MapObservation(50, null, true, [FacA, FacB])]);
        Assert.That(input.Visitors, Is.Empty);
        Assert.That(input.HomeMaps, Is.Empty);
        Assert.That(input.LiveMapIds, Is.EqualTo(new[] { 50 }));
    }

    [Test]
    public void Visitors_CountPawnsOfOtherRealFactions()
    {
        var input = Build([Home(10, FacA, FacB, FacA, FacB, FacB)]);
        Assert.That(input.Visitors.Keys, Is.EqualTo(new[] { new VisitKey(10, FacB) }));
        Assert.That(input.Visitors[new VisitKey(10, FacB)], Is.EqualTo(3));
    }

    [Test]
    public void OwnFactionPawns_AreNotVisitors() =>
        Assert.That(Build([Home(10, FacA, FacA, FacA)]).Visitors, Is.Empty);

    [Test]
    public void PawnsOfAFactionThatIsNotReal_AreNotVisitors() =>
        Assert.That(Build([Home(10, FacA, Spectator, Spectator)]).Visitors, Is.Empty);

    [Test]
    public void TwoVisitorFactionsOnOneHost_GiveTwoKeys()
    {
        var input = Build([Home(10, FacA, FacC, FacB, FacC)]);
        Assert.That(input.Visitors.Keys, Is.EqualTo(new[] { new VisitKey(10, FacB), new VisitKey(10, FacC) }));
        Assert.That(input.Visitors[new VisitKey(10, FacB)], Is.EqualTo(1));
        Assert.That(input.Visitors[new VisitKey(10, FacC)], Is.EqualTo(2));
    }

    [Test]
    public void HostilePair_IsFlaggedForVisitors()
    {
        // Hostility is asked as (the host map's parent, the visitor faction), and only 4 against 5 is hostile.
        var input = Build([Home(10, FacA, FacB, FacC), Home(20, FacB)],
            isHostile: (host, visitor) => host == FacA && visitor == FacB);
        Assert.That(input.HostilePairs, Is.EqualTo(new[] { new VisitKey(10, FacB) }));
    }

    [Test]
    public void HostilePair_IsFlaggedForAnEdgeWithNoVisitors()
    {
        var input = Build([Home(10, FacA), Home(20, FacB)], edgeKeys: [new VisitKey(20, FacA)],
            isHostile: (host, visitor) => host == FacB && visitor == FacA);
        Assert.That(input.Visitors, Is.Empty);
        Assert.That(input.HostilePairs, Is.EqualTo(new[] { new VisitKey(20, FacA) }));
    }

    [Test]
    public void HostilePair_ForAMapThatIsGone_IsNotFlagged()
    {
        CensusInput? input = null;
        Assert.DoesNotThrow(() => input = Build([Home(10, FacA)], edgeKeys: [new VisitKey(77, FacB)],
            isHostile: (_, _) => true));
        Assert.That(input!.HostilePairs, Is.Empty);
    }

    // A map whose parent is gone, or whose parent is the visitor faction itself, has no relation to ask about. The game
    // logs an error when a faction is asked about itself.
    [Test]
    public void HostilePair_IsNeverAskedWithoutAParentOrOfAFactionWithItself()
    {
        var asked = new List<(int, int)>();
        var input = Build([Home(10, FacA), new MapObservation(30, null, false, [])],
            edgeKeys: [new VisitKey(10, FacA), new VisitKey(30, FacB)],
            isHostile: (a, b) =>
            {
                asked.Add((a, b));
                return true;
            });
        Assert.That(asked, Is.Empty);
        Assert.That(input.HostilePairs, Is.Empty);
    }

    [Test]
    public void HostilePair_IsAskedOncePerKey()
    {
        var asked = new List<(int, int)>();
        Build([Home(10, FacA, FacB), Home(20, FacB)], edgeKeys: [new VisitKey(10, FacB)],
            isHostile: (a, b) =>
            {
                asked.Add((a, b));
                return false;
            });
        Assert.That(asked, Is.EqualTo(new[] { (FacA, FacB) }));
    }

    [Test]
    public void LiveIds_AreSorted()
    {
        var input = Build([Home(9, FacA), Home(2, FacB), Home(5, FacC)], real: [FacC, FacA, FacB]);
        Assert.That(input.LiveMapIds, Is.EqualTo(new[] { 2, 5, 9 }));
        Assert.That(input.LiveFactionIds, Is.EqualTo(new[] { FacA, FacB, FacC }));
    }

    [Test]
    public void SameObservations_InAnyOrder_GiveEqualInputAndHash()
    {
        var maps = new[]
        {
            Home(10, FacA, FacB, FacB, FacC, FacA, Spectator), Home(11, FacA), Home(20, FacB, FacA),
            Home(30, FacC), new MapObservation(40, FacA, false, [FacB]), Home(90, Spectator, FacA),
        };
        var edges = new[] { new VisitKey(20, FacA), new VisitKey(30, FacB), new VisitKey(10, FacB) };
        Func<int, int, bool> hostile = (a, b) => (a, b) is (FacC, FacB) or (FacA, FacC);

        CensusInput Shuffled(Func<IEnumerable<MapObservation>, IEnumerable<MapObservation>> mapOrder,
            Func<int[], IEnumerable<int>> pawnOrder, IEnumerable<int> real, IEnumerable<VisitKey> edgeKeys) =>
            Build(mapOrder(maps).Select(m => m with { PawnFactionIds = pawnOrder(m.PawnFactionIds.ToArray()).ToList() }),
                edgeKeys, hostile, real);

        var inputs = new[]
        {
            Shuffled(m => m, p => p, [FacA, FacB, FacC], edges),
            Shuffled(Enumerable.Reverse, Enumerable.Reverse, [FacC, FacB, FacA], Enumerable.Reverse(edges)),
            Shuffled(m => m.OrderBy(o => o.MapId % 3).ThenByDescending(o => o.MapId), p => p.OrderBy(f => f),
                [FacB, FacC, FacA], [edges[1], edges[2], edges[0]]),
            Shuffled(m => m.OrderByDescending(o => o.PawnFactionIds.Count), p => p.OrderByDescending(f => f),
                [FacB, FacA, FacC], [edges[2], edges[0], edges[1]]),
        };

        var first = Render(inputs[0]);
        Assert.That(first, Is.EqualTo("t=100;on=True;max=72000;m=10,11,20,30,40,90;f=4,5,6;v=10/5/2,10/6/1,20/4/1;" +
                                      "h=4:10.11,5:20,6:30;x=10/6,30/5"));
        foreach (var input in inputs)
        {
            Assert.That(Render(input), Is.EqualTo(first));
            Assert.That(VisitLinkObservations.InputHash(input), Is.EqualTo(VisitLinkObservations.InputHash(inputs[0])));
        }
    }

    [Test]
    public void ParametersArePassedThrough()
    {
        var speeds = new Dictionary<int, byte> { [10] = 2, [20] = 0 };
        var input = VisitLinkObservations.Build(4321, false, [Home(10, FacA)], Real, [], Peace, speeds, 600);
        Assert.That(input.Timer, Is.EqualTo(4321));
        Assert.That(input.Enabled, Is.False);
        Assert.That(input.MaxRunningTicks, Is.EqualTo(600));
        Assert.That(input.Speeds, Is.SameAs(speeds));
    }

    // The census reads what Build makes: the visitors' faction gets an edge on the host map with its home maps.
    [Test]
    public void Build_ThenCensus_StartsTheEdgeWithTheVisitorsHomes()
    {
        var state = new VisitLinkState();
        var input = Build([Home(10, FacA, FacB), Home(21, FacB), Home(20, FacB)]);
        var result = VisitLinkRules.Census(state, input);
        Assert.That(result.Changes.Select(c => (c.Kind, c.Key)),
            Is.EqualTo(new[] { (VisitChangeKind.Started, new VisitKey(10, FacB)) }));
        Assert.That(state.Edges[new VisitKey(10, FacB)].HomeMapIds, Is.EqualTo(new[] { 20, 21 }));
    }

    [Test]
    public void InputHash_ChangesWithEveryFieldButTheSpeeds()
    {
        static CensusInput Sample(int timer = 100, bool enabled = true, int max = 72000, int[]? maps = null,
            int[]? factions = null, Dictionary<VisitKey, int>? visitors = null, Dictionary<int, int[]>? homes = null,
            List<VisitKey>? hostile = null, Dictionary<int, byte>? speeds = null) =>
            new(timer, enabled, maps ?? new[] { 10, 20 }, factions ?? new[] { FacA, FacB },
                visitors ?? new Dictionary<VisitKey, int> { [new VisitKey(10, FacB)] = 2 },
                homes ?? new Dictionary<int, int[]> { [FacA] = [10], [FacB] = [20] },
                hostile ?? new List<VisitKey> { new(10, FacB) }, speeds ?? new Dictionary<int, byte> { [10] = 1 },
                max);

        var baseHash = VisitLinkObservations.InputHash(Sample());
        Assert.That(VisitLinkObservations.InputHash(Sample(speeds: new Dictionary<int, byte> { [10] = 3, [20] = 0 })),
            Is.EqualTo(baseHash), "speeds are not part of the input hash");

        var variants = new[]
        {
            Sample(timer: 160), Sample(enabled: false), Sample(max: 600), Sample(maps: [10, 21]),
            Sample(factions: [FacA, FacC]),
            Sample(visitors: new Dictionary<VisitKey, int> { [new VisitKey(10, FacB)] = 3 }),
            Sample(visitors: new Dictionary<VisitKey, int> { [new VisitKey(10, FacC)] = 2 }),
            Sample(homes: new Dictionary<int, int[]> { [FacA] = [10], [FacB] = [20, 21] }),
            Sample(homes: new Dictionary<int, int[]> { [FacA] = [10], [FacC] = [20] }),
            Sample(hostile: []), Sample(hostile: [new VisitKey(20, FacA)]),
        };
        var seen = new HashSet<int> { baseHash };
        foreach (var v in variants)
            Assert.That(seen.Add(VisitLinkObservations.InputHash(v)), Is.True, Render(v));
    }

    // The hash sorts what it reads, so an input built by hand in another order hashes as the sorted one.
    [Test]
    public void InputHash_SortsItsInput()
    {
        var sorted = new CensusInput(100, true, [10, 20, 30], [FacA, FacB],
            new SortedDictionary<VisitKey, int> { [new VisitKey(10, FacB)] = 1, [new VisitKey(30, FacA)] = 2 },
            new SortedDictionary<int, int[]> { [FacA] = [10, 20], [FacB] = [30] },
            new SortedSet<VisitKey> { new(10, FacB), new(30, FacA) }, NoSpeeds);
        var unsorted = new CensusInput(100, true, [30, 10, 20], [FacB, FacA],
            new Dictionary<VisitKey, int> { [new VisitKey(30, FacA)] = 2, [new VisitKey(10, FacB)] = 1 },
            new Dictionary<int, int[]> { [FacB] = [30], [FacA] = [20, 10] },
            new List<VisitKey> { new(30, FacA), new(10, FacB) }, NoSpeeds);
        Assert.That(VisitLinkObservations.InputHash(unsorted), Is.EqualTo(VisitLinkObservations.InputHash(sorted)));
    }
}
