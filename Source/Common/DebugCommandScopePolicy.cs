using System;

namespace Multiplayer.Common;

/// <summary>How a synced debug tree action is sent: as a command of the sender's map, or as a global command.</summary>
public enum DebugCommandScope
{
    /// <summary>A map command with the sender's current map: every PC runs it with that map as Find.CurrentMap.</summary>
    Map,

    /// <summary>A global command: no map index is set, so every PC runs it with its own view.</summary>
    Global,

    /// <summary>Not sent: the sender has no current map and the action acts on the map the PC views.</summary>
    Refuse,
}

/// <summary>
/// The scope rule of MpDebugAction. A global debug command never sets the map index, so an action that reads
/// Find.CurrentMap reads each PC's own view. These actions (decompile of 1.6.4871, DebugActionsMapManagement.cs, all
/// of them allowed in the state Playing, so the world view shows them) did that from a sender in the world view:
/// Add Game Condition and Remove Game Condition (the sender's current map, the world only without one), Transfer,
/// Change Map, Do Next Gen Step, Regenerate Current Map (and Stepped), Generate Map With Caves, Generate Pocket Map and
/// Force Reform In Current Map. A PC that views another map, or none, then ran the action on that view and the PCs
/// diverged. A sender that has a current map sends these as a map command with it, so the command reproduces what
/// vanilla does on the sender. A sender with no current map is refused for all of them but Add Game Condition (a global
/// command would run them on the map each receiver views, destroying or regenerating another player's map). Add Game
/// Condition stays global there: DebugSync.HandleCmd runs a global command of a listed action with the map index pinned
/// to -1 on every PC, so Find.CurrentMap is null everywhere and the condition goes to the world on every PC, as the
/// sender's vanilla does. Everything else keeps the old rule: global
/// from the world view, else the sender's current map (global without one).
/// </summary>
public static class DebugCommandScopePolicy
{
    // The backslash that DebugSync.NodePath joins the parts with.
    private const char Separator = (char)92;

    // The label and category of the action's node, the second part of its path: "label@category". The label is the method
    // name split by GenText.SplitCamelCase, with "..." when the action returns child nodes and "T: " for a map tool.
    private static readonly string[] ViewReadingActions =
    [
        "Add Game Condition...@Map",
        "Remove Game Condition...@Map",
        "T: Transfer@Map",
        "Change Map@Map",
        "Do Next Gen Step@Map",
        "Regenerate Current Map@Map",
        "Regenerate Current Map Stepped@Map",
        "Generate Map With Caves@Map",
        "Generate Pocket Map...@Map",
        "Force Reform In Current Map@Map",
    ];

    /// <summary>True when the node path (DebugSync.NodePath: parts "label@category" joined by a backslash, the tab's node
    /// "Actions@" first) is an action of the debug tab "Actions" that reads the PC's current map.</summary>
    public static bool ReadsCurrentMap(string? nodePath)
    {
        if (string.IsNullOrEmpty(nodePath)) return false;
        var parts = nodePath.Split(Separator);
        return parts.Length >= 2 && parts[0].StartsWith("Actions@", StringComparison.Ordinal) &&
               Array.IndexOf(ViewReadingActions, parts[1]) >= 0;
    }

    /// <summary>The one listed action that a sender with no current map may still send, as a global command.</summary>
    public static bool AddsToTheWorldWithoutAMap(string? nodePath) =>
        ReadsCurrentMap(nodePath) && nodePath!.Split(Separator)[1] == "Add Game Condition...@Map";

    public static DebugCommandScope Decide(string? nodePath, bool senderHasMap, bool worldSelected)
    {
        if (ReadsCurrentMap(nodePath))
        {
            if (senderHasMap) return DebugCommandScope.Map;
            return AddsToTheWorldWithoutAMap(nodePath) ? DebugCommandScope.Global : DebugCommandScope.Refuse;
        }
        if (worldSelected) return DebugCommandScope.Global;
        return senderHasMap ? DebugCommandScope.Map : DebugCommandScope.Global;
    }
}
