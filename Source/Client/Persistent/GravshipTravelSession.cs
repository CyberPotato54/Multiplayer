using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Multiplayer.API;
using Multiplayer.Client.Patches;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Persistent;

public class GravshipTravelSession : Session
{
    public override Map Map => map;
    public PlanetTile InitialTile;

    /// <summary>
    /// True while the launch waits before takeoff: the pre-launch confirmation or the tile picker opened this session and
    /// InitiateTakeoff has not run at its tile (GravshipTravelUtils.TakeoffBeganAt). A session that an arrival opens at
    /// the destination is never before takeoff. Only code that runs in a command or the tick sets it, so every client
    /// holds the same value.
    /// </summary>
    public bool BeforeTakeoff;

    /// <summary>
    /// True while the launch waits at the pre-launch confirmation: GravshipUtility.PreLaunchConfirmation opened this
    /// session in the map tick and its confirm has not opened the tile picker at this tile
    /// (GravshipTravelUtils.PreLaunchConfirmedAt). The dialog's Cancel closes the sessions that hold it
    /// (GravshipTravelUtils.CloseEverySessionAtPreLaunchConfirmation). Only code that runs in a command or the tick sets
    /// it, so every client holds the same value.
    /// </summary>
    public bool AtPreLaunchConfirmation;

    private Map map;

    public GravshipTravelSession(Map map) : base(map)
    {
        this.map = map;
        InitialTile = map.Tile;
    }

    public override bool IsCurrentlyPausing(Map map) => Map != null && map == Map;
    public override FloatMenuOption GetBlockingWindowOptions(ColonistBar.Entry entry) => null;

    public void StopPausing()
    {
        map = null;
    }

    public override void PostRemoveSession()
    {
        PatchTickmanagerPlayerCanControlGetter.ResetLandingMessageFlag();
    }
}

public static class GravshipTravelUtils
{
    /// <param name="beforeTakeoff">True for the pre-launch confirmation and the tile picker, false for an arrival at the
    /// destination. An open session at the tile keeps its own value.</param>
    /// <param name="atPreLaunchConfirmation">True for the pre-launch confirmation only. An open session at the tile keeps
    /// its own value.</param>
    public static void OpenSessionAt(PlanetTile tile, bool beforeTakeoff, bool atPreLaunchConfirmation = false)
    {
        Map map = Find.WorldObjects.MapParentAt(tile).Map;

        if (HasSessionAt(map.Tile))
            return;

        GravshipTravelSession session = new GravshipTravelSession(map)
        {
            BeforeTakeoff = beforeTakeoff,
            AtPreLaunchConfirmation = atPreLaunchConfirmation,
        };
        map.MpComp()?.sessionManager?.AddSession(session);
    }

    /// <summary>The pre-launch confirmation's confirm opened the tile picker at this tile: its session no longer waits
    /// at the confirmation.</summary>
    public static void PreLaunchConfirmedAt(PlanetTile tile)
    {
        if (TryGetSessionAt(tile, out GravshipTravelSession session))
            session.AtPreLaunchConfirmation = false;
    }

    /// <summary>
    /// Called by the pre-launch confirmation's Cancel, in its command on every client. The cancel lambda captures
    /// nothing, and its command does not carry the dialog's map, so this ends every launch that still waits at a
    /// pre-launch confirmation: it closes their sessions, and each client closes the pre-launch dialogs of those maps.
    /// When several maps wait at once, all of their launches end, and no dialog stays on screen for a launch whose
    /// session is gone. When no dialog belongs to those maps, the first pre-launch dialog closes, as before.
    /// </summary>
    public static void CancelEveryPreLaunchConfirmation()
    {
        var maps = CloseEverySessionAtPreLaunchConfirmation();
        CloseGravshipPrelaunchDialogsOf(maps);
    }

