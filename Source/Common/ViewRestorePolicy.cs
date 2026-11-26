namespace Multiplayer.Common;

/// <summary>What the client restores as the viewed map after a command ran in the context of another map.</summary>
public enum ViewRestore
{
    /// <summary>The player viewed no map before the command: the index goes back to -1 and the render mode to planet,
    /// and the property is not called.</summary>
    NoMap,

    /// <summary>The viewed map is still there: the index goes back to that map.</summary>
    KeepMap,

    /// <summary>The viewed map was removed by the command: fall back to the first map, or to none, in planet
    /// view.</summary>
    MapRemoved,
}

/// <summary>
/// The three-way decision behind AsyncTimeComp.TrySetCurrentMap as a pure rule. A command runs with the game's current
/// map index set to the command's map, so the view has to be put back afterwards. A CurrentMap property set made
/// while the index still points at the command's map makes MapSwitchPatch report that map as the previous one, which
/// is a view change (a PlayerCount command) that the player never made.
/// </summary>
public static class ViewRestorePolicy
{
    public static ViewRestore Decide(bool hadMapBeforeCommand, bool mapStillExists)
    {
        if (!hadMapBeforeCommand) return ViewRestore.NoMap;
        return mapStillExists ? ViewRestore.KeepMap : ViewRestore.MapRemoved;
    }
}
