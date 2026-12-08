using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ColonyDifficultyRuleTest
{
    private static ChangeFacts Facts(bool real = true, bool issuer = true, ColonyDifficultyMode mode = ColonyDifficultyMode.Free,
        int? last = null, int now = 100000) => new(real, issuer, mode, last, now);

    [Test]
    public void AnAllowedChangeHasNoReason()
    {
        var verdict = ColonyDifficultyRule.Check(Facts());
        verdict.Allowed.Should().BeTrue();
        verdict.Reason.Should().BeEmpty();
    }

    [Test]
    public void NotARealColonyIsRefused()
    {
        var verdict = ColonyDifficultyRule.Check(Facts(real: false));
        verdict.Allowed.Should().BeFalse();
        verdict.Reason.Should().Be(ColonyDifficultyTexts.NotAColony);
    }

    [Test]
    public void ANotRealColonyWinsOverEveryOtherRefusal()
    {
        ColonyDifficultyRule.Check(Facts(real: false, issuer: false, mode: ColonyDifficultyMode.Locked, last: 99999))
            .Reason.Should().Be(ColonyDifficultyTexts.NotAColony);
    }

    [Test]
    public void AnotherColonyIsRefusedBeforeTheLockAndTheCooldown()
    {
        ColonyDifficultyRule.Check(Facts(issuer: false, mode: ColonyDifficultyMode.Locked, last: 99999))
            .Reason.Should().Be(ColonyDifficultyTexts.NotYours);
    }

    [Test]
    public void LockedIsRefusedBeforeTheCooldown()
    {
        ColonyDifficultyRule.Check(Facts(mode: ColonyDifficultyMode.Locked, last: 99999))
            .Reason.Should().Be(ColonyDifficultyTexts.Locked);
    }

    [Test]
    public void TheCooldownRefusesNamingTheTimeLeft()
    {
        var verdict = ColonyDifficultyRule.Check(Facts(last: 100000 - 59999 + 0, now: 100000));
        verdict.Allowed.Should().BeFalse();
        verdict.Reason.Should().Be(ColonyDifficultyTexts.Cooldown("1 minute"));
    }

    [Test]
    public void TheCooldownEdgeRefuses59999AndAllows60000()
    {
        ColonyDifficultyRule.Check(Facts(last: 1000, now: 1000 + 59999)).Allowed.Should().BeFalse();
        ColonyDifficultyRule.Check(Facts(last: 1000, now: 1000 + 60000)).Allowed.Should().BeTrue();
        ColonyDifficultyRule.Check(Facts(last: 1000, now: 1000 + 60001)).Allowed.Should().BeTrue();
    }

    [Test]
    public void NoRecordAllows()
    {
        ColonyDifficultyRule.Check(Facts(last: null, now: 0)).Allowed.Should().BeTrue();
    }

    [Test]
    public void AChangeAtTheSameTickIsRefusedForAFullDay()
    {
        ColonyDifficultyRule.Check(Facts(last: 5000, now: 5000)).Reason
            .Should().Be(ColonyDifficultyTexts.Cooldown("1 day"));
    }

    [Test]
    public void ACooldownRecordInTheFutureCountsAsNoRecord()
    {
        // A restored table with a clock that went back: the record names a tick that has not come, so it is not a change.
        ColonyDifficultyRule.Check(Facts(last: 90000, now: 1000)).Allowed.Should().BeTrue();
        ColonyDifficultyRule.TicksLeft(90000, 1000).Should().Be(0);
        // One tick ahead is still the future; the same tick is a change just made.
        ColonyDifficultyRule.Check(Facts(last: 1001, now: 1000)).Allowed.Should().BeTrue();
        ColonyDifficultyRule.Check(Facts(last: 1000, now: 1000)).Allowed.Should().BeFalse();
    }

    [Test]
    public void TheUnitWordsComeFromTheTextsClass()
    {
        var source = File.ReadAllText(Path.Combine(CommonDir(), "ColonyDifficultyRule.cs"));
        source.Should().NotContain("\"day\"").And.NotContain("\"hour\"").And.NotContain("\"minute\"").And.NotContain("\"s\"");
        ColonyDifficultyTexts.Count(1, ColonyDifficultyTexts.DayWord).Should().Be("1 day");
        ColonyDifficultyTexts.Count(2, ColonyDifficultyTexts.HourWord).Should().Be("2 hours");
        ColonyDifficultyTexts.Count(0, ColonyDifficultyTexts.MinuteWord).Should().Be("0 minutes");
    }

    private static string CommonDir() => Path.GetDirectoryName(ClientSource.File("Persistent/SessionIssuer.cs"))! + "/../../Common/Multifaction";

    [Test]
    public void TheCooldownIsOneWorldDay()
    {
        ColonyDifficultyRule.Cooldown.Should().Be(60000);
    }

    [TestCase(60000, "1 day")]
    [TestCase(60000 + 7500, "1 day 3 hours")]
    [TestCase(120000, "2 days")]
    [TestCase(7500, "3 hours")]
    [TestCase(2500, "1 hour")]
    [TestCase(59999, "23 hours")]
    [TestCase(840, "20 minutes")]
    [TestCase(1, "1 minute")]
    [TestCase(42, "1 minute")]
    [TestCase(43, "2 minutes")]
    [TestCase(2499, "1 hour")]
    [TestCase(0, "0 minutes")]
    [TestCase(-5, "0 minutes")]
    public void FormatTicksReadsLikeTheDesignExamples(int ticks, string expected)
    {
        ColonyDifficultyRule.FormatTicks(ticks).Should().Be(expected);
    }

    [Test]
    public void TicksLeftDoesNotOverflow()
    {
        // A record that is not in the past counts as no record, so no value can overflow.
        ColonyDifficultyRule.TicksLeft(int.MaxValue, int.MinValue).Should().Be(0);
        ColonyDifficultyRule.TicksLeft(int.MaxValue, int.MaxValue).Should().Be(ColonyDifficultyRule.Cooldown);
    }

    [TestCase("free", ColonyDifficultyMode.Free)]
    [TestCase("FREE", ColonyDifficultyMode.Free)]
    [TestCase("locked", ColonyDifficultyMode.Locked)]
    [TestCase("Locked", ColonyDifficultyMode.Locked)]
    public void ModesParseCaseInsensitively(string text, ColonyDifficultyMode expected)
    {
        ColonyDifficultyModes.TryParse(text, out var mode).Should().BeTrue();
        mode.Should().Be(expected);
    }

    [TestCase("")]
    [TestCase("admin")]
    [TestCase(" free")]
    [TestCase(null)]
    public void UnknownModesDoNotParse(string? text)
    {
        ColonyDifficultyModes.TryParse(text, out _).Should().BeFalse();
    }

    [Test]
    public void ModeNamesRoundTripAndTheBytesAreStable()
    {
        ColonyDifficultyModes.Name(ColonyDifficultyMode.Free).Should().Be("free");
        ColonyDifficultyModes.Name(ColonyDifficultyMode.Locked).Should().Be("locked");
        ((byte)ColonyDifficultyMode.Free).Should().Be(0);
        ((byte)ColonyDifficultyMode.Locked).Should().Be(1);
        ColonyDifficultyModes.FromByte(1).Should().Be(ColonyDifficultyMode.Locked);
        ColonyDifficultyModes.FromByte(2).Should().BeNull();
    }

    [Test]
    public void TheWorkingDefaultsLiveInOnePlace()
    {
        ColonyDifficultyPolicy.DefaultMode.Should().Be(ColonyDifficultyMode.Free);
        ColonyDifficultyPolicy.WorldWideDials.Should().Equal("classicMortars");
        ColonyDifficultyPolicy.AnomalyPlaystyleIsWorldWide.Should().BeTrue();
        ColonyDifficultyPolicy.IsWorldWide("classicMortars").Should().BeTrue();
        ColonyDifficultyPolicy.IsWorldWide("threatScale").Should().BeFalse();
    }
}
