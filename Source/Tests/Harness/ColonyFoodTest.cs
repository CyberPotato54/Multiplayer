using System.Linq;
using System.Text;
using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The food of the economy seeds' colonies and caravan (ledger ruling A93 c, deviation 27): the budget arithmetic, the
/// caravan's fit, the pod check, the save readers and the argument forms of the new create-faction and unforbid steps.
[TestFixture]
public class ColonyFoodTest
{
    // The budget.

    [Test]
    public void TheConstants_AreTheGamesNumbers()
    {
        ColonyFood.NutritionPerColonistPerDay.Should().Be(1.6);
        ColonyFood.TicksPerDay.Should().Be(60000);
        ColonyFood.MealNutrition.Should().Be(0.9);
        ColonyFood.MealMass.Should().Be(0.3);
        ColonyFood.StackSize.Should().Be(10);
        ColonyFood.PemmicanNutrition.Should().Be(0.05);
        ColonyFood.MassPerPawn.Should().Be(35);
        ColonyFood.MealDefName.Should().Be("MealSurvivalPack");
        ColonyFood.KitDefs.Should().Equal("MealSurvivalPack", "MedicineIndustrial");
    }

    [Test]
    public void ThreeColonistsOverAMillionTicks_Need80Nutrition_Which_Is89Meals()
    {
        ColonyFood.NutritionNeeded(3, 1_000_000).Should().BeApproximately(80.0, 1e-6);
        ColonyFood.MealsFor(3, 1_000_000, 0).Should().Be(89);
    }

    [Test]
    public void CarriedNutrition_LowersTheMeals_AndNeverBelowZero()
    {
        ColonyFood.MealsFor(3, 1_000_000, 9.0).Should().Be(79);
        ColonyFood.MealsFor(3, 1_000_000, 500).Should().Be(0);
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(10, 1)]
    [TestCase(11, 2)]
    [TestCase(40, 4)]
    public void Stacks_RoundUpToWholeStacksOfTen(int meals, int stacks)
    {
        ColonyFood.Stacks(meals).Should().Be(stacks);
    }

    [Test]
    public void AKitOf57Meals_NeedsATopUpOf40_FourStacksOfTen()
    {
        var needed = ColonyFood.MealsFor(3, 1_000_000, 0);

        ColonyFood.TopUpMeals(needed, 57).Should().Be(40);
        ColonyFood.Stacks(ColonyFood.TopUpMeals(needed, 57)).Should().Be(4);
        ColonyFood.TopUpMeals(needed, 89).Should().Be(0);
        ColonyFood.TopUpMeals(needed, 200).Should().Be(0);
    }

    // The caravan.

    // The measured case of the rig run 20261117-115108: two pawns of 35 kg and 28 kg capacity, 46.5 kg carried with the
    // worn gear, Pemmican 20 each (2.0 nutrition) and 1.6 of the pawns' own food level.
    private static CaravanMealPlan Measured() => ColonyFood.CaravanMeals(2, 1_000_000, 2.0 + 1.6, 46.5, 63.0);

    [Test]
    public void TheMeasuredCaravan_GetsFiveStacks_FiftyMeals_AndNoRefusal()
    {
        var plan = Measured();

        plan.Refusal.Should().BeNull();
        plan.Meals.Should().Be(50);
        plan.PawnStacks.Select(p => p.Sum()).Should().Equal(30, 20);
        plan.PawnStacks[0].Should().Equal(10, 10, 10);
        plan.PawnStacks[1].Should().Equal(10, 10);
    }

    [Test]
    public void TheMeasuredCaravan_KeepsOneKilogramToSpare()
    {
        var plan = Measured();

        (46.5 + plan.Meals * ColonyFood.MealMass).Should().BeApproximately(61.5, 1e-9);
        (63.0 - 46.5 - plan.Meals * ColonyFood.MealMass).Should().BeGreaterThanOrEqualTo(ColonyFood.CaravanSpareMass);
    }

    [TestCase(63.0, 46.5, 5)]
    [TestCase(62.5, 46.5, 5)]
    [TestCase(62.49, 46.5, 4)]
    [TestCase(65.5, 46.5, 6)]
    [TestCase(65.49, 46.5, 5)]
    public void TheStacksThatFit_LeaveAKilogramBelowTheCapacity(double capacity, double carried, int stacks)
    {
        var plan = ColonyFood.CaravanMeals(2, 1_000_000, 0.0, carried, capacity);

        plan.Meals.Should().Be(stacks * ColonyFood.StackSize);
        plan.Refusal.Should().BeNull();
    }

