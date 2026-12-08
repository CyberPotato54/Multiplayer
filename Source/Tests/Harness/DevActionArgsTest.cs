using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The devaction grammar (A234 L7, plan Task 1): devaction label [child ...] [at x,z | pawn id] [map id | world].
/// </summary>
[TestFixture]
public class DevActionArgsTest
{
    private static DevActionArgs Parse(string args) => DevActionArgs.Parse(args.Split(' '));

    [Test]
    public void LabelOnly_IsTheViewedMap()
    {
        var a = Parse("killcolonist...");

        a.Label.Should().Be("killcolonist...");
        a.Children.Should().BeEmpty();
        a.Scope.Should().Be(DevActionScope.ViewedMap);
        a.Map.Should().BeNull();
        a.Pawn.Should().BeNull();
    }

    [Test]
    public void Children_StopAtTheFirstKeyword()
    {
        var a = Parse("doincident SeasonalFlooding map 0");

        a.Label.Should().Be("doincident");
        a.Children.Should().Equal("SeasonalFlooding");
        a.Scope.Should().Be(DevActionScope.ViewedMap);
        a.Map.Should().Be("0");
    }

    [Test]
    public void At_TakesOneCell()
    {
        var a = Parse("spawnpawnwithlifestage... Colonist HumanlikePreTeenager at 52,64");

        a.Children.Should().Equal("Colonist", "HumanlikePreTeenager");
        a.Scope.Should().Be(DevActionScope.Cell);
        a.X.Should().Be(52);
        a.Z.Should().Be(64);
        a.Map.Should().BeNull();
    }

    [Test]
    public void Pawn_TakesAnIdOrAName()
    {
        DevActionArgs.Check("forcebirthday pawn $child map $aMap".Split(' ')).Should().BeNull();

        var a = Parse("forcebirthday pawn 4242 map 0");
        a.Scope.Should().Be(DevActionScope.Pawn);
        a.Pawn.Should().Be("4242");
        a.Map.Should().Be("0");
        a.Children.Should().BeEmpty();
    }

    [Test]
    public void World_IsAlone()
    {
        var a = Parse("generatequest... ThreatReward_Raid_Joiner 500points world");

        a.Scope.Should().Be(DevActionScope.World);
        a.Children.Should().Equal("ThreatReward_Raid_Joiner", "500points");
        a.Map.Should().BeNull();
    }

    [Test]
    public void At_TakesNamesAtParseTimeOnly()
    {
        DevActionArgs.Check("spawnpawn... Gorilla at $aLandX,$aLandZ".Split(' ')).Should().BeNull();

        var act = () => Parse("spawnpawn... Gorilla at $aLandX,$aLandZ");
        act.Should().Throw<ArgumentException>().WithMessage("devaction: at needs x,z, got '$aLandX,$aLandZ'");
    }

    [Test]
    public void At_TakesAWholeCellName_ThatAKeptThingCellReadBinds()
    {
        DevActionArgs.Check("destroy at $deathCell".Split(' ')).Should().BeNull();
        DevActionArgs.Check("destroy at $a,$b".Split(' ')).Should().BeNull();
        DevActionArgs.Check("destroy at $".Split(' ')).Should().Be("devaction: at needs x,z, got '$'");
        DevActionArgs.Check("destroy at $a,1,2".Split(' ')).Should().Be("devaction: at needs x,z, got '$a,1,2'");
        // After the substitution of the runner the cell is two numbers, which the run-time parse takes.
        Parse("destroy at 10,20").Scope.Should().Be(DevActionScope.Cell);
        var act = () => Parse("destroy at $deathCell");
        act.Should().Throw<ArgumentException>().WithMessage("devaction: at needs x,z, got '$deathCell'");
    }

    // Task 3: only a pawn tool pins its pawn with Toggle Movement first; an action or a map tool runs at its cell.
    [TestCase("ToolMapForPawns", true)]
    [TestCase("ToolMap", false)]
    [TestCase("Action", false)]
    [TestCase("ToolWorld", false)]
    [TestCase(null, false)]
    public void PawnScope_NeedsAToolForPawns(string? actionType, bool pin) =>
        DevActionArgs.NeedsPin(actionType).Should().Be(pin);

    // Task 2: a token after the scope keywords is no child and no keyword, so the step is refused before it can send a
    // node the plan did not name.
    [TestCase("x map 0 extra", "devaction: only at, pawn, map, world and ui may follow the children, got 'extra'")]
    [TestCase("x world extra", "devaction: only at, pawn, map, world and ui may follow the children, got 'extra'")]
    [TestCase("x at 1,2 SeasonalFlooding", "devaction: only at, pawn, map, world and ui may follow the children, got 'SeasonalFlooding'")]
    public void DevAction_RefusesUnknownScope(string args, string reason)
    {
        DevActionArgs.Check(args.Split(' ')).Should().Be(reason);
        var act = () => Parse(args);
        act.Should().Throw<ArgumentException>().WithMessage(reason);
    }

    [TestCase("x at 1,2 pawn 5", "devaction: at and pawn exclude each other")]
    [TestCase("x world map 0", "devaction: world excludes at, pawn and map")]
    [TestCase("x at 1", "devaction: at needs x,z, got '1'")]
    [TestCase("x map", "devaction: map needs a map id or a $name")]
    [TestCase("x map 0 map 1", "devaction: map appears twice")]
    [TestCase("Do incident", "devaction: the label must be lower case without spaces, got 'Do'")]
    [TestCase("x pawn", "devaction: pawn needs a thing id or a $name")]
    [TestCase("map 0", "devaction: the label must not be a keyword, got 'map'")]
    public void Refusals(string args, string reason)
    {
        DevActionArgs.Check(args.Split(' ')).Should().Be(reason);
        var act = () => Parse(args);
        act.Should().Throw<ArgumentException>().WithMessage(reason);
    }
}
