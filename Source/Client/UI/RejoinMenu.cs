using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The main menu entry that joins the standalone server of the last clean join. It connects as the Direct tab does and
/// logs in with the saved login of that server. The game keeps no password here.
/// </summary>
public static class RejoinMenu
{
    private const float EntryHeight = 45f;

    public static bool Shown =>
        Current.ProgramState == ProgramState.Entry
        && Multiplayer.settings != null
        && !string.IsNullOrEmpty(Multiplayer.settings.rejoinConnect)
        && ConnectorRegistry.TryParse(Multiplayer.settings.rejoinConnect, out _);

    public static float ExtraHeight => Shown ? EntryHeight : 0f;

    /// <summary>Called when the join is clean. Keeps the connection string and the game name of a LiteNet server.</summary>
    public static void Remember(MultiplayerSession session)
    {
        if (session == null) return;

        try
        {
            var settings = Multiplayer.settings;
            var connect = session.connector?.GetConnectionString();
            if (settings == null || !RejoinTarget.ShouldRemember(session.isStandaloneServer, connect)) return;

            var name = session.gameName ?? "";
            if (settings.rejoinConnect == connect && settings.rejoinName == name) return;

            settings.rejoinConnect = connect;
            settings.rejoinName = name;
            settings.Write();
        }
        catch (System.Exception e)
        {
            // The rejoin target is a convenience. Losing it must not stop the join, and the text may hold an address.
            Log.Warning($"The rejoin target was not saved: {e.GetType().Name}");
        }
    }

    public static ListableOption Option()
    {
        var connect = Multiplayer.settings.rejoinConnect;
        var label = RejoinTexts.MenuLabel(RejoinTarget.MenuName(Multiplayer.settings.rejoinName, connect));
        var tooltip = RejoinTexts.Tooltip(ConnectionText.HostOf(connect) ?? connect);
        return new RejoinOption(label, tooltip, Click);
    }

    private static void Click()
    {
        var connect = Multiplayer.settings.rejoinConnect;
        if (!ConnectorRegistry.TryParse(connect, out var connector)) return;

        if (Event.current.shift)
            SavedLogins.Policy.RequestWindowFor(connect, Multiplayer.username, LoginWindowMode.LogIn);

        ClientUtil.TryConnectWithWindow(connector);
    }
}

class RejoinOption(string label, string tooltip, System.Action action) : ListableOption(label, action)
{
    public override float DrawOption(Vector2 pos, float width)
    {
        var height = base.DrawOption(pos, width);
        TooltipHandler.TipRegion(new Rect(pos.x, pos.y, width, height), tooltip);
        return height;
    }
}