    [Test]
    public void ARoomyCaravan_TakesOnlyTheMealsTheBudgetNeeds()
    {
        // 3.6 carried: 49.73 missing, 56 meals, 6 stacks; the 70 kg would hold 8.
        var plan = ColonyFood.CaravanMeals(2, 1_000_000, 3.6, 43.3, 70);

        plan.Refusal.Should().BeNull();
        plan.Meals.Should().Be(60);
        plan.PawnStacks.Select(p => p.Sum()).Should().Equal(30, 30);
    }

    [Test]
    public void ACaravanWhoseFoodLastsUnder600000Ticks_GetsTheRefusalText()
    {
        // Room for 3 stacks: 30 meals and 3.6 carried feed two pawns for 573,750 ticks.
        var plan = ColonyFood.CaravanMeals(2, 1_000_000, 3.6, 43.3, 55);

        plan.Refusal.Should().NotBeNull().And.Contain("cannot carry the meals").And.Contain("600000")
            .And.Contain("573750").And.Contain("caravan");
        plan.Meals.Should().Be(0);
        plan.PawnStacks.Should().BeEmpty();
    }

    [Test]
    public void TheFloor_IsAcceptedAt600000Ticks_AndRefusedBelow()
    {
        // Two pawns eat 3.2 a day, so 600,000 ticks is 32 nutrition: room for 3 stacks (27 nutrition) and 5.0 carried
        // is 32.0 exactly.
        ColonyFood.CaravanMinTicks.Should().Be(600_000);
        var fits = ColonyFood.CaravanMeals(2, 1_000_000, 5.0, 10.0, 10.0 + 3 * 3.0 + 1.0);
        var short1 = ColonyFood.CaravanMeals(2, 1_000_000, 4.9, 10.0, 10.0 + 3 * 3.0 + 1.0);

        fits.Meals.Should().Be(30);
        fits.Refusal.Should().BeNull();
        short1.Refusal.Should().NotBeNull();
    }

    [Test]
    public void ACaravanWithNoRoomAtAll_IsRefused_WhenItsCarriedFoodIsNotEnough()
    {
        var plan = ColonyFood.CaravanMeals(2, 1_000_000, 3.6, 62.0, 63.0);

        plan.Refusal.Should().NotBeNull();
        plan.PawnStacks.Should().BeEmpty();
    }

    [Test]
    public void ACaravanThatNeedsNoMeals_GetsNone_AndNeverRefuses()
    {
        var plan = ColonyFood.CaravanMeals(2, 1000, 3.6, 69.9, 70);

        plan.Refusal.Should().BeNull();
        plan.Meals.Should().Be(0);
        plan.PawnStacks.Should().BeEmpty();
    }

    [Test]
    public void ACaravanWhoseCarriedFoodAloneLastsTheFloor_NeedsNoRoomForMeals()
    {
        // 40 nutrition carried feeds two pawns for 750,000 ticks: no refusal with no room, and no meals added.
        var plan = ColonyFood.CaravanMeals(2, 1_000_000, 40.0, 62.9, 63.0);

        plan.Refusal.Should().BeNull();
        plan.Meals.Should().Be(0);
    }

    [TestCase(null, "has no caravanPawns fact")]
    [TestCase("1", "holds 1 pawn")]
    [TestCase("0", "holds 0 pawn")]
    public void ACaravanOfFewerThanTwoPawns_IsRefused_AndNamesTheCaravan(string? pawns, string said)
    {
        var text = ColonyFood.CaravanRefusal("two-colony-trade", pawns, "13");

        text.Should().NotBeNull().And.Contain("caravan 13").And.Contain("two-colony-trade").And.Contain(said);
    }

    [TestCase("2")]
    [TestCase("3")]
    public void ACaravanOfTwoPawnsOrMore_IsNotRefused(string pawns)
    {
        ColonyFood.CaravanRefusal("two-colony-trade", pawns, "13").Should().BeNull();
    }

    // The pods.

    [TestCase(0, 0, 4, true)]
    [TestCase(1, 0, 4, false)]
    [TestCase(0, 1, 4, false)]
    [TestCase(0, 0, 0, false)]
    [TestCase(2, 3, 0, false)]
    public void PodsSettled_NeedsNoFallingPod_NoUnopenedPod_AndKitStacks(int falling, int unopened, int stacks,
        bool want)
    {
        ColonyFood.PodsSettled(falling, unopened, stacks).Should().Be(want);
    }

    // The save readers, on the shape of a saved map.

