using Multiplayer.Common;

namespace Tests;

// The pure half of the time speed bracket: AsyncWorldTimeComp.PreContext saves the speed the game had installed and
// PostContext puts it back. The wiring is read from the client source in TimeSpeedBracketWiringTest.
[TestFixture]
public class ContextValueStackTest
{
    [Test]
    public void SaveThenRestore_ReturnsTheSavedValue()
    {
        var stack = new ContextValueStack<int>();
        stack.Save(7);

        Assert.That(stack.TryRestore(out var value), Is.True);
        Assert.That(value, Is.EqualTo(7));
        Assert.That(stack.Depth, Is.EqualTo(0));
    }

    [Test]
    public void NestedBrackets_RestoreInReverseOrder()
    {
        var stack = new ContextValueStack<int>();
        stack.Save(1);
        stack.Save(2);

        Assert.That(stack.TryRestore(out var inner), Is.True);
        Assert.That(stack.TryRestore(out var outer), Is.True);
        Assert.That((inner, outer), Is.EqualTo((2, 1)));
    }

    [Test]
    public void RestoreWithoutSave_ReportsFalseAndLeavesNothingBehind()
    {
        var stack = new ContextValueStack<int>();

        Assert.That(stack.TryRestore(out var value), Is.False);
        Assert.That(value, Is.EqualTo(0));
        Assert.That(stack.Depth, Is.EqualTo(0));
    }

    // The sequence of AsyncWorldTimeComp: the game holds the viewed map's speed (1), the world's bracket installs the
    // fastest map's speed (3) for the tick, and the speed afterwards has to be the one before.
    [Test]
    public void PreContextThenPostContext_LeavesTheInstalledSpeedUnchanged()
    {
        var stack = new ContextValueStack<int>();
        var installed = 1;

        stack.Save(installed);
        installed = 3;
        if (stack.TryRestore(out var before)) installed = before;

        Assert.That(installed, Is.EqualTo(1));
    }
}
