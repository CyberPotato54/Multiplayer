namespace Tests;

/// <summary>Pins the interface-only guard itself: what it catches and what it lets pass.</summary>
[TestFixture]
public class InterfaceOnlyTest
{
    [TestCase("conn.SendCommand(x);")]
    [TestCase("[SyncMethod] void A() {}")]
    [TestCase("[SyncWorker] void A() {}")]
    [TestCase("var v = Rand.Value;")]
    [TestCase("x = Rand.Range(0, 3);")]
    [TestCase("Find.LetterStack.RemoveLetter(letter);")]
    [TestCase("letter.OpenLetter();")]
    [TestCase("Find.LetterStack.OpenAutomaticLetters();")]
    [TestCase("Find.LetterStack.ReceiveLetter(l);")]
    [TestCase("Find.Archive.Add(letter);")]
    [TestCase("Find.Archive.Remove(letter);")]
    [TestCase("Find.TickManager.Pause();")]
    [TestCase("TogglePause();")]
    [TestCase("SendTimeVote(speed);")]
    [TestCase("Find.TickManager.ticksGameInt = 5;")]
    [TestCase("Find.TickManager.ticksGameInt=5;")]
    [TestCase("mapTicks = 7;")]
    [TestCase("mapTicks++;")]
    [TestCase("++mapTicks;")]
    [TestCase("map.AsyncTime().mapTicks += 1;")]
    [TestCase("worldTicks = 3;")]
    [TestCase("worldTicks -= 3;")]
    [TestCase("letter.disappearAtTick = 9;")]
    [TestCase("letter.disappearAtTick += 9;")]
    [TestCase("TicksGame = 4;")]
    [TestCase("--timed.disappearAtTick;")]
    [TestCase("tm.DesiredTimeSpeed = TimeSpeed.Fast;")]
    [TestCase("tm.DesiredTimeSpeed=TimeSpeed.Fast;")]
    [TestCase("tm.CurTimeSpeed = TimeSpeed.Paused;")]
    [TestCase("tm.CurTimeSpeed=TimeSpeed.Paused;")]
    [TestCase("tm.curTimeSpeed = s;")]
    public void AForbiddenThing_IsCaught(string code) =>
        Assert.That(InterfaceOnly.Violations(code), Is.Not.Empty, code);

    [TestCase("var s = Brand.Name;")]
    [TestCase("var s = NotRand.Value;")]
    [TestCase("var s = _Rand.Value;")]
    [TestCase("var left = timed.disappearAtTick - now;")]
    [TestCase("var left = timed.disappearAtTick-now;")]
    [TestCase("var now = Find.TickManager.TicksGame;")]
    [TestCase("if (a == Find.TickManager.TicksGame) {}")]
    [TestCase("if (Find.TickManager.TicksGame >= b) {}")]
    [TestCase("if (Find.TickManager.TicksGame <= b) {}")]
    [TestCase("if (a != mapTicks) {}")]
    [TestCase("public int TicksGame => ticksGameInt;")]
    [TestCase("var speed = tm.CurTimeSpeed;")]
    [TestCase("if (tm.CurTimeSpeed == TimeSpeed.Paused) {}")]
    [TestCase("var p = Paused;")]
    public void AnAllowedRead_IsNotCaught(string code) =>
        Assert.That(InterfaceOnly.Violations(code), Is.Empty, code);

    [Test]
    public void BrandDot_IsNotARandomDraw_ButRandDotIs()
    {
        Assert.That(InterfaceOnly.Violations("Brand.Foo()"), Is.Empty);
        Assert.That(InterfaceOnly.Violations("Rand.Foo()"), Is.Not.Empty);
        Assert.That(InterfaceOnly.Violations("(Rand.Foo())"), Is.Not.Empty);
    }

    [Test]
    public void AHitIsNamed() =>
        Assert.That(InterfaceOnly.Violations("Find.Archive.Add(x);"), Has.Some.StartWith("an archive write"));
}
