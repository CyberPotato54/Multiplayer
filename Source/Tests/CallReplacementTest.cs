using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The count guard of the world pawn transpiler (v0.1.3 item A): the call is replaced only when the method holds exactly
/// the expected number of them. Any other number leaves the instructions as they were and reports how many were found, so
/// a game update fails loudly in the log and never skips a tick silently or breaks the world tick.
/// </summary>
[TestFixture]
public class CallReplacementTest
{
    private static readonly string[] Body = { "ldloc", "call:tick", "pop", "ldloc", "ret" };

    private static List<string> Run(string[] body, int expected, out int found) =>
        CallReplacement.Replace(body, i => i == "call:tick", _ => "call:helper", expected, out found);

    [Test]
    public void TheExpectedCount_ReplacesEachCall()
    {
        var result = Run(Body, 1, out var found);

        Assert.That(found, Is.EqualTo(1));
        Assert.That(result, Is.EqualTo(new[] { "ldloc", "call:helper", "pop", "ldloc", "ret" }));
    }

    [Test]
    public void NoCall_ReturnsTheInstructionsUnchanged_AndReportsZero()
    {
        var body = new[] { "ldloc", "ret" };
        var result = Run(body, 1, out var found);

        Assert.That(found, Is.EqualTo(0));
        Assert.That(result, Is.EqualTo(body));
    }

    [Test]
    public void TwoCallsWhereOneIsExpected_ReturnsTheInstructionsUnchanged_AndReportsTwo()
    {
        var body = new[] { "call:tick", "call:tick", "ret" };
        var result = Run(body, 1, out var found);

        Assert.That(found, Is.EqualTo(2));
        Assert.That(result, Is.EqualTo(body));
    }

    [Test]
    public void TheSourceIsNotChanged()
    {
        var copy = (string[])Body.Clone();
        Run(copy, 1, out _);

        Assert.That(copy, Is.EqualTo(Body));
    }
}
