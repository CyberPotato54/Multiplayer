namespace Multiplayer.Harness.Shared;

/// <summary>The labels of the game's debug tree that the driver looks for. RimWorld 1.6 builds a debug action's label
/// from its method name with GenText.SplitCamelCase and a trailing "...", so the spawn tool reads "Spawn Pawn...".</summary>
public static class DebugLabels
{
    /// <summary>True for the label of the spawn-pawn tool: "Spawn Pawn..." in any case, but not the lifestage
    /// variant.</summary>
    public static bool IsSpawnPawn(string? label) =>
        label != null && label.StartsWith("Spawn pawn", StringComparison.OrdinalIgnoreCase) &&
        label.IndexOf("lifestage", StringComparison.OrdinalIgnoreCase) < 0;

    /// <summary>True when the label, without spaces and in lower case, is exactly the normalized text. A prefix never
    /// matches: "Generate Map With Caves" is not "Generate Map".</summary>
    public static bool IsAction(string? label, string normalized) =>
        label != null && label.Replace(" ", "").ToLowerInvariant() == normalized;

    /// <summary>The normalized label of the Map tab's "Add Game Condition..." (DebugActionsMapManagement.AddGameCondition,
    /// a node that returns its children, so 1.6 appends "...").</summary>
    public const string AddGameCondition = "addgamecondition...";

    /// <summary>True when the ticks are a duration child of "Add Game Condition..." under a condition def: 2,500 to
    /// 60,000 in steps of 2,500.</summary>
    public static bool IsConditionDuration(int ticks) =>
        ticks >= ConditionStep && ticks <= ConditionMost && ticks % ConditionStep == 0;

    private const int ConditionStep = 2500, ConditionMost = 60000;

    /// <summary>True for the Destroy map lister's option of the map. Map.ToString is "Map-" and the id, with
    /// "-PlayerHome" after it for a home map of the faction the lister is built for, so the label is the prefix, or the
    /// prefix and a hyphen, a space or a bracket. The hyphen keeps Map-1 from matching Map-16-PlayerHome.</summary>
    public static bool IsMapOption(string? label, int mapId)
    {
        if (label == null)
            return false;
        var prefix = "Map-" + mapId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return label == prefix || label.StartsWith(prefix + "-", StringComparison.Ordinal) ||
               label.StartsWith(prefix + " ", StringComparison.Ordinal) ||
               label.StartsWith(prefix + "(", StringComparison.Ordinal);
    }

    /// <summary>The label without spaces, in lower case, and without one trailing " [...]" group. "Generate quest"
    /// builds its points children with a " [not now]" suffix in the label field itself (DebugActionsQuests, from
    /// CanRun), and a labelGetter may add " [NO]"; a plan token cannot hold either.</summary>
    public static string Normalize(string label)
    {
        var text = label;
        if (text.EndsWith("]", StringComparison.Ordinal))
        {
            var open = text.LastIndexOf(" [", StringComparison.Ordinal);
            if (open >= 0)
                text = text.Substring(0, open);
        }
        return text.Replace(" ", "").ToLowerInvariant();
    }

    /// <summary>True when the child's label and the plan token are equal once both are normalized. A prefix never
    /// matches: "15 days" is not "1day".</summary>
    public static bool ChildMatches(string? label, string token) =>
        label != null && Normalize(label) == Normalize(token);

    private const string Ellipsis = "...";

    /// <summary>The prefix 1.6 puts before the label of every map, pawn and world tool (DebugTabMenu_Actions
    /// .GenerateCacheForMethod), as in "T: Kidnap colonist".</summary>
    public const string ToolPrefix = "T: ";

    /// <summary>IsAction that also accepts the label with or without its trailing "..." and with or without the tool
    /// prefix "T: ". Nothing else is loose: a prefix of the label still never matches.</summary>
    public static bool IsActionLoose(string? label, string normalized)
    {
        if (label == null)
            return false;
        if (MatchesWithEllipsis(label, normalized))
            return true;
        return label.StartsWith(ToolPrefix, StringComparison.Ordinal) &&
               MatchesWithEllipsis(label.Substring(ToolPrefix.Length), normalized);
    }

    private static bool MatchesWithEllipsis(string label, string normalized) =>
        IsAction(label, normalized) || IsAction(label, normalized + Ellipsis) ||
        normalized.EndsWith(Ellipsis, StringComparison.Ordinal) &&
        IsAction(label, normalized.Substring(0, normalized.Length - Ellipsis.Length));
}
