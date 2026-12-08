using FluentAssertions;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The refusal lines of colony difficulty as the rig counts them (v0.1.3 fix round 1, finding I-3): every refusal of the two
/// commands is a Player.log warning, so a row that sends a refused command reads `refusals <reason>` to prove the command
/// arrived and was refused for the reason the row names, not lost on the way.
/// </summary>
[TestFixture]
public class RefusalLinesTest
{
    private static string Refused(int faction, string reason) => ColonyDifficultyTexts.RefusedLog(faction, reason);

    private static string Forged(int faction, int owner) =>
        $"{ColonyDifficultyTexts.Title}: refused a command from faction {faction}, the owner's faction is {owner}.";

    [Test]
    public void ThePrefix_IsTheProductsRefusedLogLine()
    {
        Refused(18, "x").Should().StartWith(RefusalLines.Prefix);
        Forged(18, 16).Should().StartWith(RefusalLines.Prefix);
    }

    [TestCase(ColonyDifficultyTexts.Locked, "locked")]
    [TestCase(ColonyDifficultyTexts.NotMultifaction, "multifaction")]
    [TestCase(ColonyDifficultyTexts.NothingChanged, "nothing")]
    public void AReasonText_IsCountedUnderItsKey_AndUnderAny(string reason, string key)
    {
        RefusalLines.KeysOf(Refused(18, reason)).Should().BeEquivalentTo("any", key);
    }

    [Test]
    public void TheCooldownAndTheRangeTexts_AreCountedUnderTheirKeys()
    {
        RefusalLines.KeysOf(Refused(16, ColonyDifficultyTexts.Cooldown("1 day"))).Should().BeEquivalentTo("any", "cooldown");
        RefusalLines.KeysOf(Refused(18, ColonyDifficultyTexts.OutOfRangeFor("threatScale"))).Should().BeEquivalentTo("any", "range");
    }

    [Test]
    public void TheIssuersOwnLine_IsTheForgedKey()
    {
        RefusalLines.KeysOf(Forged(18, 16)).Should().BeEquivalentTo("any", "forged");
    }

    [Test]
    public void AnotherLine_CountsNothing()
    {
        RefusalLines.Matches("Colony difficulty: Cassandra Classic now has Rough.").Should().BeFalse();
        RefusalLines.Matches(null).Should().BeFalse();
        RefusalLines.Matches("").Should().BeFalse();
        RefusalLines.KeysOf("something else").Should().BeEmpty();
    }

    [Test]
    public void AnUnknownReason_IsStillCountedUnderAny()
    {
        RefusalLines.KeysOf(Refused(18, "A new reason.")).Should().Equal("any");
    }

    [Test]
    public void TheKeys_AreTheReadSubjectsOfTheRefusalsKey()
    {
        RefusalLines.Keys.Should().Equal("any", "forged", "cooldown", "range", "multifaction", "locked", "nothing");
        foreach (var key in RefusalLines.Keys)
            DlcChecks.CheckRead("expect-read", ["refusals", key, "1"]).Should().BeNull(key);
        DlcChecks.CheckRead("expect-read", ["refusals", "mood", "1"]).Should().Be(
            "expect-read: refusals needs one of any, forged, cooldown, range, multifaction, locked, nothing, got 'mood'");
    }
}
