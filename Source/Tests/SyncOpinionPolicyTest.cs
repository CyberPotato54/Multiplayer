using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SyncOpinionPolicyTest
{
    [TestCase(false, true, false, false, ExpectedResult = true)]
    [TestCase(false, false, true, false, ExpectedResult = true)]
    [TestCase(false, false, false, true, ExpectedResult = true)]
    [TestCase(false, false, false, false, ExpectedResult = false)]
    [TestCase(true, true, false, false, ExpectedResult = false)]
    [TestCase(true, false, false, true, ExpectedResult = false)]
    public bool ShouldSend(bool simulating, bool hosting, bool arbiter, bool connectedToStandalone) =>
        SyncOpinionPolicy.ShouldSend(simulating, hosting, arbiter, connectedToStandalone);

    // Every combination. Off a standalone server (hosted games) the rule must be the one ConstantTicker used before the
    // standalone change: !Simulating && (LocalServer != null || arbiterInstance). On a standalone server every client
    // that is not simulating sends.
    [Test]
    public void EveryCombination_MatchesTheHostedFormulaOffStandalone_AndSendsWhenNotSimulatingOnStandalone()
    {
        foreach (var simulating in new[] { false, true })
        foreach (var hosting in new[] { false, true })
        foreach (var arbiter in new[] { false, true })
        foreach (var standalone in new[] { false, true })
        {
            var expected = standalone ? !simulating : !simulating && (hosting || arbiter);
            Assert.That(SyncOpinionPolicy.ShouldSend(simulating, hosting, arbiter, standalone), Is.EqualTo(expected),
                $"simulating={simulating} hosting={hosting} arbiter={arbiter} standalone={standalone}");
        }
    }
}
