using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ReconnectPolicyTest
{
    private static readonly Dictionary<MpDisconnectReason, ReconnectAdvice> Expected = new()
    {
        [MpDisconnectReason.NetFailed] = ReconnectAdvice.Auto,
        [MpDisconnectReason.ConnectingFailed] = ReconnectAdvice.Auto,
        [MpDisconnectReason.ServerClosed] = ReconnectAdvice.Auto,
        [MpDisconnectReason.ServerStarting] = ReconnectAdvice.Auto,
        [MpDisconnectReason.Throttled] = ReconnectAdvice.Auto,
        [MpDisconnectReason.ServerFull] = ReconnectAdvice.Auto,
        [MpDisconnectReason.UsernameAlreadyOnline] = ReconnectAdvice.None,
        [MpDisconnectReason.Generic] = ReconnectAdvice.Manual,
        [MpDisconnectReason.ServerPacketRead] = ReconnectAdvice.Manual,
        [MpDisconnectReason.StateException] = ReconnectAdvice.Manual,
        [MpDisconnectReason.BadGamePassword] = ReconnectAdvice.None,
        [MpDisconnectReason.Kick] = ReconnectAdvice.None,
        [MpDisconnectReason.Protocol] = ReconnectAdvice.None,
        [MpDisconnectReason.UsernameLength] = ReconnectAdvice.None,
        [MpDisconnectReason.UsernameChars] = ReconnectAdvice.None,
        [MpDisconnectReason.GenericKeyed] = ReconnectAdvice.None,
        [MpDisconnectReason.BootstrapCompleted] = ReconnectAdvice.None,
        [MpDisconnectReason.ClientLeft] = ReconnectAdvice.None,
        [MpDisconnectReason.Internal] = ReconnectAdvice.None,
    };

    [Test]
    public void EveryReasonHasARow()
    {
        foreach (var reason in Enum.GetValues<MpDisconnectReason>())
        {
            Assert.That(Expected.ContainsKey(reason), Is.True, $"{reason} has no row");
            Assert.That(ReconnectPolicy.Advise(reason, true, false, true, true), Is.EqualTo(Expected[reason]), reason.ToString());
        }
    }

    [Test]
    public void NotStandalone_IsNoneForAll()
    {
        foreach (var reason in Enum.GetValues<MpDisconnectReason>())
            foreach (var inSequence in new[] { false, true })
                Assert.That(ReconnectPolicy.Advise(reason, false, inSequence, true, true), Is.EqualTo(ReconnectAdvice.None), reason.ToString());
    }

    [Test]
    public void AutoOff_TurnsAutoIntoManual()
    {
        foreach (var reason in Enum.GetValues<MpDisconnectReason>())
        {
            var on = ReconnectPolicy.Advise(reason, true, true, true, true);
            var off = ReconnectPolicy.Advise(reason, true, true, true, false);
            Assert.That(off, Is.EqualTo(on == ReconnectAdvice.Auto ? ReconnectAdvice.Manual : on), reason.ToString());
        }
    }

    [Test]
    public void UsernameAlreadyOnline_IsAutoOnlyInASequence()
    {
        Assert.That(ReconnectPolicy.Advise(MpDisconnectReason.UsernameAlreadyOnline, true, false, true, true), Is.EqualTo(ReconnectAdvice.None));
        Assert.That(ReconnectPolicy.Advise(MpDisconnectReason.UsernameAlreadyOnline, true, true, false, true), Is.EqualTo(ReconnectAdvice.Auto));
    }

    [Test]
    public void FirstConnect_IsManual() =>
        Assert.That(ReconnectPolicy.Advise(MpDisconnectReason.NetFailed, true, false, false, true), Is.EqualTo(ReconnectAdvice.Manual));

    [Test]
    public void Delays()
    {
        double[] bases = { 5, 10, 20, 40, 60, 60 };
        for (var step = 0; step < bases.Length; step++)
        {
            foreach (var jitter in new[] { 0, 0.5, 0.999 })
            {
                var d = ReconnectPolicy.DelaySeconds(step, MpDisconnectReason.NetFailed, jitter);
                Assert.That(d, Is.InRange(bases[step] * 0.8 - 1e-9, bases[step] * 1.2 + 1e-9));
            }
            Assert.That(ReconnectPolicy.DelaySeconds(step, MpDisconnectReason.NetFailed, 0.5), Is.EqualTo(bases[step]).Within(1e-9));
        }
        // M5 of the hardening review (P3 T15 minor 4): a negative step is clamped to the first.
        Assert.That(ReconnectPolicy.DelaySeconds(-3, MpDisconnectReason.NetFailed, 0.5), Is.EqualTo(5).Within(1e-9));
    }

    [Test]
    public void Throttled_IsThreeToFive_AndDoesNotAdvance()
    {
        foreach (var reason in new[] { MpDisconnectReason.Throttled, MpDisconnectReason.UsernameAlreadyOnline })
        {
            Assert.That(ReconnectPolicy.AdvancesBackoff(reason), Is.False);
            foreach (var jitter in new[] { 0, 0.5, 0.999 })
                Assert.That(ReconnectPolicy.DelaySeconds(3, reason, jitter), Is.InRange(3.0, 5.0));
        }
        Assert.That(ReconnectPolicy.AdvancesBackoff(MpDisconnectReason.NetFailed), Is.True);
    }

    [Test]
    public void GivesUp_AtTheBudgetAndAt40Attempts()
    {
        Assert.That(ReconnectPolicy.GivesUp(0, 0, 15), Is.False);
        Assert.That(ReconnectPolicy.GivesUp(39, 899, 15), Is.False);
        Assert.That(ReconnectPolicy.GivesUp(40, 0, 15), Is.True);
        Assert.That(ReconnectPolicy.GivesUp(1, 900, 15), Is.True);
    }
}
