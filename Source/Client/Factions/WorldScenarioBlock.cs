using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// ODY-10, a colony creation that names no scenario: it gets the world's own scenario (Current.Game.Scenario). The scenario
/// block's reason applies to it when that scenario would give the colony the Gravship arrival (a ship it cannot launch,
/// GRAV-PILOT) or the pursuing mechanoids; only a modified client sends no scenario, the creation pages always send one.
/// The answer reads the scenario's saved parts, the same on every client and for a joiner. The arrival method is a private
/// field of ScenPart_PlayerPawnsArriveMethod with no accessor; if a game update moves it, one error says so and only the
/// pursuing part is judged.
/// </summary>
internal static class WorldScenarioBlock
{
    private static readonly FieldInfo ArriveMethod = AccessTools.Field(typeof(ScenPart_PlayerPawnsArriveMethod), "method");

    private static bool reported;

    internal static bool IsBlocked(Scenario scenario)
    {
        if (scenario == null) return false;

        foreach (var part in scenario.AllParts)
        {
            if (part is ScenPart_PursuingMechanoids) return true;
            if (part is not ScenPart_PlayerPawnsArriveMethod) continue;

            if (ArriveMethod == null)
            {
                if (reported) continue;
                reported = true;
                Log.Error("WorldScenarioBlock: ScenPart_PlayerPawnsArriveMethod has no field method. Was the game changed? " +
                          "A creation that names no scenario is judged by the pursuing mechanoids part only.");
                continue;
            }

            if ((PlayerPawnsArriveMethod)ArriveMethod.GetValue(part) == PlayerPawnsArriveMethod.Gravship) return true;
        }

        return false;
    }
}
