#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.Patches;

/// <summary>What a repair step may read: saved state only, the same on every client that loads the same world.</summary>
public sealed class RepairContext(int worldNow, IReadOnlyList<int> colonies, ColonyStampTable table)
{
    /// <summary>The world clock at the load: the world time comp's worldTicks (the game's own clock without async time).</summary>
    public int WorldNow { get; } = worldNow;

    /// <summary>The real colonies' faction ids, ascending (the spectator and every other faction left out).</summary>
    public IReadOnlyList<int> Colonies { get; } = colonies;

    public ColonyStampTable Table { get; } = table;
}

/// <summary>
/// The one repair of old saved clock state (v0.1.3 DLC clocks), a postfix of Game.LoadGame like IncidentQueueOldSaveClocks.
/// A world saved by 0.1.2 holds stamps on the wrong clock and cooldowns shared by every colony; each task of the plan adds
/// one step to <see cref="Steps"/> with the version it was added in, and a world runs the steps above its saved version
/// (MultiplayerGameComp.colonyClockRules), once: the marker is raised before the first step runs, and the world saves it.
///
/// Why every client gets the same result. The postfix runs in Game.LoadGame, never in a tick or a command, on every client
/// that loads the world: all of them load the same bytes (the world the server holds, or a join point, which every client saves
/// and reloads and which carries the marker already raised, so nothing runs again), and a joiner that loads a world from before
/// the repair runs it on the same bytes and then replays the same commands. A step may read the saved fields, the world clock
/// in <see cref="RepairContext"/>, the real colonies in ascending id order and defs in ordinal order, and nothing the viewer
/// holds (an open window, the local faction, the viewed map), a random number or the wall clock.
///
/// A game with no real colony yet (no player faction exists to own a row) returns before the marker is raised and before any step runs,
/// so a later load of the same world still runs the steps once.
///
/// A step that throws is logged and skipped on the client where it threw; the steps are deterministic, so every client throws in
/// the same place. A later step still runs.
/// </summary>
[HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
public static class ColonyClockRepair
{
    /// <summary>
    /// The steps, in the order they run. Since is the version a step was added in (1, 2, 3, ...); a step's version is higher than
    /// every earlier one's. A task adds one line, for example <c>(1, AnomalyClockRepair.Run)</c>, and the version a new game starts
    /// on and the marker follow from the list.
    /// </summary>
    public static readonly (int Since, Action<RepairContext> Run)[] Steps =
    {
        (1, AnomalyClockRepair.Run),
        (2, PsychicCooldownRepair.Run),
        (3, BossgroupRepair.Run),
        (4, QuestCooldownRepair.Run),
    };

    /// <summary>The version of a world that has run every step. A new game starts on it.</summary>
    public static int Latest => ClockRepairRule.Latest(Steps.Select(s => s.Since).ToList());

    static void Postfix()
    {
        if (Multiplayer.Client == null) return;

        var gameComp = Multiplayer.game?.gameComp;
        var table = Multiplayer.game?.worldComp?.colonyStamps.Table;
        if (gameComp == null || table == null) return;

        var real = PlayerFactions.AllReal().Select(f => f.loadID).ToList();
        if (real.Count == 0) return;

        // Every load: a row of a faction that is not a real colony (a colony that is gone, the spectator) is dropped, from the
        // saved factions, the same on every client. Before any step, so no step sees it.
        var dropped = table.DropColoniesNotIn(real);
        if (dropped > 0)
            Log.Message($"Multiplayer: dropped the colony stamps of {dropped} factions that are not colonies");

        var context = new RepairContext(ClockStamps.WorldClock(), real, table);
        ClockRepairRule.Run(gameComp.colonyClockRules, Steps.Select(s => s.Since).ToList(),
            marker => gameComp.colonyClockRules = marker, index => RunStep(index, context));
    }

    private static void RunStep(int index, RepairContext context)
    {
        try
        {
            Steps[index].Run(context);
        }
        catch (Exception e)
        {
            Log.Error($"Multiplayer: the clock repair step {Steps[index].Since} failed: {e}");
        }
    }
}
