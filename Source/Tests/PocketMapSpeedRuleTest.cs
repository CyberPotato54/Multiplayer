using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-12 (v0.1.3 DLC small items): a pocket map starts at the speed of the map it came from, and (fix round, M10) on that
/// map's clock, so the two clocks agree when the first pawn walks in. Later drift between them is handled by the stamp rebase
/// on a direct map-to-map move (TimestampFixer, StampRebaseRule). MapSetup (a client file) asks the pure rules for the
/// third kind of start, a map generated inside a tick or a command; the first two kinds (a map from a single-player save, a
/// colony from tick zero) are as they were.
/// </summary>
[TestFixture]
public class PocketMapSpeedRuleTest
{
    private const byte Paused = 0;

    [TestCase((byte)1)]
    [TestCase((byte)2)]
    [TestCase((byte)4)]
    public void APocketMap_StartsAtItsSourcesSpeed(byte source) =>
        Assert.That(PocketMapSpeedRule.StartSpeed(true, source, Paused), Is.EqualTo(source));

    [Test]
    public void APocketMap_OfAPausedSource_IsPaused() =>
        Assert.That(PocketMapSpeedRule.StartSpeed(true, 0, 0), Is.EqualTo(Paused));

    [Test]
    public void APocketMap_WithNoSource_IsPaused() =>
        Assert.That(PocketMapSpeedRule.StartSpeed(true, null, Paused), Is.EqualTo(Paused));

    [TestCase((byte)0)]
    [TestCase((byte)2)]
    public void AnotherMap_IsPaused_WhateverTheSource(byte source) =>
        Assert.That(PocketMapSpeedRule.StartSpeed(false, source, Paused), Is.EqualTo(Paused));

    // ---- the clock ----

    [Test]
    public void APocketMap_StartsOnItsSourcesClock_NotTheLatestOfAllMaps() =>
        Assert.That(PocketMapClockRule.StartTicks(true, sourceTicks: 120000, othersMax: 900000), Is.EqualTo(120000));

    [Test]
    public void APocketMap_WithNoSource_KeepsTheLatestClock() =>
        Assert.That(PocketMapClockRule.StartTicks(true, sourceTicks: null, othersMax: 900000), Is.EqualTo(900000));

    [Test]
    public void AnotherMap_KeepsTheLatestClock_WhateverTheSource() =>
        Assert.That(PocketMapClockRule.StartTicks(false, sourceTicks: 120000, othersMax: 900000), Is.EqualTo(900000));

    // M2: the game start tick goes with the map ticks, so a pocket map's hour and season (start + mapTicks) equal its source's.
    [Test]
    public void APocketMap_TakesItsSourcesGameStartTick_WithItsMapTicks()
    {
        const int sourceStart = 5400000, contextStart = 0, sourceTicks = 120000;
        var start = PocketMapClockRule.StartGameTick(true, sourceStart, contextStart);
        var ticks = PocketMapClockRule.StartTicks(true, sourceTicks, othersMax: 900000);

        Assert.That(start, Is.EqualTo(sourceStart));
        Assert.That((long)start + ticks, Is.EqualTo((long)sourceStart + sourceTicks), "the pocket map reads its source's date");
    }

    [Test]
    public void APocketMap_WithNoSource_KeepsTheContextsStartTick() =>
        Assert.That(PocketMapClockRule.StartGameTick(true, null, 777), Is.EqualTo(777));

    [Test]
    public void AnotherMap_KeepsTheContextsStartTick_WhateverTheSource() =>
        Assert.That(PocketMapClockRule.StartGameTick(false, 5400000, 777), Is.EqualTo(777));

    private const string File = "Patches/MapSetup.cs";

