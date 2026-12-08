using Multiplayer.Common.Multifaction;

namespace Tests;

// Item 4 part 2: the list of what keeps moving while the leaver is away, made from facts the client reads.
[TestFixture]
public class LeaveCheckTest
{
    private static LeaveFacts Facts(CaravanFact[]? c = null, PodsFact[]? p = null, AwayFact[]? a = null,
        SessionFact[]? s = null) => new(c ?? [], p ?? [], a ?? [], s ?? []);

    private const string AwayTail =
        " This map runs with whoever plays. Your colony's pause does not cover it unless you claimed it.";

    [Test] public void NothingMoving_IsNoItem() =>
        Assert.That(LeaveCheck.Items(LeaveFacts.None), Is.Empty);

    [Test] public void AMovingCaravan_NamesItsGoalAndFood() =>
        Assert.That(LeaveCheck.Items(Facts([new("Ann's caravan", "Ben's base", 4.46f)])).Single(),
            Is.EqualTo(new LeaveItem(LeaveItemKind.Caravan,
                "Ann's caravan travels to Ben's base with 4.5 days of food. If your server holds colonies that are away, it waits with your maps. If it does not, it keeps travelling and eating.")));

    [Test] public void AStandingCaravan_WithEnoughFood() =>
        Assert.That(LeaveCheck.Items(Facts([new("C1", null, 600f)])).Single().Text,
            Is.EqualTo("C1 stands on the world map with enough food. If your server holds colonies that are away, it waits with your maps. If it does not, it keeps eating."));

    // Review Focus 2: a caravan whose path could not be read is passed with a null destination.
    [Test] public void NullDestination_ReadsAsStanding() =>
        Assert.That(LeaveCheck.Items(Facts([new("C1", null, 2f)])).Single().Text, Does.StartWith("C1 stands"));

    [Test] public void ZeroFood_IsZeroDays() =>
        Assert.That(LeaveCheck.Items(Facts([new("C1", null, 0f)])).Single().Text,
            Is.EqualTo("C1 stands on the world map with 0.0 days of food. If your server holds colonies that are away, it waits with your maps. If it does not, it keeps eating."));

    [Test] public void PodsLine_WhenHeld_SaysTheyWait() =>
        Assert.That(LeaveCheck.PodsLine("Ben's base", held: true),
            Is.EqualTo("Transport pods fly to Ben's base. If your server holds colonies that are away, they wait with your maps. If it does not, they land while you are away."));

    [Test] public void PodsLine_WhenNotHeld_SaysTheyLandWhileYouAreAway() =>
        Assert.That(LeaveCheck.PodsLine("Ben's base", held: false),
            Is.EqualTo("Transport pods fly to Ben's base. They land while you are away."));

    // I1: while the held caravans hook is off, nothing waits, and the list must not say it does.
    [Test] public void WithTheHoldOff_ACaravanKeepsMoving_AndNothingPromisesAWait()
    {
        var moving = LeaveCheck.Items(Facts([new("C1", "Ben's base", 2f)]), heldCaravansOn: false).Single().Text;
        Assert.That(moving, Is.EqualTo("C1 travels to Ben's base with 2.0 days of food. It keeps travelling and eating while you are away."));
        var standing = LeaveCheck.Items(Facts([new("C1", null, 600f)]), heldCaravansOn: false).Single().Text;
        Assert.That(standing, Is.EqualTo("C1 stands on the world map with enough food. It keeps eating while you are away."));
        Assert.That(moving + standing, Does.Not.Contain("waits"));
    }

    [Test] public void WithTheHoldOff_PodsLand_EvenWhenTheSwitchIsOn() =>
        Assert.That(LeaveCheck.Items(Facts(p: [new("Ben's base")]), heldCaravansOn: false).Single().Text,
            Is.EqualTo("Transport pods fly to Ben's base. They land while you are away."));

    [Test] public void TheHoldOnIsTheDefault() =>
        Assert.That(LeaveCheck.Items(Facts([new("C1", null, 600f)])).Single().Text,
            Is.EqualTo(LeaveCheck.Items(Facts([new("C1", null, 600f)]), heldCaravansOn: true).Single().Text));

    [Test] public void TheItems_TakeThePodsLine_FromTheOneSwitch()
    {
        var text = System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/LeaveCheck.cs"));
        Assert.That(text, Does.Contain("PodsLine(p.Destination, HeldCaravanRule.HoldPodsInFlight && heldCaravansOn)"));
    }

    [Test] public void Pods_NameWhereTheyLand() =>
        Assert.That(LeaveCheck.Items(Facts(p: [new("Ben's base")])).Single(),
            Is.EqualTo(new LeaveItem(LeaveItemKind.Pods, "Transport pods fly to Ben's base. If your server holds colonies that are away, they wait with your maps. If it does not, they land while you are away.")));

