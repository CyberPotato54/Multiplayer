using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The children that the "Generate quest" debug node of 1.6 asks for, in the order a plan may need them (DebugActionsQuests.
/// GenerateQuests): a root that is affected by points has a points child ("500 points", with " [not now]" in the label
/// when CanRun is false there), one that is affected by population has a population child ("*Don't set", "1 colony
/// population" ...), one that is both has the points child and then the population child, and a root that is neither is
/// an action itself. quest-generate tries these shapes and sends the first that resolves to an action.
/// </summary>
public static class QuestGenerateArgs
{
    public const string DontSet = "*Don't set";

    /// <summary>The marker the debug tree puts in the label of an entry that CanRun refuses.</summary>
    public const string NotNowMarker = "[not now]";

    /// <summary>The child token lists after the node "Generate quest...", most specific first.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Candidates(string root, string points) =>
    [
        [root, points],
        [root, points, DontSet],
        [root, DontSet],
        [root],
    ];

    /// <summary>The highest id of the quests of a root that are open, or -1 for none: the read verbs take that quest, the
    /// one the last generation made.</summary>
    public static int NewestId(IReadOnlyList<int> ids) => ids.Count == 0 ? -1 : ids.Max();

    /// <summary>Whether one of the labels on the chosen path says that the quest cannot run now.</summary>
    public static bool NotNow(IEnumerable<string> labels) =>
        labels.Any(l => l != null && l.IndexOf(NotNowMarker, StringComparison.Ordinal) >= 0);

    public static string SkipNotNow(string root, string labels) =>
        $"{root}: the debug tree marks it {NotNowMarker} ({labels}): CanRun is false for this map and difficulty, so no quest is made";

    public static string SkipNoShape(string root, string refusal) =>
        $"{root}: no child path of the debug tree resolves to an action ({refusal})";
}
