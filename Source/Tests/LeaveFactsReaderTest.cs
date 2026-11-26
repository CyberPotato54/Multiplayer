using Tests.Exchange;

namespace Tests;

// Item 4 part 2: the client adapter that reads the leave list's facts. It reads in the interface only, so its calls are
// pinned in the built client: no Rand, no messages, no letters, no tick-keyed cache, no command and no stored game field.
[TestFixture]
public class LeaveFactsReaderTest
{
    private const string Type = "Multiplayer.Client.LeaveFactsReader";

    private static readonly IReadOnlyList<string> Denied =
    [
        "Verse.Rand::*", "UnityEngine.Random::*", "Verse.Messages::*", "Verse.LetterStack::*", "Verse.Find::get_LetterStack",
        "RimWorld.Planet.Caravan::get_DaysWorthOfFood", "Verse.MapPawns::FreeHumanlikesSpawnedOfFaction",
        "Multiplayer.Client.Extensions::SendCommand", "Multiplayer.Client.Sync::*", "Multiplayer.Client.SyncUtil::*",
        "Multiplayer.Common.ConnectionBase::*"
    ];

    private static IReadOnlyList<IlUse> Uses() => IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [Type]);

    [Test] public void Reader_CallsNothingDenied() =>
        Assert.That(StockCallTable.Denials(Uses(), Denied), Is.Empty);

    [Test] public void Reader_UsesTheStaticFoodCalculatorAndTheSpawnedList()
    {
        var calls = Uses().Where(u => u.Kind == IlUseKind.Call).Select(u => u.Member).ToList();
        Assert.That(calls, Does.Contain("RimWorld.Planet.DaysWorthOfFoodCalculator::ApproxDaysWorthOfFood"));
        Assert.That(calls, Does.Contain("Verse.MapPawns::SpawnedPawnsInFaction"));
    }

    [Test] public void Reader_StoresNoGameField() =>
        Assert.That(StockCallTable.ForeignStores(Uses(), [Type]), Is.Empty);
}
