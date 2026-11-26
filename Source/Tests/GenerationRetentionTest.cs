using System.Globalization;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class GenerationRetentionTest
{
    private const long MiB = HistoryLimits.MiB;

    private static DateTime Utc(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    private static GenerationInfo G(int seq, string utc, long mib = 1, string kind = "joinpoint") =>
        new(GenerationId.Format(seq, Utc(utc)), seq, kind, Utc(utc), 100, mib * MiB, "", "", "", "");

    private static HistoryOptions S(int recent, int hourly, int daily, int maxTotal = 2048, int minFree = 512) =>
        new() { KeepRecent = recent, KeepHourly = hourly, KeepDaily = daily, MaxTotalMiB = maxTotal, MinFreeMiB = minFree };

    private static string Day(int day) => $"2026-10-{day:D2}T12:00:00Z";

    private static string T(IReadOnlyDictionary<string, string> tiers, GenerationInfo g) => tiers[g.Id];

    [Test]
    public void Recent_KeepsTheNewestBySeq()
    {
        var all = Enumerable.Range(1, 12).Select(i => G(i, Day(i))).ToArray();
        var tiers = GenerationRetention.Tiers(all, S(10, 0, 0));
        for (var i = 0; i < 12; i++) Assert.That(T(tiers, all[i]), Is.EqualTo(i >= 2 ? "R" : ""));
        var plan = GenerationRetention.Plan(all, null, Utc(Day(20)), S(10, 0, 0), 0, null);
        Assert.That(plan.DeleteAfter, Is.EqualTo(new[] { all[0].Id, all[1].Id }));
        Assert.That(plan.KeepNext, Is.False);
        Assert.That(plan.DeleteFirst, Is.Empty);
    }

    [Test]
    public void Hourly_KeepsTheFirstOfEachNewestHour()
    {
        var all = new[]
        {
            G(1, "2026-11-14T10:00:00Z"), G(2, "2026-11-14T10:30:00Z"), G(3, "2026-11-14T11:00:00Z"),
            G(4, "2026-11-14T13:00:00Z"), G(5, "2026-11-14T13:30:00Z"), G(6, "2026-11-14T14:00:00Z"),
        };
        var tiers = GenerationRetention.Tiers(all, S(2, 3, 0));
        Assert.That(all.Select(g => T(tiers, g)), Is.EqualTo(new[] { "", "", "H", "H", "R", "R H" }));
    }

    [Test]
    public void Daily_KeepsTheFirstOfEachNewestDay()
    {
        var all = new[]
        {
            G(1, "2026-11-10T10:00:00Z"), G(2, "2026-11-10T11:00:00Z"), G(3, "2026-11-11T10:00:00Z"),
            G(4, "2026-11-13T10:00:00Z"), G(5, "2026-11-13T11:00:00Z"), G(6, "2026-11-14T10:00:00Z"),
        };
        var tiers = GenerationRetention.Tiers(all, S(2, 0, 3));
        Assert.That(all.Select(g => T(tiers, g)), Is.EqualTo(new[] { "", "", "D", "D", "R", "R D" }));
    }

    [Test]
    public void RestorePoints_KeepTheThreeNewest()
    {
        var all = new[]
        {
            G(1, Day(1), kind: "prerestore"), G(2, Day(2)), G(3, Day(3), kind: "prerestore"),
            G(4, Day(4), kind: "prerestore"), G(5, Day(5)), G(6, Day(6), kind: "prerestore"),
        };
        var tiers = GenerationRetention.Tiers(all, S(2, 0, 0));
        Assert.That(T(tiers, all[0]), Does.Not.Contain("P"));
        foreach (var i in new[] { 2, 3, 5 }) Assert.That(T(tiers, all[i]), Does.Contain("P"));
        Assert.That(T(tiers, all[1]), Is.EqualTo(""));
    }

    [Test]
    public void OneGeneration_CanHaveSeveralTiers()
    {
        var all = new[] { G(1, Day(1)) };
        Assert.That(T(GenerationRetention.Tiers(all, S(2, 2, 2)), all[0]), Is.EqualTo("R H D"));
    }

    [Test]
    public void BurstOfFiftyInOneHour_LeavesTheHourlyAndDailyRepresentatives()
    {
        var all = new List<GenerationInfo> { G(1, "2026-11-01T09:00:00Z") };
        for (var i = 2; i <= 51; i++) all.Add(G(i, $"2026-11-02T20:{i - 2:D2}:00Z"));
        var plan = GenerationRetention.Plan(all, null, Utc("2026-11-03T00:00:00Z"), S(10, 6, 14), 0, null);
        Assert.That(plan.DeleteAfter, Is.EqualTo(all.Where(g => g.Seq >= 3 && g.Seq <= 41).Select(g => g.Id)));
    }

    [Test]
    public void EmptyHoursAndDays_DoNotCount()
    {
        var all = new[] { G(1, "2026-10-01T12:00:00Z"), G(2, "2026-10-30T12:00:00Z"), G(3, "2026-10-30T13:00:00Z") };
        var tiers = GenerationRetention.Tiers(all, S(2, 0, 2));
        Assert.That(T(tiers, all[0]), Is.EqualTo("D"));
        Assert.That(T(tiers, all[1]), Is.EqualTo("R D"));
        Assert.That(GenerationRetention.Plan(all, null, Utc(Day(31)), S(2, 0, 2), 0, null).DeleteAfter, Is.Empty);
    }

    [Test]
    public void RoomOrder_NoTierThenRecentOnlyThenHourlyOnly_OldestFirst_OnlyAsManyAsNeeded()
    {
        var all = new[] { G(1, "2026-11-14T09:00:00Z", 30), G(2, "2026-11-14T11:00:00Z", 30),
                          G(3, "2026-11-14T11:20:00Z", 30), G(4, "2026-11-14T11:40:00Z", 30) };
        var plan = GenerationRetention.Plan(all, 60 * MiB, Utc("2026-11-14T12:00:00Z"), S(3, 2, 0, maxTotal: 128),
            otherBytes: 0, freeBytes: null);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((true, true)));
        Assert.That(plan.DeleteFirst, Is.EqualTo(new[] { all[0].Id, all[2].Id }));
        Assert.That(plan.DeleteAfter, Is.Empty);
    }

    [Test]
    public void BurstOf64MiBGenerationsOver24Hours_LeavesEveryDailyAndRestorePoint()
    {
        var set = new List<GenerationInfo>();
        for (var d = 1; d <= 14; d++) set.Add(G(d, $"2026-10-{d:D2}T00:00:00Z", 64));
        for (var i = 0; i < 3; i++) set.Add(G(15 + i, $"2026-10-14T00:0{i + 1}:00Z", 64, "prerestore"));
        var start = set.Select(g => g.Id).ToList();
        var s = S(10, 6, 14);
        var now = Utc("2026-10-14T00:10:00Z");
        // 143 steps of 10 minutes fill the rest of day 14, so the burst adds no new day to the daily tier.
        for (var step = 0; step < 143; step++, now = now.AddMinutes(10))
        {
            var plan = GenerationRetention.Plan(set, 64 * MiB, now, s, 0, null);
            Assert.That(plan.CanWrite, Is.True);
            set.RemoveAll(g => plan.DeleteFirst.Contains(g.Id));
            if (plan.KeepNext)
            {
                var seq = set.Max(g => g.Seq) + 1;
                set.Add(G(seq, now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), 64));
            }
            set.RemoveAll(g => plan.DeleteAfter.Contains(g.Id));
        }
        Assert.That(start.Except(set.Select(g => g.Id)), Is.Empty);
    }

    [Test]
    public void FloorThatDeletingCannotRestore_DeletesNothing_AndDoesNotKeep()
    {
        var all = Enumerable.Range(1, 4).Select(i => G(i, $"2026-11-14T0{i}:00:00Z")).ToArray();
        var b = 4 * MiB;
        var plan = GenerationRetention.Plan(all, b, Utc("2026-11-14T12:00:00Z"), S(2, 0, 0), 0, 2 * b + 16 * MiB);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((true, false)));
        Assert.That(plan.DeleteFirst, Is.Empty);
        Assert.That(plan.Reason, Is.EqualTo("free space would fall under the floor of 512 MiB"));
    }

    [Test]
    public void NoRoomForTheWrite_NamesRecentAndHourlyUntilItFits_NeverDailyOrRestorePoint()
    {
        var all = new List<GenerationInfo>
        {
            G(1, "2026-10-01T12:00:00Z", kind: "prerestore"), G(2, "2026-10-02T12:00:00Z"),
        };
        for (var i = 3; i <= 8; i++) all.Add(G(i, $"2026-11-14T0{i}:00:00Z"));
        var b = 4 * MiB;
        var s = S(4, 0, 2);
        var plan = GenerationRetention.Plan(all, b, Utc("2026-11-14T12:00:00Z"), s, 0, 2 * b + 16 * MiB - 3 * MiB);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((true, false)));
        Assert.That(plan.DeleteFirst, Has.Count.EqualTo(3));
        var tiers = GenerationRetention.Tiers(all, s);
        foreach (var id in plan.DeleteFirst) Assert.That(tiers[id], Does.Not.Contain("D").And.Not.Contain("P"));
        Assert.That(plan.DeleteFirst, Does.Not.Contain(all[0].Id));
        Assert.That(plan.DeleteFirst, Does.Not.Contain(all[1].Id));
    }

    [Test]
    public void NoRoomEvenThen_CannotWrite_NamesNothing()
    {
        var plan = GenerationRetention.Plan(new List<GenerationInfo>(), 10 * MiB, Utc(Day(1)), S(2, 0, 0), 0, 10 * MiB);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((false, false)));
        Assert.That(plan.DeleteFirst, Is.Empty);
        Assert.That(plan.DeleteAfter, Is.Empty);
        Assert.That(plan.Reason, Is.EqualTo("the data volume has 10 MiB free and the write needs 36 MiB"));
    }

    [Test]
    public void BudgetSmallerThanTheDailyTier_DoesNotKeepNew_DeletesNoDaily()
    {
        var all = Enumerable.Range(1, 3).Select(i => G(i, Day(i), 50)).ToArray();
        var plan = GenerationRetention.Plan(all, 50 * MiB, Utc(Day(5)), S(2, 0, 3, maxTotal: 128), 0, null);
        Assert.That(plan.KeepNext, Is.False);
        Assert.That(plan.DeleteFirst, Is.Empty);
        Assert.That(plan.DeleteAfter, Is.Empty);
        Assert.That(plan.Reason, Is.EqualTo("history/ would exceed its budget of 128 MiB"));
    }

    [Test]
    public void OtherBytes_CountTowardTheBudget()
    {
        var all = new[] { G(1, Day(1), 40) };
        var plan = GenerationRetention.Plan(all, 40 * MiB, Utc(Day(2)), S(2, 0, 2, maxTotal: 128), 60 * MiB, null);
        Assert.That(plan.KeepNext, Is.False);
        Assert.That(plan.Reason, Is.EqualTo("history/ would exceed its budget of 128 MiB"));
    }

    [Test]
    public void OverTheSizeLimit_IsNotKept()
    {
        var plan = GenerationRetention.Plan(new List<GenerationInfo>(), 64 * MiB + 1, Utc(Day(1)), S(2, 0, 0), 0, null);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((true, false)));
        Assert.That(plan.Reason, Is.EqualTo("it is 65 MiB, over the 64 MiB limit"));
    }

    [Test]
    public void ClockJumpsBack_NewGenerationLandsInTheHourItsStampNames()
    {
        var all = new[] { G(1, "2026-11-14T12:00:00Z"), G(2, "2026-11-14T13:00:00Z") };
        var s = S(2, 2, 0);
        var plan = GenerationRetention.Plan(all, MiB, Utc("2026-11-14T12:30:00Z"), s, 0, null);
        Assert.That(plan.KeepNext, Is.True);
        Assert.That(plan.DeleteFirst, Is.Empty);
        Assert.That(plan.DeleteAfter, Is.Empty);
        var withNew = all.Append(G(3, "2026-11-14T12:30:00Z")).ToArray();
        var tiers = GenerationRetention.Tiers(withNew, s);
        Assert.That(withNew.Select(g => T(tiers, g)), Is.EqualTo(new[] { "H", "R H", "R" }));
    }

    [Test]
    public void KeepHourlyAndKeepDailyZero_LeaveOnlyRecentAndRestorePoints()
    {
        var all = new[] { G(1, Day(1)), G(2, Day(2), kind: "prerestore"), G(3, Day(3)), G(4, Day(4)) };
        var tiers = GenerationRetention.Tiers(all, S(2, 0, 0));
        Assert.That(all.Select(g => T(tiers, g)), Is.EqualTo(new[] { "", "P", "R", "R" }));
    }

    [Test]
    public void UnknownFreeSpace_PassesTheDiskRules()
    {
        var plan = GenerationRetention.Plan(new List<GenerationInfo>(), 4 * MiB, Utc(Day(1)), S(2, 0, 0), 0, null);
        Assert.That((plan.CanWrite, plan.KeepNext), Is.EqualTo((true, true)));
    }

    [Test]
    public void Recent_OrdersBySeqNumber_PastSixDigits()
    {
        var all = new[] { G(999998, Day(1)), G(999999, Day(2)), G(1000000, Day(3)) };
        var tiers = GenerationRetention.Tiers(all, S(2, 0, 0));
        Assert.That(all.Select(g => T(tiers, g)), Is.EqualTo(new[] { "", "R", "R" }));
    }
}