    /// <summary>Closes every session that waits at a pre-launch confirmation and returns their maps.</summary>
    public static List<Map> CloseEverySessionAtPreLaunchConfirmation()
    {
        var sessions = Multiplayer.game.mapComps
            .SelectMany(comp => comp.sessionManager.AllSessions.OfType<GravshipTravelSession>())
            .Where(session => session.AtPreLaunchConfirmation)
            .ToList();

        // Close forgets the map (StopPausing), so the maps are read first.
        var maps = sessions.Select(session => session.Map).Where(map => map != null).ToList();
        foreach (var session in sessions)
            Close(session);
        return maps;
    }

    /// <summary>InitiateTakeoff ran at this tile: its session no longer waits before takeoff.</summary>
    public static void TakeoffBeganAt(PlanetTile tile)
    {
        if (TryGetSessionAt(tile, out GravshipTravelSession session))
            session.BeforeTakeoff = false;
    }

    /// <param name="onlyBeforeTakeoff">True to close the session only when it waits before takeoff, so a takeoff under
    /// way and a landing placement at the tile go on.</param>
    public static void CloseSessionAt(PlanetTile tile, bool onlyBeforeTakeoff = false)
    {
        if (TryGetSessionAt(tile, out GravshipTravelSession session) && (!onlyBeforeTakeoff || session.BeforeTakeoff))
            Close(session);
    }

    private static void Close(GravshipTravelSession session)
    {
        session.Map.MpComp()?.sessionManager?.RemoveSession(session);
        session.StopPausing();
    }

    /// <summary>
    /// Called when the server's UnsafeActions command sets allowUnsafeActions, at the same tick on every client. When it
    /// goes from on to off, a launch that has not taken off can no longer happen (the cancels on the picker and on the
    /// landing confirm), so its session closes and no map stays paused. A takeoff under way and the landing placement at
    /// the destination go on, and their own ends close their sessions. Nothing happens when the value is unchanged or
    /// turns on.
    /// </summary>
    public static void OnUnsafeActionsSet(bool wasAllowed, bool allowed)
    {
        if (!wasAllowed || allowed) return;

        CloseEverySessionBeforeTakeoff();
        CloseLaunchPicker();
    }

    /// <summary>
    /// Closes this client's landing-site picker when it belongs to a launch, as the picker's own cancel does (the
    /// world view goes back, the picker stops), without its synced cancel: the flag-off close has ended the session
    /// on every client already. The view-range picker and any other picker stay. Each client closes its own interface
    /// only; nothing simulated changes.
    /// </summary>
    public static void CloseLaunchPicker()
    {
        var picker = Find.TilePicker;
        if (picker == null || !picker.Active || !picker.ForGravship) return;

        var launch = new System.Delegate[]
                { picker.validator, picker.tileChosen, picker.noTileChosen, picker.onGuiAction, picker.onUpdateAction }
            .Any(action => LaunchingIn(action?.Target));
        if (!launch) return;

        Find.World.renderer.wantedMode = WorldRenderMode.None;
        picker.StopTargetingInt();
    }

