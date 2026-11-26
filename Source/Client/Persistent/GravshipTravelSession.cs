using System.Linq;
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
    /// nothing, and its command does not carry the dialog's map, so this closes every session that still waits at a
    /// pre-launch confirmation. That is the answered dialog's session; when several maps wait at once, it closes theirs
    /// too, and their dialogs still work.
    /// </summary>
    public static void CloseEverySessionAtPreLaunchConfirmation()
    {
        var sessions = Multiplayer.game.mapComps
            .SelectMany(comp => comp.sessionManager.AllSessions.OfType<GravshipTravelSession>())
            .Where(session => session.AtPreLaunchConfirmation)
            .ToList();

        foreach (var session in sessions)
            Close(session);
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
        if (wasAllowed && !allowed)
            CloseEverySessionBeforeTakeoff();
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

    // TODO: Try to find a better solution for that
    public static void CloseGravshipPrelaunchDialog()
    {
        Dialog_MessageBox dialog = Find.WindowStack.Windows
            .OfType<Dialog_MessageBox>()
            .FirstOrDefault(w => w.text.RawText.StartsWith(GravshipDialogPrefix));
        dialog?.Close();
    }
}
