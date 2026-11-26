using System;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The scenario the creation pages show (design-sync 2a step 1). The scenario picked on the Create Faction tab sets
/// the new colony's start: the pages read it for the starting pawns, the possessions and the structure list. The world
/// keeps its own scenario, which the world tick, the incidents, the quests and later map generations read on every
/// client. So the picked scenario is Current.Game.Scenario only while a page call runs: OnGUI and click handlers,
/// which never run inside a tick (TickPatch runs the tick loop in TickManagerUpdate). Each call of the two pages and
/// the Settle button's OpenConfigurationPages opens this scope; nested calls keep it until the outermost ends. A page
/// call never spans a reload, which runs in a long event of its own, so the scope ends in the game it began in.
/// </summary>
public static class CreationScenario
{
    private static readonly ScopedValue<Scenario> Scope = new(
        () => Current.Game?.Scenario,
        scenario =>
        {
            if (Current.Game != null)
                Current.Game.Scenario = scenario;
        });

    private static readonly IDisposable NoScope = new Nothing();

    /// <summary>Opens the scope with the picked scenario. Without a game, or before a scenario is picked, it changes
    /// nothing.</summary>
    public static IDisposable Enter()
    {
        var picked = FactionSidebar.ChosenScenario?.scenario;
        if (Current.Game == null || picked == null)
            return NoScope;
        return Scope.Enter(picked);
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
