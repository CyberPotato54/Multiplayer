using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>harness.toml's phaseScale (1 to 5, Rig B uses 5) reaches each game process as -mpphasescale=N. The driver
/// multiplies every verb's LimitSeconds by it, so a slow PC gives a join-faction its 600 s and not 120. Without the argument
/// the scale is 1 (older plans, local runs).</summary>
public static class PhaseScale
{
    public const string Arg = "mpphasescale";
    public const double Min = 1.0, Max = 5.0;

    /// <summary>The command line argument for the scale, or null at the default 1.</summary>
    public static string? ArgFor(double scale) =>
        scale == 1.0 ? null : "-" + Arg + "=" + scale.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The scale in the argument's text; 1 when it is absent, no number or outside 1 to 5.</summary>
    public static double Parse(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= Min && value <= Max
            ? value
            : 1.0;

    public static float Limit(float seconds, double scale) => (float)(seconds * scale);
}
