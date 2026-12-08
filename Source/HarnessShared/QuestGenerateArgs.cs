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

    /// <summary>The points children of the node, in order: DebugActionsUtility.PointsOptions(extended: false) of 1.6.4871
    /// (Verse/DebugActionsUtility.cs:15-59), the list GenerateQuests' SelectPoints and the points-and-population getter build their
    /// children from (`{points:F0} points`). 600 is not one of them (round 9: qcd1, qcd2 and qcd4 skipped their root for it). A row
    /// that sends quest-generate takes its points from this list (a test pins it).</summary>
    public static readonly IReadOnlyList<int> DebugPointsChildren =
        [35, 70, 100, 150, 200, 350, 500, 700, 1000, 1200, 1500, 2000, 3000, 4000, 5000, 6000, 7000, 8000, 9000, 10000];

    /// <summary>The token of a points child for a plan argument: the label without its space (`500points`).</summary>
    public static string PointsToken(int points) => points + "points";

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

    /// <summary>The text of DevAction.Resolve's refusal for a path that the rebuilt debug tree no longer resolves
    /// ("devaction: the path P does not resolve as a command"). DevActionVerb.Begin throws it before it sends anything.</summary>
    public const string TreeChangedMarker = "does not resolve as a command";

    /// <summary>Whether the message of the inner devaction is the refusal of a path that resolved a moment ago.</summary>
    public static bool IsTreeChange(string? message) =>
        !string.IsNullOrEmpty(message) && message!.IndexOf(TreeChangedMarker, StringComparison.Ordinal) >= 0;

    /// <summary>The path named in that refusal, or ? when the message has no "the path P " part.</summary>
    public static string PathOf(string? message)
    {
        const string head = "the path ";
        if (string.IsNullOrEmpty(message))
            return "?";
        var from = message!.IndexOf(head, StringComparison.Ordinal);
        var to = message.IndexOf(" " + TreeChangedMarker, StringComparison.Ordinal);
        return from < 0 || to < from + head.Length ? "?" : message.Substring(from + head.Length, to - from - head.Length);
    }

    public static string SkipTreeChanged(string root, string path) =>
        $"{root}: the debug tree changed between two builds ({path} no longer resolves), twice: the label's {NotNowMarker} state flips with CanRun, so no quest is made";

    /// <summary>The most roots a sweep may skip for a tree change that it tried twice. An intermittent flip of a root's
    /// `[not now]` label costs a root now and then; more than this is a root that never resolves, which the end check fails.</summary>
    public const int MaxTreeChangeSkips = 2;

    /// <summary>Runs the attempt (resolve the path and send); when it throws the refusal of a changed tree it runs it once
    /// more with a fresh resolve. Returns null when an attempt got through, or the path named by the second refusal. Any
    /// other exception, and a second one that is no tree change, passes through.</summary>
    public static string? SendWithRetry(Action attempt)
    {
        try
        {
            attempt();
            return null;
        }
        catch (InvalidOperationException e) when (IsTreeChange(e.Message))
        {
        }
        try
        {
            attempt();
            return null;
        }
        catch (InvalidOperationException e) when (IsTreeChange(e.Message))
        {
            return PathOf(e.Message);
        }
    }

    /// <summary>expect-generated: at least `min` roots were generated and no more than MaxTreeChangeSkips were skipped for a
    /// tree change that came twice.</summary>
    public static bool GeneratedHolds(int generated, int min, int treeSkips) =>
        generated >= min && treeSkips <= MaxTreeChangeSkips;

    public static string GeneratedText(int generated, int min, int treeSkips) =>
        $"generated {generated}, expected at least {min}; {treeSkips} roots skipped for a tree change, expected at most {MaxTreeChangeSkips}";

    public static string SkipNoShape(string root, string refusal) =>
        $"{root}: no child path of the debug tree resolves to an action ({refusal})";
}