    private static string Pawn(string id, string faction, string? state = null, bool malnourished = false,
        string def = "Human")
    {
        var health = "<healthTracker>" + (state == null ? "" : $"<healthState>{state}</healthState>") +
                     "<hediffSet><hediffs>" + "<li Class=\"Hediff_Injury\"><def>Bite</def></li>" +
                     (malnourished
                         ? "<li Class=\"Hediff_Malnutrition\"><def>Malnutrition</def><severity>0.2</severity></li>"
                         : "") +
                     "</hediffs></hediffSet></healthTracker>";
        return $"<thing Class=\"Pawn\"><def>{def}</def><id>{def}{id}</id><map>1</map>" +
               $"<faction>Faction_{faction}</faction>" + health + "</thing>";
    }

    private static string Meals(string id, int count) =>
        $"<thing Class=\"ThingWithComps\"><def>MealSurvivalPack</def><id>MealSurvivalPack{id}</id><map>1</map>" +
        $"<stackCount>{count}</stackCount><forbidden>True</forbidden></thing>";

    private static string Allowed(int faction, params string[] ids) =>
        $"<li><factionId>{faction}</factionId>" +
        (ids.Length == 0 ? "<unforbidden />" : "<unforbidden>" + string.Concat(ids.Select(i => $"<li>Thing_{i}</li>")) +
                                               "</unforbidden>") + "</li>";

    private static string Map(string things, string allowed) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><li><uniqueID>1</uniqueID><things>" + things +
        "</things><mpMapComp><customFactionMapData><keys>" + "<li>16</li><li>18</li>" + "</keys><values>" + allowed +
        "</values></customFactionMapData></mpMapComp></li>";

    [Test]
    public void AllowedMeals_CountOnlyIdsInTheFactionsOwnUnforbiddenList()
    {
        var xml = Map(Meals("101", 10) + Meals("102", 10) + Meals("103", 7) + Meals("104", 5),
            Allowed(16, "MealSurvivalPack101", "MealSurvivalPack104") + Allowed(18, "MealSurvivalPack102"));

        ColonyFood.AllowedMeals(xml, 18).Should().Be(10);
        ColonyFood.AllowedMeals(xml, 16).Should().Be(15);
        ColonyFood.AllowedMeals(xml, 99).Should().Be(0);
    }

    [Test]
    public void AllowedMeals_IgnoreAnotherDefInTheSet_AndAMapWithoutAnAllowedSet()
    {
        var xml = Map("<thing Class=\"ThingWithComps\"><def>Silver</def><id>Silver5</id>" +
                      "<stackCount>800</stackCount></thing>" + Meals("101", 10), Allowed(18, "Silver5"));

        ColonyFood.AllowedMeals(xml, 18).Should().Be(0);
        ColonyFood.AllowedMeals("<li><things>" + Meals("101", 10) + "</things></li>", 18).Should().Be(0);
    }

    [Test]
    public void Colonists_LeaveOutDeadPawns_AndOtherFactions_AndAnimals()
    {
        var xml = Map(Pawn("1", "18") + Pawn("2", "18", "Dead") + Pawn("3", "16") + Pawn("4", "18") +
                      Pawn("5", "18", def: "Squirrel") + Pawn("6", "18", "Mobile"), Allowed(18));

        ColonyFood.Colonists(xml, 18).Should().Be(3);
        ColonyFood.Colonists(xml, 16).Should().Be(1);
        ColonyFood.Colonists(xml, 7).Should().Be(0);
    }

    [Test]
    public void AMalnourishedColonist_CountsAsHungry_AndADeadOneDoesNot()
    {
        var xml = Map(Pawn("1", "18", malnourished: true) + Pawn("2", "18") + Pawn("3", "18", "Dead", true) +
                      Pawn("4", "16", malnourished: true), Allowed(18));

        ColonyFood.Hungry(xml, 18).Should().Be(1);
        ColonyFood.Hungry(xml, 16).Should().Be(1);
        ColonyFood.Hungry(Map(Pawn("1", "18"), Allowed(18)), 18).Should().Be(0);
    }

    private static string WorldPawn(string id, string state, params (string Def, int Count)[] inventory) =>
        $"<li Class=\"Pawn\"><def>Human</def><id>Human{id}</id><healthTracker>" +
        (state == "" ? "" : $"<healthState>{state}</healthState>") +
        "<hediffSet><hediffs /></hediffSet></healthTracker>" +
        "<inventory><innerContainer><innerList>" +
        string.Concat(inventory.Select(i => $"<li Class=\"ThingWithComps\"><def>{i.Def}</def>" +
                                            $"<id>{i.Def}{id}{i.Count}</id>" +
                                            $"<stackCount>{i.Count}</stackCount></li>")) +
        "</innerList></innerContainer></inventory></li>";

