using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Reads the client's source. The rig's row for a pawn that casts on one map and crosses to another runs the fixer.
[TestFixture]
public class TimestampFixerWiringTest
{
    private const string Source = "Patches/TimestampFixer.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static string StaticConstructor() =>
        Squash(ClientSource.Root(Source).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(c => c.Modifiers.Any(m => m.Text == "static")).ToString());

    private static string ProcessExposable() =>
        Squash(ClientSource.Method(Source, "TimestampFixer", "ProcessExposable").ToString());

    [Test]
    public void TheStaticConstructor_RegistersThePawnFieldsItAlwaysDid()
    {
        var text = StaticConstructor();
        Assert.That(text, Does.Contain("mind.canSleepTick"));
        Assert.That(text, Does.Contain("mind.canLovinTick"));
        Assert.That(text, Does.Contain("guest.ticksWhenAllowedToEscapeAgain"));
        Assert.That(text, Does.Contain("guest.lastPrisonBreakTicks"));
    }

    [Test]
    public void TheStaticConstructor_RegistersTheSkillResetStampWithItsSentinel()
    {
        Assert.That(StaticConstructor(), Does.Contain(
            "Add((Pawn_SkillTrackerskills)=>refskills.lastXpSinceMidnightResetTimestamp," +
            "TimestampShift.SkillResetFirstStamp)"));
    }

    [Test]
    public void TheStaticConstructor_RegistersCooldownEndTickForEveryAbilityType_PsycastIncluded()
    {
        var text = StaticConstructor();
        Assert.That(text, Does.Contain("typeof(Ability)"), "the base class is registered");
        Assert.That(text, Does.Contain("TypeCache.AllSubclassesNonAbstractOrdered(typeof(Ability))"),
            "every concrete subclass is registered under its own type, because the lookup is by exact type");
        Assert.That(text, Does.Contain("((Ability)obj).cooldownEndTick"));
        Assert.That(text, Does.Contain("TimestampShift.CooldownFirstStamp"));
    }

    [Test]
    public void TheAbilityLoop_RegistersEachTypeItVisits_NotTheBaseClassEveryTime()
    {
        var loop = ClientSource.Root(Source).DescendantNodes().OfType<ForEachStatementSyntax>()
            .Single(f => f.Expression.ToString().Contains("AllSubclassesNonAbstractOrdered"));
        var variable = loop.Identifier.Text;
        var calls = loop.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "AddFor").ToList();

        Assert.That(calls, Has.Count.EqualTo(2), "cooldownEndTick and lastCastTick");
        Assert.That(calls.Select(c => c.ArgumentList.Arguments[0].ToString()), Is.All.EqualTo(variable),
            "a typeof(Ability) in the loop registers every subclass under the base type, so Psycast is never shifted");
        var texts = calls.Select(c => Squash(c.ToString())).ToList();
        Assert.That(texts, Has.Some.Contain("cooldownEndTick,TimestampShift.CooldownFirstStamp"));
        Assert.That(texts, Has.Some.Contain("lastCastTick,TimestampShift.LastCastFirstStamp"));
    }

    [Test]
    public void FixPawn_AlsoShiftsTheAbilitiesOfTheIdeologyRole_OnceEach()
    {
        var method = ClientSource.Method(Source, "TimestampFixer", "FixPawn");
        var tryStatement = method.DescendantNodes().OfType<TryStatementSyntax>().Single();
        var text = Squash(tryStatement.Block.ToString());
        var visit = text.IndexOf("Scribe.saver.DebugOutputFor(p)", StringComparison.Ordinal);
        var roles = text.IndexOf("p.Ideo?.GetRole(p)?.AbilitiesFor(p)", StringComparison.Ordinal);

        Assert.That(visit, Is.GreaterThanOrEqualTo(0));
        Assert.That(roles, Is.GreaterThan(visit),
            "the role abilities are not saved under the pawn, so they follow the visit");
        Assert.That(Regex.Matches(text, @"ProcessExposable\(ability\)").Count, Is.EqualTo(1));
    }

    [Test]
    public void ProcessExposable_ShiftsThroughTheSharedRule()
    {
        var text = ProcessExposable();
        Assert.That(Regex.Matches(text, @"TimestampShift\.Apply\(").Count, Is.EqualTo(1), "one shift per field");
        Assert.That(text, Does.Contain("TimestampShift.Apply(stamp,currentOffset!.Value,field.FirstStamp)"),
            "the field's own sentinel is passed, or the never-set values move");
        Assert.That(text, Does.Not.Contain("+=currentOffset"), "a plain add would move the never-used sentinels");
    }

    [Test]
    public void CooldownsKeepEachMapsOwnClock()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(Source)));
        Assert.That(all, Does.Not.Contain("AsyncWorldTime.worldTicks-"),
            "the world clock design runs a paused player's cooldowns on the friend's clock");
    }
}