    private static string Squash(SyntaxNode node) =>
        string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheThirdStart_AsksTheRule_AndTheFirstTwoAreUnchanged()
    {
        var method = ClientSource.Method(File, "MapSetup", "CreateAsyncTimeCompForMap");
        var chain = method.DescendantNodes().OfType<IfStatementSyntax>().First(i => Squash(i.Condition) == "usingMapTimeFromSingleplayer");

        Assert.That(Squash(chain.Statement), Is.EqualTo(
            "{startingMapTicks=Find.TickManager.TicksGame;gameStartAbsTick=Find.TickManager.gameStartAbsTick;startingTimeSpeed=Find.TickManager.CurTimeSpeed;}"));

        var second = (IfStatementSyntax)chain.Else!.Statement;
        Assert.That(Squash(second.Condition), Is.EqualTo("startingMapTimeFromBeginning"));
        Assert.That(Squash(second.Statement), Is.EqualTo(
            "{startingMapTicks=0;gameStartAbsTick=GenTicks.ConfiguredTicksAbsAtGameStart;startingTimeSpeed=TimeSpeed.Paused;}"));

        var third = Squash(second.Else!.Statement);
        Assert.That(third, Does.Contain("PocketMapParent").And.Contain("PocketMapSpeedRule.StartSpeed("));
        Assert.That(third, Does.Contain("sourceMap"));
        Assert.That(third, Does.Contain("varothersMax=Find.Maps.Where(m=>m!=map).Select(m=>m.AsyncTime()?.mapTicks).Max()??Find.TickManager.TicksGame;"));
        Assert.That(third, Does.Contain("startingMapTicks=PocketMapClockRule.StartTicks(pocketParent!=null&&Multiplayer.GameComp.asyncTime,sourceTime?.mapTicks,othersMax);"));
        Assert.That(third, Does.Contain("gameStartAbsTick=PocketMapClockRule.StartGameTick(pocketParent!=null&&Multiplayer.GameComp.asyncTime,sourceTime?.GameStartAbsTickPeek,Find.TickManager.gameStartAbsTick);"));
    }

    // The start tick is read from the source's saved field without caching (Peek), after the source is known, in the same
    // branch and under the same async-time condition as the map ticks; the pocket's date is the source's on every client.
    [Test]
    public void TheStartTick_IsAskedAfterTheSourceIsKnown_InTheSameBranch()
    {
        var chain = ClientSource.Method(File, "MapSetup", "CreateAsyncTimeCompForMap").DescendantNodes().OfType<IfStatementSyntax>()
            .First(i => Squash(i.Condition) == "usingMapTimeFromSingleplayer");
        var third = Squash(((IfStatementSyntax)chain.Else!.Statement).Else!.Statement);

        Assert.That(third.IndexOf("varsourceTime=", StringComparison.Ordinal),
            Is.GreaterThan(0).And.LessThan(third.IndexOf("PocketMapClockRule.StartGameTick(", StringComparison.Ordinal)));
        Assert.That(third, Does.Not.Contain("gameStartAbsTick=Find.TickManager.gameStartAbsTick;"));
    }

    // The source is read before the rule is asked, and only a game with async time asks for a pocket start.
    [Test]
    public void TheClockRule_IsAskedAfterTheSourceIsKnown_AndOnlyWithAsyncTimeOn()
    {
        var chain = ClientSource.Method(File, "MapSetup", "CreateAsyncTimeCompForMap").DescendantNodes().OfType<IfStatementSyntax>()
            .First(i => Squash(i.Condition) == "usingMapTimeFromSingleplayer");
        var third = Squash(((IfStatementSyntax)chain.Else!.Statement).Else!.Statement);

        Assert.That(third.IndexOf("varsourceTime=", StringComparison.Ordinal),
            Is.GreaterThan(0).And.LessThan(third.IndexOf("PocketMapClockRule.StartTicks(", StringComparison.Ordinal)));
        Assert.That(third, Does.Contain("pocketParent!=null&&Multiplayer.GameComp.asyncTime"));
    }

    [Test]
    public void WithAsyncTimeOff_TheWorldsSpeedStillWins()
    {
        var method = Squash(ClientSource.Method(File, "MapSetup", "CreateAsyncTimeCompForMap"));
        var rule = method.IndexOf("PocketMapSpeedRule.StartSpeed(", StringComparison.Ordinal);
        var world = method.IndexOf("if(!Multiplayer.GameComp.asyncTime&&!usingMapTimeFromSingleplayer)startingTimeSpeed=Multiplayer.AsyncWorldTime.StoredTimeSpeed;",
            StringComparison.Ordinal);

        Assert.That(rule, Is.GreaterThan(0));
        Assert.That(world, Is.GreaterThan(rule));
    }
}
