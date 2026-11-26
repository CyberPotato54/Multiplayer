using Multiplayer.Common;

namespace Tests;

/// <summary>The one place in tests that touches F0's settings entry point for the operations tables.</summary>
public static class OpsToml
{
    /// <summary>
    /// Parses toml as settings.toml with SettingsFile.Read. Ops is null when F0 reported a problem; Problems holds
    /// each reported problem's Render().
    /// </summary>
    public static (OpsSettings? Ops, StandaloneSettings? Tables, List<string> Problems) Read(string toml)
    {
        var read = SettingsFile.Read(toml);
        var problems = new List<string>();
        if (read.Problem != null) problems.Add(read.Problem.Render());
        return problems.Count > 0 ? (null, null, problems) : (read.Tables.Ops, read.Tables, problems);
    }

    /// <summary>Read, then server.standaloneSettings = Tables. Fails the test with the problems on a problem.</summary>
    public static void Apply(MultiplayerServer server, string toml)
    {
        var (_, tables, problems) = Read(toml);
        if (problems.Count > 0) Assert.Fail("settings problems: " + string.Join("; ", problems));
        server.standaloneSettings = tables!;
    }
}
