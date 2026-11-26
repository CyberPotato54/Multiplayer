using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ViewRestorePolicyTest
{
    [TestCase(false, false, ViewRestore.NoMap)]
    [TestCase(false, true, ViewRestore.NoMap)]
    [TestCase(true, true, ViewRestore.KeepMap)]
    [TestCase(true, false, ViewRestore.MapRemoved)]
    public void Decide_SeparatesNoMapKeptAndRemoved(bool hadMap, bool stillExists, ViewRestore expected)
    {
        Assert.That(ViewRestorePolicy.Decide(hadMap, stillExists), Is.EqualTo(expected));
    }
}
