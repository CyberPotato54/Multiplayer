using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class DebugCommandScopePolicyTest
{
    // DebugSync.NodePath joins "label@category" parts with a backslash; the cases below write a slash and Path converts.
    private static string Path(string slashPath) => slashPath.Replace('/', (char)92);

    private static string Action(string label, string? child = null) =>
        Path("Actions@/" + label + "@Map" + (child == null ? "" : "/" + child + "@"));

    // The actions of DebugActionsMapManagement that read Find.CurrentMap and are shown in the world view.
    private static readonly string[] Listed =
    [
        "Add Game Condition...", "Remove Game Condition...", "T: Transfer", "Change Map", "Do Next Gen Step",
        "Regenerate Current Map", "Regenerate Current Map Stepped", "Generate Map With Caves", "Generate Pocket Map...",
        "Force Reform In Current Map",
    ];

    [TestCaseSource(nameof(Listed))]
    public void ListedAction_FromTheWorldViewWithAMap_IsAMapCommand(string label)
    {
        Assert.That(DebugCommandScopePolicy.Decide(Action(label, "Aurora"), senderHasMap: true, worldSelected: true),
            Is.EqualTo(DebugCommandScope.Map));
        Assert.That(DebugCommandScopePolicy.Decide(Action(label), senderHasMap: true, worldSelected: false),
            Is.EqualTo(DebugCommandScope.Map));
    }

    // A global command would run these on the map each receiver views: refused for a sender with no current map.
    [TestCaseSource(nameof(Listed))]
    public void ListedAction_WithNoMap_IsRefused_ExceptAddGameCondition(string label)
    {
        var expected = label == "Add Game Condition..." ? DebugCommandScope.Global : DebugCommandScope.Refuse;
        Assert.That(DebugCommandScopePolicy.Decide(Action(label, "Aurora"), senderHasMap: false, worldSelected: true),
            Is.EqualTo(expected));
        Assert.That(DebugCommandScopePolicy.Decide(Action(label), senderHasMap: false, worldSelected: false),
            Is.EqualTo(expected));
    }

    [Test]
    public void TheRefusalText_AsksForAMap()
    {
        Assert.That(DebugCommandScopeTexts.OpenAMapFirst, Does.StartWith("Open a map first"));
    }

    // Everything else keeps the old rule: global from the world view, else the sender's map (global without one).
    [TestCase("Actions@/Do incident@Incidents", true, true, DebugCommandScope.Global)]
    [TestCase("Actions@/Do incident@Incidents", true, false, DebugCommandScope.Map)]
    [TestCase("Actions@/Do incident@Incidents", false, true, DebugCommandScope.Global)]
    [TestCase("Actions@/Do incident@Incidents", false, false, DebugCommandScope.Global)]
    [TestCase("Actions@/Destroy Map...@Map", true, true, DebugCommandScope.Global)]
    [TestCase("Actions@/Run Map Generator...@Map", true, true, DebugCommandScope.Global)]
    [TestCase("Actions@/Show more actions@More debug actions/Generate Map@Map", true, true, DebugCommandScope.Global)]
    [TestCase(null, true, true, DebugCommandScope.Global)]
    [TestCase("", true, false, DebugCommandScope.Map)]
    public void OtherAction_KeepsTheViewRule(string? slashPath, bool hasMap, bool worldSelected, DebugCommandScope expected)
    {
        var path = slashPath == null ? null : Path(slashPath);
        Assert.That(DebugCommandScopePolicy.Decide(path, hasMap, worldSelected), Is.EqualTo(expected));
    }

    [Test]
    public void OnlyTheSecondPartOfAnActionsPathNamesTheAction()
    {
        // A child with a listed label, or a node of another tab, is not the action.
        Assert.That(DebugCommandScopePolicy.ReadsCurrentMap(Path("Actions@/Do incident@Incidents/Change Map@Map")), Is.False);
        Assert.That(DebugCommandScopePolicy.ReadsCurrentMap(Path("Settings@/Change Map@Map")), Is.False);
        Assert.That(DebugCommandScopePolicy.ReadsCurrentMap("Actions@"), Is.False);
        Assert.That(DebugCommandScopePolicy.ReadsCurrentMap(Path("Actions@/Change Map@General")), Is.False);
    }
}
