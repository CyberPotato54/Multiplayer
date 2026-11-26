using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LoginLimiterTest
{
    private static void Fail(LoginLimiter limiter, string key, int times)
    {
        for (var i = 0; i < times; i++) limiter.RecordFailure(key);
    }

    private static void Tick(LoginLimiter limiter, int seconds)
    {
        for (var i = 0; i < seconds; i++) limiter.OnSecond();
    }

    [Test]
    public void FiveFailures_LockForSixtySeconds()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 4);
        Assert.That(limiter.IsLocked("carol"), Is.False);
        Assert.That(limiter.RecordFailure("carol"), Is.EqualTo(60));
        Tick(limiter, 59);
        Assert.That(limiter.IsLocked("carol"), Is.True);
        Tick(limiter, 1);
        Assert.That(limiter.IsLocked("carol"), Is.False);
    }

    [Test]
    public void NextFailureAfterALock_DoublesItUpTo900()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 5);
        foreach (var expected in new[] { 60, 120, 240, 480, 900, 900 })
        {
            if (expected != 60)
                Assert.That(limiter.RecordFailure("carol"), Is.EqualTo(expected));
            Tick(limiter, expected);
            Assert.That(limiter.IsLocked("carol"), Is.False);
        }
    }

    [Test]
    public void AttemptDuringALock_ChangesNothing()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 5);
        var failures = limiter.FailuresOf("carol");
        Assert.That(limiter.RecordFailure("carol"), Is.EqualTo(0));
        Assert.That(limiter.FailuresOf("carol"), Is.EqualTo(failures));
    }

    [Test]
    public void Success_Clears()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 5);
        limiter.RecordSuccess("carol");
        Assert.That(limiter.IsLocked("carol"), Is.False);
        Assert.That(limiter.FailuresOf("carol"), Is.EqualTo(0));
        Assert.That(limiter.RecordCount, Is.EqualTo(0));
    }

    [Test]
    public void Unlock_EndsTheLock_AndReportsIt()
    {
        var limiter = new LoginLimiter();
        Assert.That(limiter.Unlock("carol"), Is.False);
        Fail(limiter, "carol", 5);
        Assert.That(limiter.Unlock("carol"), Is.True);
        Assert.That(limiter.IsLocked("carol"), Is.False);
        Assert.That(limiter.FailuresOf("carol"), Is.EqualTo(0));
    }

    [Test]
    public void Unlock_KeepsTheDoubling()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 5);
        limiter.Unlock("carol");
        Fail(limiter, "carol", 4);
        Assert.That(limiter.RecordFailure("carol"), Is.EqualTo(120));
    }

    [Test]
    public void RecordExpiresAfterAnHour()
    {
        var limiter = new LoginLimiter();
        limiter.RecordFailure("carol");
        Tick(limiter, 3599);
        Assert.That(limiter.RecordCount, Is.EqualTo(1));
        Tick(limiter, 1);
        Assert.That(limiter.RecordCount, Is.EqualTo(0));
    }

    [Test]
    public void The1025thUnlistedName_EvictsTheOldestUnlistedOne()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < LoginLimiter.MaxRecords; i++) limiter.RecordFailure("name" + i);
        Assert.That(limiter.RecordCount, Is.EqualTo(LoginLimiter.MaxRecords));
        limiter.RecordFailure("another");
        Assert.That(limiter.RecordCount, Is.EqualTo(LoginLimiter.MaxRecords));
        Assert.That(limiter.FailuresOf("name0"), Is.EqualTo(0));
        Assert.That(limiter.FailuresOf("name1"), Is.EqualTo(1));
        Assert.That(limiter.FailuresOf("another"), Is.EqualTo(1));
    }

    [Test]
    public void ListedNamesRecord_IsNotEvicted()
    {
        var limiter = new LoginLimiter(key => key == "carol");
        Fail(limiter, "carol", 5);
        for (var i = 0; i < 1100; i++) limiter.RecordFailure("name" + i);
        Assert.That(limiter.IsLocked("carol"), Is.True);
        Assert.That(limiter.RecordCount, Is.EqualTo(LoginLimiter.MaxRecords + 1));
    }

    [Test]
    public void DeviceRecord_IsNotEvicted()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol/abc", 5);
        for (var i = 0; i < 1100; i++) limiter.RecordFailure("name" + i);
        Assert.That(limiter.IsLocked("carol/abc"), Is.True);
    }

    [Test]
    public void DeviceRecord_LocksApartFromTheNameRecord()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol/abc", 5);
        Assert.That(limiter.IsLocked("carol/abc"), Is.True);
        Assert.That(limiter.IsLocked("carol"), Is.False);
        Fail(limiter, "carol", 5);
        limiter.RecordSuccess("carol/abc");
        Assert.That(limiter.IsLocked("carol"), Is.True);
    }

    [Test]
    public void UnlockName_EndsTheNameAndItsDeviceRecords()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, "carol", 5);
        Fail(limiter, "carol/abc", 5);
        Fail(limiter, "carolyn", 5);
        Assert.That(limiter.UnlockName("carol"), Is.True);
        Assert.That(limiter.IsLocked("carol"), Is.False);
        Assert.That(limiter.IsLocked("carol/abc"), Is.False);
        Assert.That(limiter.IsLocked("carolyn"), Is.True);
        Assert.That(limiter.UnlockName("nobody"), Is.False);
    }

    [Test]
    public void UnknownName_LocksLikeAKnownOne()
    {
        var limiter = new LoginLimiter(key => key == "carol");
        Fail(limiter, "zed", 4);
        Assert.That(limiter.RecordFailure("zed"), Is.EqualTo(60));
        Assert.That(limiter.IsLocked("zed"), Is.True);
    }

    [Test]
    public void KnownDevice_DrawsOnTheReservedPoolFirst_ThenTheSharedOne()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < LoginLimiter.ReservedTokens; i++) Assert.That(limiter.TryTakeDerivation(true), Is.True);
        for (var i = 0; i < LoginLimiter.BudgetTokens; i++) Assert.That(limiter.TryTakeDerivation(true), Is.True);
        Assert.That(limiter.TryTakeDerivation(true), Is.False);
        Assert.That(limiter.TryTakeDerivation(), Is.False);
        Tick(limiter, 1);
        Assert.That(limiter.TryTakeDerivation(true), Is.True);
        Assert.That(limiter.TryTakeDerivation(true), Is.True);
        Assert.That(limiter.TryTakeDerivation(true), Is.False);
        Tick(limiter, 100);
        for (var i = 0; i < LoginLimiter.BudgetTokens + LoginLimiter.ReservedTokens; i++)
            Assert.That(limiter.TryTakeDerivation(true), Is.True);
        Assert.That(limiter.TryTakeDerivation(true), Is.False);
    }

    [Test]
    public void AnUnknownDevice_NeverTouchesTheReservedPool()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < LoginLimiter.BudgetTokens; i++) limiter.TryTakeDerivation();
        Assert.That(limiter.TryTakeDerivation(), Is.False);
        Assert.That(limiter.TryTakeDerivation(true), Is.True);
    }

    [Test]
    public void ServerRecord_IsNotEvicted()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, LoginLimiter.ServerRecord, 5);
        for (var i = 0; i < 1100; i++) limiter.RecordFailure("name" + i);
        Assert.That(limiter.IsLocked(LoginLimiter.ServerRecord), Is.True);
    }

    [Test]
    public void ServerRecord_UnlockEndsTheLock()
    {
        var limiter = new LoginLimiter();
        Fail(limiter, LoginLimiter.ServerRecord, 5);
        Assert.That(limiter.Unlock(LoginLimiter.ServerRecord), Is.True);
        Assert.That(limiter.IsLocked(LoginLimiter.ServerRecord), Is.False);
    }

    [Test]
    public void Budget_EmptiesAfter10_AndRefillsAt1PerSecond()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < LoginLimiter.BudgetTokens; i++) Assert.That(limiter.TryTakeDerivation(), Is.True);
        Assert.That(limiter.TryTakeDerivation(), Is.False);
        limiter.OnSecond();
        Assert.That(limiter.TryTakeDerivation(), Is.True);
        Assert.That(limiter.TryTakeDerivation(), Is.False);
        Tick(limiter, 100);
        for (var i = 0; i < LoginLimiter.BudgetTokens; i++) Assert.That(limiter.TryTakeDerivation(), Is.True);
        Assert.That(limiter.TryTakeDerivation(), Is.False);
    }
}