    [Test]
    public void Away_OneAndThree()
    {
        var items = LeaveCheck.Items(Facts(a: [new("Ben's base", 1), new("Ambush", 3)]));
        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[] { LeaveItemKind.Away, LeaveItemKind.Away }));
        Assert.That(items[0].Text, Is.EqualTo("One of your people is on Ben's base." + AwayTail));
        Assert.That(items[1].Text, Is.EqualTo("3 of your people are on Ambush." + AwayTail));
    }

    [Test]
    public void Sessions_ListedTypesOnly()
    {
        var items = LeaveCheck.Items(Facts(s:
        [
            new("Multiplayer.Client.Persistent.GrowthMomentSession", "Ann's base"),
            new("Multiplayer.Client.Persistent.CaravanSplittingSession", "World"),
            new("Multiplayer.Client.Persistent.PauseLockSession", "World"),
            new("Some.Mod.UnknownSession", "World"),
        ]));
        Assert.That(items, Is.EqualTo(new[]
        {
            new LeaveItem(LeaveItemKind.Session, "Caravan splitting is open (World). It stays open while you are away.")
        }));
    }

    [TestCase("Multiplayer.Client.MpTradeSession", "Trade")]
    [TestCase("Multiplayer.Client.CaravanFormingSession", "Caravan forming")]
    [TestCase("Multiplayer.Client.Persistent.CaravanSplittingSession", "Caravan splitting")]
    [TestCase("Multiplayer.Client.Persistent.RitualSession", "Ritual")]
    [TestCase("Multiplayer.Client.Persistent.PsychicRitualSession", "Psychic ritual")]
    [TestCase("Multiplayer.Client.TransporterLoading", "Transporter loading")]
    [TestCase("Multiplayer.Client.Persistent.MapPortalSession", "Map portal")]
    [TestCase("Multiplayer.Client.Persistent.GravshipTravelSession", "Gravship flight")]
    public void Sessions_EveryListedType_UsesItsCancelLabel(string type, string label) =>
        Assert.That(LeaveCheck.Items(Facts(s: [new(type, "Ann's base")])).Single().Text,
            Is.EqualTo(label + " is open (Ann's base). It stays open while you are away."));

    [Test]
    public void Items_InKindOrder()
    {
        var items = LeaveCheck.Items(Facts(
            c: [new("C1", null, 1f)],
            p: [new("Ben's base")],
            a: [new("Ambush", 2)],
            s: [new("Multiplayer.Client.MpTradeSession", "World")]));
        Assert.That(items.Select(i => i.Kind), Is.EqualTo(new[]
            { LeaveItemKind.Caravan, LeaveItemKind.Pods, LeaveItemKind.Away, LeaveItemKind.Session }));
    }

    [Test]
    public void Items_KeepTheInputOrderWithinAKind()
    {
        var items = LeaveCheck.Items(Facts(c: [new("C2", null, 1f), new("C1", null, 1f)]));
        Assert.That(items.Select(i => i.Text.Substring(0, 2)), Is.EqualTo(new[] { "C2", "C1" }));
    }

    [Test]
    public void KindNames()
    {
        Assert.That(LeaveCheck.KindName(LeaveItemKind.Caravan), Is.EqualTo("caravan"));
        Assert.That(LeaveCheck.KindName(LeaveItemKind.Pods), Is.EqualTo("pods"));
        Assert.That(LeaveCheck.KindName(LeaveItemKind.Away), Is.EqualTo("away"));
        Assert.That(LeaveCheck.KindName(LeaveItemKind.Session), Is.EqualTo("session"));
    }

    [TestCase(LeaveEntry.Menu, true, false, true)]
    [TestCase(LeaveEntry.CloseRequest, true, false, true)]
    [TestCase(LeaveEntry.Menu, false, false, false)]   // a hosted game
    [TestCase(LeaveEntry.Menu, true, true, false)]     // the desync window's quit
    public void Shows_ByEntryStandaloneAndDesync(LeaveEntry entry, bool standalone, bool desynced, bool expected) =>
        Assert.That(LeaveCheck.Shows(entry, LeaveCheck.ShownOn, standalone, desynced), Is.EqualTo(expected));

    [Test] public void Shows_MenuOnly_KeepsTheCloseRequestOut() =>
        Assert.That(LeaveCheck.Shows(LeaveEntry.CloseRequest, LeaveEntry.Menu, true, false), Is.False);

    // The step 0 switch. The lead changes this line together with LeaveCheck.ShownOn.
    [Test] public void ShownOn_IsTheStepZeroSwitch() =>
        Assert.That(LeaveCheck.ShownOn, Is.EqualTo(LeaveEntry.Menu | LeaveEntry.CloseRequest));
}
