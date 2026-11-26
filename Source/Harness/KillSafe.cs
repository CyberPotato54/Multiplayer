using System.Globalization;
using System.Text.RegularExpressions;

namespace Multiplayer.Harness;

/// Whether the rig may kill the server in an empty gap (solo plan, Task 7; S1 G54: a killed server keeps only its last
/// command log write, so a kill must lose no command).
public static class KillSafe
{
    private static readonly Regex Saved = new(@"Saved the command log \((?<trigger>[^)]*)\) at tick (?<tick>\d+)\.",
        RegexOptions.CultureInvariant);

    private const string LastPlayerLeft = "last player left";

    /// The trigger and the tick of the server's last "Saved the command log" line; lines of other kinds are ignored.
    /// Null when the server wrote none.
    public static (string Trigger, int Tick)? LastSaved(IReadOnlyList<string> serverLines)
    {
        for (var i = serverLines.Count - 1; i >= 0; i--)
        {
            var m = Saved.Match(serverLines[i]);
            if (!m.Success) continue;
            if (!int.TryParse(m.Groups["tick"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tick))
                continue;
            return (m.Groups["trigger"].Value, tick);
        }

        return null;
    }

    /// True when the server's last "Saved the command log" line reads "(last player left) at tick T." with T equal to
    /// lastClock, the rig's last polled clock value, so a kill loses no command. The Timing line that follows the
    /// save is ignored.
    public static bool Check(IReadOnlyList<string> serverLines, int lastClock) =>
        LastSaved(serverLines) is { } saved && saved.Trigger == LastPlayerLeft && saved.Tick == lastClock;
}