    private static string World(string caravanPawns, string worldPawns, string id = "13") =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><savegame><game><world><worldObjects><worldObjects>" +
        $"<li Class=\"Caravan\"><ID>{id}</ID><faction>Faction_16</faction><pawns><innerList>" + caravanPawns +
        "</innerList></pawns></li>" +
        "<li Class=\"Caravan\"><ID>99</ID><pawns><innerList><li>Thing_Human900</li></innerList></pawns></li>" +
        "</worldObjects></worldObjects><worldPawns><pawnsAlive>" + worldPawns + "</pawnsAlive></worldPawns>" +
        "</world></game></savegame>";

    [Test]
    public void TheCaravansPawnsAndMeals_AreReadThroughTheThingReferencesIntoTheWorldPawns()
    {
        var xml = World("<li>Thing_Human1</li><li>Thing_Human2</li>",
            WorldPawn("1", "", ("MealSurvivalPack", 10), ("MealSurvivalPack", 10), ("Pemmican", 20)) +
            WorldPawn("2", "Mobile", ("MealSurvivalPack", 7)) + WorldPawn("900", "", ("MealSurvivalPack", 100)));

        var state = ColonyFood.CaravanOf(xml, "13");

        state.Should().Be(new CaravanFood(2, 27));
    }

    [Test]
    public void ADeadCaravanPawn_IsNotCounted_AndAMissingCaravanIsNull()
    {
        var xml = World("<li>Thing_Human1</li><li>Thing_Human2</li>",
            WorldPawn("1", "", ("MealSurvivalPack", 10)) + WorldPawn("2", "Dead", ("MealSurvivalPack", 30)));

        ColonyFood.CaravanOf(xml, "13").Should().Be(new CaravanFood(1, 10));
        ColonyFood.CaravanOf(xml, "77").Should().BeNull();
    }

    [Test]
    public void ACaravanReferenceTheWorldDoesNotList_IsNotCounted()
    {
        var xml = World("<li>Thing_Human1</li><li>Thing_Human2</li><li>Thing_Human77</li>",
            WorldPawn("1", "", ("MealSurvivalPack", 10)) + WorldPawn("2", "", ("MealSurvivalPack", 5)));

        ColonyFood.CaravanOf(xml, "13").Should().Be(new CaravanFood(2, 15));
    }

    [Test]
    public void AnUnreadableSave_ThrowsInvalidData()
    {
        var map = () => ColonyFood.Colonists("<li><things>", 18);
        var world = () => ColonyFood.CaravanOf("not xml", "13");

        map.Should().Throw<InvalidDataException>().WithMessage("*not readable*");
        world.Should().Throw<InvalidDataException>().WithMessage("*not readable*");
    }

    [TestCase("<li />", true)]
    [TestCase("  \n<?xml version=\"1.0\"?><li />", true)]
    [TestCase("\u0004\u0001junk", false)]
    [TestCase("", false)]
    public void IsXml_TellsATextThatStartsLikeADocument(string text, bool want)
    {
        ColonyFood.IsXml(text).Should().Be(want);
    }

    // The argument forms.

    [TestCase("MealSurvivalPack:40", "MealSurvivalPack", 40)]
    [TestCase("Silver:1", "Silver", 1)]
    public void AStartingItem_IsADefAndACount(string text, string def, int count)
    {
        ColonyFood.CheckStartingItem(text).Should().BeNull();
        ColonyFood.ParseStartingItem(text).Should().Be((def, count));
    }

    [TestCase("MealSurvivalPack")]
    [TestCase("MealSurvivalPack:0")]
    [TestCase("MealSurvivalPack:-3")]
    [TestCase("MealSurvivalPack:x")]
    [TestCase(":4")]
    [TestCase("Meal Pack:4")]
    [TestCase("A:B:4")]
    public void ABadStartingItem_IsRefusedWithItsText(string text)
    {
        ColonyFood.CheckStartingItem(text).Should()
            .Be($"the starting item must be Def:count with a count of 1 or more, got '{text}'");
        var act = () => ColonyFood.ParseStartingItem(text);
        act.Should().Throw<FormatException>();
    }

    [TestCase("MealSurvivalPack")]
    [TestCase("MealSurvivalPack,MedicineIndustrial")]
    public void AnUnforbidDefList_IsCommaSeparatedDefNames(string text)
    {
        ColonyFood.CheckDefList(text).Should().BeNull();
        ColonyFood.ParseDefList(text).Should().Equal(text.Split(','));
    }

    [TestCase("")]
    [TestCase(",")]
    [TestCase("A,,B")]
    [TestCase("A B")]
    [TestCase("A:4")]
    public void ABadUnforbidDefList_IsRefused(string text)
    {
        ColonyFood.CheckDefList(text).Should().Be($"the defs must be a comma list of def names, got '{text}'");
    }
}
