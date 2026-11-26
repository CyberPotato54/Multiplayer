using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class SessionCancelRulesTest
{
    [TestCase("Multiplayer.Client.MpTradeSession", "Trade")]
    [TestCase("Multiplayer.Client.CaravanFormingSession", "Caravan forming")]
    [TestCase("Multiplayer.Client.Persistent.RitualSession", "Ritual")]
    [TestCase("Multiplayer.Client.Persistent.PsychicRitualSession", "Psychic ritual")]
    [TestCase("Multiplayer.Client.TransporterLoading", "Transporter loading")]
    [TestCase("Multiplayer.Client.Persistent.MapPortalSession", "Map portal")]
    public void SixTypes_GetACancelEntry(string type, string label) =>
        Assert.That(SessionCancelRules.For(type),
            Is.EqualTo(new SessionCancelRow(SessionCancelEntry.Cancel, label, null)));

    [Test]
    public void CaravanSplitting_OffersOpenOnly_UntilT9() =>
        Assert.That(SessionCancelRules.For("Multiplayer.Client.Persistent.CaravanSplittingSession"),
            Is.EqualTo(new SessionCancelRow(SessionCancelEntry.OpenOnly, "Caravan splitting", null)));

    [TestCase("Multiplayer.Client.Persistent.GrowthMomentSession", "Growth moment",
        "Ends when the choice is made. Open the letter.")]
    [TestCase("Multiplayer.Client.Persistent.GravshipTravelSession", "Gravship flight", "Ends when the flight ends.")]
    [TestCase("Multiplayer.Client.Persistent.PauseLockSession", "Pause lock", "Set by another mod, which ends it.")]
    public void ThreeTypesWithoutACommand_GetANote(string type, string label, string note) =>
        Assert.That(SessionCancelRules.For(type),
            Is.EqualTo(new SessionCancelRow(SessionCancelEntry.Note, label, note)));

    [TestCase("SomeMod.Sessions.BrewingSession", "BrewingSession")]
    [TestCase("SomeMod.Outer+InnerSession", "InnerSession")]
    [TestCase("OtherMod.MpTradeSession", "MpTradeSession")]
    public void OtherTypes_GetNoEntry_AndTheirShortName(string type, string label) =>
        Assert.That(SessionCancelRules.For(type),
            Is.EqualTo(new SessionCancelRow(SessionCancelEntry.None, label, null)));

    [Test]
    public void Texts()
    {
        Assert.That(SessionCancelRules.MenuLabel("Trading session"), Is.EqualTo("Cancel: Trading session"));
        Assert.That(SessionCancelRules.ConfirmText("Trade", "Alice's colony", ownerIsLocal: true),
            Is.EqualTo("Cancel \"Trade\"?"));
        Assert.That(SessionCancelRules.ConfirmText("Trade", null, ownerIsLocal: false),
            Is.EqualTo("Cancel \"Trade\"?"));
        Assert.That(SessionCancelRules.ConfirmText("Trade", "Alice's colony", ownerIsLocal: false),
            Is.EqualTo("Cancel \"Trade\" of Alice's colony? Alice's colony can start it again."));
    }
}
