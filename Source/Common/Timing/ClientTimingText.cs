using System.Globalization;
using System.Text;

namespace Multiplayer.Common;

/// <summary>Formats the client lines L511 to L513.</summary>
public static class ClientTimingText
{
    private const double Mib = 1048576.0;

    /// <summary>L511 when role is null, L512 when role is "issuer" or "other".</summary>
    public static string Phases(string what, int timer, string? role, PhaseTimes times, long worldBytes,
        long heapBeforeBytes, long heapAfterBytes)
    {
        var sb = new StringBuilder("MpTiming ");
        sb.Append(what).Append(" at timer ").Append(timer.ToString(CultureInfo.InvariantCulture));
        if (role != null) sb.Append(" (").Append(role).Append(')');
        sb.Append(": ");

        var first = true;
        foreach (var p in times.Phases)
        {
            if (!first) sb.Append(", ");
            first = false;
            sb.Append(p.Key).Append(' ').Append(TimingClock.WholeMs(p.Value)).Append(" ms");
        }

        sb.Append("; total ").Append(TimingClock.WholeMs(times.TotalMs)).Append(" ms; world bytes ")
            .Append(worldBytes.ToString(CultureInfo.InvariantCulture))
            .Append("; heap ").Append(TimingClock.WholeMs(heapBeforeBytes / Mib))
            .Append(" to ").Append(TimingClock.WholeMs(heapAfterBytes / Mib)).Append(" MiB.");
        return sb.ToString();
    }

    /// <summary>L513.</summary>
    public static string Upload(int timer, long rawBytes, long compressedBytes, double ms) =>
        $"MpTiming join point upload for timer {timer.ToString(CultureInfo.InvariantCulture)}: bytes " +
        $"{rawBytes.ToString(CultureInfo.InvariantCulture)} compressed to " +
        $"{compressedBytes.ToString(CultureInfo.InvariantCulture)} in {TimingClock.WholeMs(ms)} ms on a pool thread.";
}