    // The picker's lambdas of CompPilotConsole.StartChoosingDestination_NewTemp live in a closure class nested in
    // CompPilotConsole that holds its launching parameter (the synced cancel reads ___launching from it). True only
    // for such a closure with launching set. A closure of another shape gives false, so the picker stays.
    private static bool LaunchingIn(object holder)
    {
        if (holder == null || holder.GetType().DeclaringType != typeof(CompPilotConsole)) return false;
        var field = holder.GetType().GetField("launching", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.FieldType == typeof(bool) && (bool)field.GetValue(holder);
    }

    /// <summary>Closes every GravshipTravelSession that waits before takeoff, on every map, the way the tile picker's
    /// cancel closes one (CloseSessionAt).</summary>
    public static void CloseEverySessionBeforeTakeoff()
    {
        var sessions = Multiplayer.game.mapComps
            .SelectMany(comp => comp.sessionManager.AllSessions.OfType<GravshipTravelSession>())
            .Where(session => session.BeforeTakeoff)
            .ToList();

        foreach (var session in sessions)
            Close(session);
    }

    public static bool TryGetSessionAt(PlanetTile takeoffTile, out GravshipTravelSession session)
    {
        session = null;

        foreach (var sessionManager in Multiplayer.game.mapComps.Select(mp => mp.sessionManager))
        {
            foreach (var iSession in sessionManager.AllSessions.OfType<GravshipTravelSession>())
            {
                if (iSession.InitialTile == takeoffTile)
                {
                    session = iSession;
                    return true;
                }
            }
        }

        return false;
    }

    public static bool HasSessionAt(PlanetTile takeoffTile)
    {
        return TryGetSessionAt(takeoffTile, out _);
    }

    public static void StartFreeze()
    {
        SetFreeze(true);
    }

    public static void StopFreeze()
    {
        SetFreeze(false);
    }

    private static void SetFreeze(bool value) => Multiplayer.Client.Send(new ClientFreezePacket(value));
    private static string GravshipDialogPrefix => "ConfirmGravEngineLaunch".Translate().RawText;

    /// <summary>
    /// Closes one pre-launch dialog (GravshipUtility.PreLaunchConfirmation). With a map, it is that map's dialog: the
    /// one whose launch action holds a pilot console on the map. When none is open, a dialog whose launch action holds
    /// no console closes instead, as before. A dialog whose launch action names a console on another map stays, so a
    /// confirm on one map never closes the launch ritual's question on another map. A modded dialog without a console
    /// can still be the one that closes. Without a map, the first dialog closes. Each client closes its own window
    /// only.
    /// </summary>
    public static void CloseGravshipPrelaunchDialog(Map map = null)
    {
        var dialogs = Find.WindowStack.Windows
            .OfType<Dialog_MessageBox>()
            .Where(w => w.text.RawText.StartsWith(GravshipDialogPrefix))
            .ToList();

        var dialog = map == null
            ? dialogs.FirstOrDefault()
            : dialogs.FirstOrDefault(w => ConsoleMapOf(w) == map) ?? dialogs.FirstOrDefault(w => ConsoleMapOf(w) == null);
        dialog?.Close();
    }

    /// <summary>
    /// Closes the pre-launch dialogs whose launch action holds a console on one of these maps. When none does, the
    /// first pre-launch dialog closes, as before. Each client closes its own windows only.
    /// </summary>
    public static void CloseGravshipPrelaunchDialogsOf(ICollection<Map> maps)
    {
        var dialogs = Find.WindowStack.Windows
            .OfType<Dialog_MessageBox>()
            .Where(w => w.text.RawText.StartsWith(GravshipDialogPrefix))
            .ToList();

        var ofTheMaps = dialogs.Where(w => ConsoleMapOf(w) is { } map && maps.Contains(map)).ToList();
        if (ofTheMaps.Count == 0)
        {
            dialogs.FirstOrDefault()?.Close();
            return;
        }

        foreach (var dialog in ofTheMaps)
            dialog.Close();
    }

    // The map of the pilot console that the dialog's launch action calls. The launch ritual's action captures the
    // console (RitualOutcomeEffectWorker_GravshipLaunch.cs:42-45), so the compiler keeps it in a field of the closure,
    // or of a closure that this one holds. Null when no console is found.
    private static Map ConsoleMapOf(Dialog_MessageBox dialog) => ConsoleMapIn(dialog.buttonAAction?.Target, 2);

    private static Map ConsoleMapIn(object holder, int depth)
    {
        if (holder == null) return null;
        if (holder is CompPilotConsole console) return console.engine?.Map;
        if (depth == 0) return null;

        foreach (var field in holder.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var value = field.GetValue(holder);
            if (value is CompPilotConsole held) return held.engine?.Map;
            if (value != null && field.FieldType.Name.Contains("<>") && ConsoleMapIn(value, depth - 1) is { } map)
                return map;
        }

        return null;
    }
}
