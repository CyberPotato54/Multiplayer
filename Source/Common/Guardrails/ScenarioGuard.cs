namespace Multiplayer.Common;

/// <summary>How the scenario list and the colony creation command treat one scenario.</summary>
public enum ScenarioKind
{
    /// <summary>Nothing special: the scenario is listed and can be picked.</summary>
    None,

    /// <summary>Listed in red with a warning, and can be picked.</summary>
    Warn,

    /// <summary>Listed in red with a reason, cannot be picked, and the creation command refuses it.</summary>
    Blocked,
}

/// <summary>
/// The rule for the scenario a new colony starts from (ODY-10). The key is the ScenarioDef's defName, never the scenario's
/// translated name. The Gravship's whole point is to fly the ship away from mechanoids, and the launch is greyed out in
/// multiplayer (GRAV-PILOT), so a colony that starts from it cannot leave its first map: it is blocked while the server
/// does not allow unsafe actions. The Anomaly keeps its warning. The flag is the one the world holds equally on every PC,
/// so the list and the creation command reach the same verdict.
/// </summary>
public static class ScenarioGuard
{
    public const string TheAnomaly = "TheAnomaly";

    public const string TheGravship = "TheGravship";

    public static ScenarioKind Kind(string? defName, bool allowed)
    {
        if (defName == TheGravship) return allowed ? ScenarioKind.Warn : ScenarioKind.Blocked;
        if (defName == TheAnomaly) return ScenarioKind.Warn;
        return ScenarioKind.None;
    }

    /// <summary>
    /// Whether the colony creation command refuses this scenario. A command that names no scenario (null) uses the world's
    /// own scenario (Current.Game.Scenario), the first colony's. Only a modified client sends none (the page's pick starts
    /// at Crashlanded). The block's reason applies to it when that scenario carries the Gravship arrival method or the
    /// pursuing mechanoids part (<paramref name="worldScenarioBlocked"/>, WorldScenarioBlock in the client): the colony would
    /// get a ship it cannot launch (GRAV-PILOT). It is then refused, while the flag is off, with the text of the named case;
    /// otherwise a creation with no scenario is allowed. A named scenario is judged by its def alone.
    /// </summary>
    public static bool Refuses(string? defName, bool allowed, bool worldScenarioBlocked = false) =>
        defName == null ? !allowed && worldScenarioBlocked : Kind(defName, allowed) == ScenarioKind.Blocked;

    /// <summary>
    /// The pick to keep: the fallback when the picked scenario is blocked now, else the pick itself (null stays null).
    /// The sidebar applies it at every read, so a blocked scenario is not kept after the flag turns off.
    /// </summary>
    public static string? Effective(string? chosen, bool allowed, string? fallback) => Refuses(chosen, allowed) ? fallback : chosen;
}
