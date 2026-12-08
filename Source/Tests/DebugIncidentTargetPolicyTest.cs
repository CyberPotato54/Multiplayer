using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class DebugIncidentTargetPolicyTest
{
    // The target of a synced "Do incident" family command comes from the command (its map, the world object the
    // command rebuilt as the selection, else the world), never from the executing PC's view.
    [TestCase(true, false, DebugIncidentTarget.Map)]
    [TestCase(true, true, DebugIncidentTarget.Map)]
    [TestCase(false, true, DebugIncidentTarget.SelectedWorldObject)]
    [TestCase(false, false, DebugIncidentTarget.World)]
    public void Decide_UsesOnlyTheCommand(bool mapCommand, bool selectedWorldObject, DebugIncidentTarget expected)
    {
        Assert.That(DebugIncidentTargetPolicy.Decide(mapCommand, selectedWorldObject), Is.EqualTo(expected));
    }
}
