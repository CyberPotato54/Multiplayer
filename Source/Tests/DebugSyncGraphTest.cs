using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// HOLD3 desync (Q-report 9.1). A synced debug command used to keep the debug graph that an earlier command (or the
// Debug window) had built, so the child getter of a path node ran its test run (QuestScriptDef.CanRun, which draws map
// random numbers) only on the PCs that had not built the node before. RecreateGraphAndGetNode builds a fresh graph in
// every command, so every PC runs the same child getters at the same point of the command.
[TestFixture]
public class DebugSyncGraphTest
{
    private const string File = "Debug/DebugSync.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void EveryCommand_BuildsAFreshDebugGraph()
    {
        var method = ClientSource.Method(File, "DebugSync", "RecreateGraphAndGetNode");
        var statements = method.Body!.Statements;

        Assert.That(Squash(statements[0].ToString()), Is.EqualTo("Multiplayer.game.rootDebugActionNode=null;"));
        // The reset comes first, so the setup that follows it builds the graph anew.
        Assert.That(statements.Skip(1).Select(s => Squash(s.ToString())), Does.Contain("TrySetupNodeGraph();"));
    }
}
