using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The driver's "leavecheck via=&lt;verb&gt; count=&lt;n&gt; kinds=&lt;k1,k2|none&gt; text=&lt;t1 | t2&gt;" event: the
/// leave list (item 4 part 2) the client would show at that moment. Each item is [kind name, text].
/// </summary>
public static class LeaveCheckLine
{
    public const string EventName = "leavecheck";

    /// <summary>The event the batch driver writes before it presses the list's Leave anyway.</summary>
    public const string PressName = "leave-anyway";

    /// <summary>The optional argument of `quit-save`: a windowed instance presses the leave list's Leave anyway too (rig round 8,
    /// sitter-refuse: A's quit save stood at the caravan warning). A batch instance presses it without the argument.</summary>
    public const string AnywayArgument = "anyway";

    public static (string Key, string Value)[] Fields(string via, IReadOnlyList<string[]> items)
    {
        var kinds = new List<string>();
        var texts = new List<string>();
        foreach (var item in items)
        {
            if (!kinds.Contains(item[0]))
                kinds.Add(item[0]);
            texts.Add(item[1]);
        }

        var fields = new List<(string Key, string Value)>
        {
            ("via", via),
            ("count", items.Count.ToString(CultureInfo.InvariantCulture)),
            ("kinds", kinds.Count == 0 ? "none" : string.Join(",", kinds))
        };
        if (items.Count > 0)
            fields.Add(("text", string.Join(" | ", texts)));
        return fields.ToArray();
    }
}
