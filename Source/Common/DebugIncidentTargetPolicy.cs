namespace Multiplayer.Common;

/// <summary>What a synced "Do incident" family debug command fires at.</summary>
public enum DebugIncidentTarget
{
    /// <summary>The command's map.</summary>
    Map,

    /// <summary>The world object the command rebuilt as the selection (a global command).</summary>
    SelectedWorldObject,

    /// <summary>The world (a global command with no selected world object).</summary>
    World,
}

/// <summary>
/// The target rule behind the prefix on vanilla's DebugActionsIncidents.GetTarget while a synced debug command runs.
/// Vanilla reads the executing PC's view there (WorldSelected, CurrentMap), so a PC that views the world, or has no
/// map yet, fired the incident at the world where the sender fired it at a map, and the PCs diverged. The sender's
/// view is already in the command: a map id for a map command, Global otherwise, and the selection the command
/// rebuilds on every PC.
/// </summary>
public static class DebugIncidentTargetPolicy
{
    public static DebugIncidentTarget Decide(bool mapCommand, bool selectedWorldObjectIsTarget)
    {
        if (mapCommand) return DebugIncidentTarget.Map;
        return selectedWorldObjectIsTarget ? DebugIncidentTarget.SelectedWorldObject : DebugIncidentTarget.World;
    }
}
