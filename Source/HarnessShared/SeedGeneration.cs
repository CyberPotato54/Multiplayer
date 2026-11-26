using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The world a seed-making run stores (ledger ruling A96 d). The economy runs that make a seed end with a
/// console join point at their last timer, so the world the server saved (server\Saved: world.dat and the maps at the
/// last join point) is the world the facts describe. The server writes state.bin again at every command-log save and
/// at its stop, so state.bin holds the stop tick, later than the last join point: the seed opens at the stop tick and
/// replays the commands since the last join point (the grace). A run whose last join point came before its last timer
/// stores a world that the run played past, and its facts hide what happened after.</summary>
public static class SeedGeneration
{
    /// <summary>The ticks the clients keep playing after the last timer, so the join point at the last timer completes
    /// before they quit. The rig learns the server's timer from a status reply every 10 s, so the join point starts
    /// up to about 1,200 ticks after the mark (measured on the trade seed's stock-read runs at speed 3); 3,000 leaves
    /// two polls of margin.</summary>
    public const int JoinPointGrace = 3000;

    private const string JoinPointDonePrefix = "Join point completed at tick ";

    /// <summary>The economy scenarios whose run stores the seed that later runs start from.</summary>
    public static bool MakesSeed(string scenario) => scenario is "econ-seed-b" or "econ-seed-c";

    /// <summary>The highest tick of the server log lines that say a join point completed (the lines have no time
    /// prefix and an error line does not start with the text); null when there is none.</summary>
    public static int? LastJoinPointTick(IEnumerable<string> lines)
    {
        int? last = null;
        foreach (var line in lines)
        {
            if (!line.StartsWith(JoinPointDonePrefix, StringComparison.Ordinal)) continue;
            var digits = new string(line.Substring(JoinPointDonePrefix.Length).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var tick) &&
                (last == null || tick > last))
                last = tick;
        }

        return last;
    }

    /// <summary>A text when the stored world is not the seed's world, else null. The last completed join point must be
    /// at or after the run's last timer, and the stored tick (state.bin, the server's stop tick) at or after that join
    /// point: the server rewrites state.bin at every command-log save and at its stop, so it is later than the last
    /// join point whenever the clients played on after it.</summary>
    public static string? Refusal(int lastTimer, int? storedTick, int? lastJoinPointTick)
    {
        if (storedTick == null)
            return "Saved/state.bin is missing or unreadable: the run stored no world the facts could describe";
        if (lastJoinPointTick == null)
            return "the server log holds no completed join point: the run stored no world the facts could describe";
        if (lastJoinPointTick < lastTimer)
            return $"the last join point completed at tick {lastJoinPointTick}, before the run's last timer " +
                   $"{lastTimer}: the facts were read from a world stored before the run ended, so the seed would " +
                   "start later than its facts; run it again";
        if (storedTick < lastJoinPointTick)
            return $"the stored world is at tick {storedTick} but the last join point completed at tick " +
                   $"{lastJoinPointTick}: the facts are not read from the seed's world";
        return null;
    }
}
