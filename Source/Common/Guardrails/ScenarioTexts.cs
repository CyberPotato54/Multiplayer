namespace Multiplayer.Common;

/// <summary>
/// The texts of the scenario guard (ODY-10), as literal English. The tooltip of the greyed entry and the message of the
/// refused creation command are one text, so a player who meets either reads the same reason.
/// </summary>
public static class ScenarioTexts
{
    /// <summary>The tooltip of The Gravship while it is blocked, and the message of a creation command that names it.</summary>
    public const string GravshipBlocked =
        "The Gravship cannot be picked for a new colony yet: its gravship launch is greyed out in multiplayer, so the colony " +
        "could not leave its first map. The server owner can allow it for testing.";

    /// <summary>The tooltip of The Gravship when the server allows unsafe actions.</summary>
    public const string GravshipWarning = "The Gravship: its launch is not proven safe in multiplayer.";

    /// <summary>The tooltip of The Anomaly, as it read before it was keyed on the def.</summary>
    public const string AnomalyWarning =
        "Only the starting colony will have the monolith. It will be located on the starting colony\u2019s tile, so keep that in mind if you plan to play this scenario.";

    /// <summary>The tooltip of a listed scenario for its kind, or null for none.</summary>
    public static string? TooltipOf(string? defName, ScenarioKind kind)
    {
        if (kind == ScenarioKind.Blocked) return GravshipBlocked;
        if (kind != ScenarioKind.Warn) return null;
        return defName == ScenarioGuard.TheGravship ? GravshipWarning : AnomalyWarning;
    }

    /// <summary>The log line of a creation command that names no scenario and was refused for the world's scenario.</summary>
    public const string RefusedNoScenarioLog =
        "Colony creation was refused: it names no scenario, and the world's scenario has the Gravship arrival or the pursuing mechanoids, " +
        "which are not allowed while the server does not allow unsafe actions.";

    /// <summary>The log line of a creation command that was refused for its scenario.</summary>
    public static string RefusedLog(string defName) =>
        "Colony creation was refused: the scenario " + defName + " is not allowed while the server does not allow unsafe actions.";
}
