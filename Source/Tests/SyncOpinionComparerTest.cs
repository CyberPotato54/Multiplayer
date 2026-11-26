using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class SyncOpinionComparerTest
{
    private static readonly SyncOpinion A = SyncOpinions.Opinion(30);

    [Test]
    public void Identical_AgreesEvenAfterTheWire() =>
        Assert.That(SyncOpinionComparer.FindMismatch(A,
            new ClientSyncInfoPacket { rawSyncOpinion = SyncOpinions.Raw(A) }.SyncOpinion), Is.Null);

    [Test]
    public void RoundMode() => Assert.That(SyncOpinionComparer.FindMismatch(A, A with { roundMode = RoundModeEnum.Upward }),
        Is.EqualTo("FP round mode doesn't match: ToNearest != Upward"));

    [Test]
    public void MapIds() => Assert.That(SyncOpinionComparer.FindMismatch(A,
            A with { mapRandomStates = [new MapRandomState { mapId = 1, randomStates = [7] }] }),
        Is.EqualTo("Map instances don't match"));

    [Test]
    public void MapState() => Assert.That(SyncOpinionComparer.FindMismatch(A,
            A with { mapRandomStates = [new MapRandomState { mapId = 0, randomStates = [8] }] }),
        Is.EqualTo("Wrong random state on map 0"));

    [Test]
    public void World() => Assert.That(SyncOpinionComparer.FindMismatch(A, SyncOpinions.Opinion(30, world: 2)),
        Is.EqualTo("Wrong random state for the world"));

    [Test]
    public void Commands() => Assert.That(SyncOpinionComparer.FindMismatch(A, A with { commandRandomStates = [6] }),
        Is.EqualTo("Random state from commands doesn't match"));

    [Test]
    public void Traces() => Assert.That(SyncOpinionComparer.FindMismatch(A, A with { traceHashes = [11, 13] }),
        Is.EqualTo("Trace hashes don't match"));

    [Test]
    public void Traces_IgnoredWhenEitherSimulating() => Assert.That(SyncOpinionComparer.FindMismatch(A,
        A with { traceHashes = [11, 13], simulating = true }), Is.Null);

    [Test]
    public void Traces_IgnoredWhenEitherHasNone() =>
        Assert.That(SyncOpinionComparer.FindMismatch(A, A with { traceHashes = [] }), Is.Null);

    [Test]
    public void FirstDifferenceWins() => Assert.That(SyncOpinionComparer.FindMismatch(A,
            SyncOpinions.Opinion(30, world: 2) with { commandRandomStates = [6] }),
        Is.EqualTo("Wrong random state for the world"));

    // Malformed opinions (missing lists, as in a default struct or a half-filled one) are compared without throwing.
    [Test]
    public void MalformedOpinions_DoNotThrow()
    {
        var empty = default(SyncOpinion);
        var nullMapStates = A with { mapRandomStates = [new MapRandomState { mapId = 0, randomStates = null! }] };

        Assert.That(SyncOpinionComparer.FindMismatch(empty, empty), Is.Null);
        Assert.That(SyncOpinionComparer.FindMismatch(A, empty), Is.EqualTo("Map instances don't match"));
        Assert.That(SyncOpinionComparer.FindMismatch(empty, A), Is.EqualTo("Map instances don't match"));
        Assert.That(SyncOpinionComparer.FindMismatch(A, nullMapStates), Is.EqualTo("Wrong random state on map 0"));
        Assert.That(SyncOpinionComparer.FindMismatch(A with { traceHashes = null! }, A), Is.Null);
        Assert.That(SyncOpinionComparer.FindMismatch(A with { worldRandomStates = null! }, A),
            Is.EqualTo("Wrong random state for the world"));
    }
}
