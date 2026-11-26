using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class HandlerListHashTest
{
    private static readonly HandlerEntry Cancel = new(0, "Method", "Multiplayer.Client.TradingWindow",
        "CancelTradeSession", ["Multiplayer.Client.MpTradeSession"]);
    private static readonly HandlerEntry Dismissed = new(1, "Field", "RimWorld.Quest", "dismissed", []);
    private static readonly SyncSimpleEntry RecordA = new("Tests.RecordA", ["a", "b"]);
    private static readonly SyncSimpleEntry RecordB = new("Tests.RecordB", ["c"]);

    // FNV-1a 32 over the byte stream of Step 3, computed once outside the code under test.
    [Test]
    public void KnownLists_GiveKnownValues()
    {
        Assert.That(HandlerListHash.Compute([], []), Is.EqualTo((0, 403471112)));
        Assert.That(HandlerListHash.Compute([Cancel], []), Is.EqualTo((1, -1523365317)));
        Assert.That(HandlerListHash.Compute([Cancel, Dismissed], []), Is.EqualTo((2, -1982468297)));
        Assert.That(HandlerListHash.Compute([Cancel, Dismissed], [RecordA, RecordB]), Is.EqualTo((2, -1608282718)));
    }

    // Ordinal order puts "Tests.B" (0x42) before "Tests.a" (0x61). A culture sort puts "Tests.a" first and gives
    // 1014666478, so this value tells the two apart. Computed outside the code under test, like the values above.
    [Test]
    public void SyncSimpleSort_IsOrdinal() =>
        Assert.That(HandlerListHash.Compute([], [new("Tests.a", ["x"]), new("Tests.B", ["y"])]),
            Is.EqualTo((0, 1069919110)));

    [Test]
    public void SyncSimpleOrder_DoesNotMatter() =>
        Assert.That(HandlerListHash.Compute([Cancel, Dismissed], [RecordB, RecordA]),
            Is.EqualTo(HandlerListHash.Compute([Cancel, Dismissed], [RecordA, RecordB])));

    [Test]
    public void EveryChange_ChangesTheResult()
    {
        var baseline = HandlerListHash.Compute([Cancel, Dismissed], [RecordA]);
        var changed = new[]
        {
            HandlerListHash.Compute([Cancel], [RecordA]),
            HandlerListHash.Compute([Cancel, Dismissed, Dismissed with { Position = 2 }], [RecordA]),
            HandlerListHash.Compute([Cancel with { Member = "CancelTrade" }, Dismissed], [RecordA]),
            HandlerListHash.Compute([Dismissed with { Position = 0 }, Cancel with { Position = 1 }], [RecordA]),
            HandlerListHash.Compute([Cancel with { ArgumentTypes = ["Multiplayer.API.Session"] }, Dismissed], [RecordA]),
            HandlerListHash.Compute([Cancel with { Kind = "Delegate" }, Dismissed], [RecordA]),
            HandlerListHash.Compute([Cancel, Dismissed], [RecordA with { FieldNames = ["a", "b", "c"] }]),
        };
        foreach (var result in changed)
            Assert.That(result, Is.Not.EqualTo(baseline));
    }
}
