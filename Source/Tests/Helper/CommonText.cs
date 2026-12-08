namespace Tests;

/// <summary>
/// The text of Common source files for the tests that compile a client file next to stand-ins: the namespace line, the
/// using lines and the nullable directive are dropped, so the types land in the stand-in compilation as they are written.
/// </summary>
internal static class CommonText
{
    public static string Of(params string[] relativePaths) =>
        string.Join("\n", relativePaths.SelectMany(p => System.IO.File.ReadAllLines(ClientSource.CommonFile(p)))
            .Where(l => !l.StartsWith("namespace ") && !l.StartsWith("using ") && !l.StartsWith("#nullable")));
}

/// <summary>
/// A colony stamp table that a stand-in compilation made (its own copy of the type), driven by reflection with the real
/// table's member names, so a test reads and fills it as it would the real one.
/// </summary>
internal sealed class StubTable(object table)
{
    private System.Reflection.MethodInfo Method(string name) => table.GetType().GetMethod(name)!;

    public int? Get(int colony, string key) => (int?)Method("Get").Invoke(table, [colony, key]);

    public int GetOr(int colony, string key, int fallback) => (int)Method("GetOr").Invoke(table, [colony, key, fallback])!;

    public void Set(int colony, string key, int value) => Method("Set").Invoke(table, [colony, key, value]);

    public int Count => (int)table.GetType().GetProperty("Count")!.GetValue(table)!;
}
