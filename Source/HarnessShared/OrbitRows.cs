using System.Globalization;
using System.Linq;
using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rules of the orbit travel row (v0.1.3, ODY-12: while the server does not allow unsafe actions, a launch of pods or a shuttle
/// to a generated location in orbit is refused in the command). A launch that is refused leaves the pod on its pad with its fuel and
/// no flight; one that is not refused consumes the fuel, removes the pod and sends a flight. The read key `launch-state` is the
/// whole picture in one text, so a row keeps it before the launch and compares it after.
/// </summary>
public static class OrbitRows
{
    /// <summary>The reading of `launch-state`: `gone` for a thing that is no spawned pod; else `spawned:<fuel>:<flights>`, the fuel of
    /// the pod's launchable to one place (`none` without a refuelable comp) and the number of flights of the player's pods (the
    /// leaving skyfallers on the maps and the travelling transporters on the world map).</summary>
    public static string StateText(bool spawned, float? fuel, int flights) =>
        !spawned ? "gone"
            : "spawned:" + (fuel.HasValue ? fuel.Value.ToString("F1", CultureInfo.InvariantCulture) : "none") + ":" +
              flights.ToString(CultureInfo.InvariantCulture);

    /// <summary>The words of `orbit-launch` when a forged launch to orbit can be made: `ok`; else the reason, as one token.</summary>
    public const string Ok = "ok", NoPod = "no-pod", NoLaunchable = "no-launchable", NoLocation = "no-location", OutOfRange = "out-of-range";

    /// <summary>The reason a pod cannot launch (the game's own text), as one token for the event and the read: letters and digits
    /// only, other characters (spaces included) become `-`, runs of them one, at most 60 characters.</summary>
    public static string CannotLaunch(string reason)
    {
        var sb = new StringBuilder("cannot-launch:");
        var dash = false;
        foreach (var c in reason ?? "")
        {
            if (char.IsLetterOrDigit(c) && c < 128)
            {
                sb.Append(char.ToLowerInvariant(c));
                dash = false;
            }
            else if (!dash)
            {
                sb.Append('-');
                dash = true;
            }
        }

        var text = sb.ToString().TrimEnd('-');
        if (text.EndsWith(":"))
            text += "unknown";
        return text.Length > 60 ? text.Substring(0, 60).TrimEnd('-') : text;
    }

    /// <summary>`1` when the reading of `orbit-launch` is `ok`, else `0`: a number a row keeps (`*>possible`) and compares with the
    /// count of cancel lines, so a launch that could not be made expects none.</summary>
    public static string PossibleText(string launchText) => launchText == Ok ? "1" : "0";

    /// <summary>The ids of a launch row's place to land, for the doc: the lowest id of a map parent on a space layer that is not a
    /// colony's home. A test pins the word of the rule.</summary>
    public const string TargetRule = "lowest id of a map parent on a space layer that no colony calls home";
}
