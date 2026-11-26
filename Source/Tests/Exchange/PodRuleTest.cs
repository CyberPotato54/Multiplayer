namespace Tests.Exchange;

[TestFixture]
public class PodRuleTest
{
    private const string Type = "Multiplayer.Client.ThingSpawnSetForbidden";

    private static IReadOnlyList<IlUse> Uses() =>
        IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [Type]);

    private static bool Has(IReadOnlyList<IlUse> uses, IlUseKind kind, string member) =>
        uses.Any(u => u.Kind == kind && u.Member == member);

    [Test]
    public void PodRule_NoLongerTestsTheDropPodDef()
    {
        Assert.That(Has(Uses(), IlUseKind.Load, "RimWorld.ThingDefOf::ActiveDropPod"), Is.False);
    }

    [Test]
    public void PodRule_AllowsForTheMapsOwner()
    {
        var uses = Uses();

        Assert.That(Has(uses, IlUseKind.Call, "Verse.Map::get_ParentFaction"), Is.True);
        Assert.That(Has(uses, IlUseKind.Call, "Multiplayer.Client.Exchange.ExchangeFactions::IsReal"), Is.True);
        Assert.That(Has(uses, IlUseKind.Load, "Multiplayer.Client.MultiplayerMapComp::customFactionData"), Is.True);
    }

    [Test]
    public void PodRule_KeepsTheGeneralBranch()
    {
        Assert.That(Has(Uses(), IlUseKind.Call, "Multiplayer.Client.MultiplayerMapComp::GetCurrentCustomFactionData"),
            Is.True);
    }

    [Test]
    public void PodRule_ReadsTheRawFlag()
    {
        var loads = Uses().Count(u => u.Kind == IlUseKind.Load && u.Member == "RimWorld.CompForbiddable::forbiddenInt");

        Assert.That(loads, Is.EqualTo(2));
    }
}
