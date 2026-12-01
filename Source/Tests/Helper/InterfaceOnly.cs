using System.Text.RegularExpressions;

namespace Tests;

/// <summary>
/// The interface-only guard of the v0.1.2 UI stream. A client file that only draws sends no command, registers no sync
/// method, draws no random number, removes, archives or opens no letter, and writes no tick counter or time speed. The
/// check reads the file's text, so the listed words must not appear in it at all (a comment counts). Each rule is a
/// regular expression so that a word is matched at its edge: an identifier that only ends in the word is not a hit.
/// </summary>
internal static class InterfaceOnly
{
    private const string Counters = "ticksGameInt|TicksGame|mapTicks|worldTicks|disappearAtTick";
    private const string Speeds = "DesiredTimeSpeed|CurTimeSpeed|curTimeSpeed";

    // An assignment of any kind: = (not == and not =>), a compound assignment, or an increment or decrement.
    private const string Assign = @"\s*(=(?![=>])|\+=|-=|\*=|/=|\+\+|--)";

    private static readonly (string Name, Regex Pattern)[] Rules =
    {
        ("a command send", new Regex(@"SendCommand")),
        ("a sync method", new Regex(@"SyncMethod")),
        ("a sync worker", new Regex(@"SyncWorker")),
        ("a random draw", new Regex(@"(?<![A-Za-z0-9_])Rand\.")),
        ("a letter removal", new Regex(@"RemoveLetter")),
        ("a letter open", new Regex(@"OpenLetter|OpenAutomaticLetters")),
        ("a letter receive", new Regex(@"ReceiveLetter")),
        ("an archive write", new Regex(@"Archive\s*\.\s*(Add|Remove)")),
        ("a pause", new Regex(@"Pause\(")),
        ("a time vote", new Regex(@"SendTimeVote")),
        ("a tick counter write", new Regex(@"(?<![A-Za-z0-9_])(" + Counters + ")" + Assign)),
        ("a tick counter step", new Regex(@"(\+\+|--)\s*(\w+\.)*(" + Counters + @")(?![A-Za-z0-9_])")),
        ("a time speed write", new Regex(@"(?<![A-Za-z0-9_])(" + Speeds + ")" + Assign)),
    };

    /// <summary>The names of the forbidden things found in the text, one entry for each hit.</summary>
    public static List<string> Violations(string text) =>
        Rules.SelectMany(r => r.Pattern.Matches(text).Select(m => $"{r.Name}: {m.Value.Trim()}")).ToList();

    public static void AssertClean(string clientRelativePath)
    {
        var text = File.ReadAllText(ClientSource.File(clientRelativePath));
        Assert.That(Violations(text), Is.Empty, $"{clientRelativePath} must stay interface-only");
    }
}
