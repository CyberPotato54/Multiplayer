using System;
using Multiplayer.Common;
using Verse;

namespace Multiplayer.Client.Util;

public static class AutoJoinHandler
{
    // Start the game with this argument passed (and a connector string afterward) to automatically join the specified
    // server during startup.
    public const string AutoJoinCommandLineArgName = "connect";
    private const string RestartConnectVariable = "MultiplayerRestartConnect";

    private static bool GetConnectionStringFromEnv(out string connString)
    {
        connString = Environment.GetEnvironmentVariable(RestartConnectVariable);
        if (connString.NullOrEmpty()) return false;
        Environment.SetEnvironmentVariable(RestartConnectVariable, "");
        return true;
    }

    private static bool GetConnectionStringFromCmdLine(out string connString) =>
        GenCommandLine.TryGetCommandLineArg(AutoJoinCommandLineArgName, out connString);

    public static void JoinIfApplicable()
    {
        // The pending join file of Update now is taken first, so every start consumes it. The environment and the
        // command line win over it.
        var pending = WorkshopUpdate.TakePending(MpUtil.RwDataFile(WorkshopUpdate.PendingFileName), DateTime.UtcNow);

        // TODO consider support for SteamApps.GetLaunchCommandLine. Not sure if Steam is passing args through that
        //   for RimWorld
        string source;
        if (GetConnectionStringFromEnv(out var connString))
        {
            source = "env";
        }
        else if (GetConnectionStringFromCmdLine(out connString))
        {
            source = "command line argument";
        }
        else
        {
            if (pending == null) return;
            // Steam is asked only when this game still runs the build it had when Update now was pressed and that
            // build differs from the server's.
            var step = WorkshopUpdate.StartAction(pending, MpVersion.Version, UpdateNow.SteamIdle);
            if (step == StartStep.StillOld)
            {
                ShowStillOld(pending);
                return;
            }
            if (step == StartStep.Differs)
            {
                ShowDiffers(pending);
                return;
            }
            connString = pending.Connect;
            source = "update join file";
        }

        if (!ConnectorRegistry.TryParse(connString, out var connector))
        {
            // As a fallback, try to just parse it as an IP address
            if (!LiteNetConnector.TryParse(connString, out connector))
            {
                Log.Error($"Failed to parse connection string from {source}: {connString}");
                return;
            }
        }

        ClientUtil.DoubleLongEvent(() => ClientUtil.TryConnectWithWindow(connector, false), "MpConnecting");
    }

    // Update now writes a new pending file and closes the game again. Cancel leaves the player at the main menu.
    private static void ShowStillOld(PendingJoin pending) =>
        LongEventHandler.ExecuteWhenFinished(() => Find.WindowStack.Add(new Dialog_MessageBox(
            WorkshopTexts.StillOld(pending.ServerBuild, MpVersion.Version), WorkshopTexts.UpdateNowButton,
            () => UpdateNow.Start(pending.Connect, pending.ServerBuild), "CancelButton".Translate())));

    // Steam is idle and left this game's build alone, so it has no other build to give. The join windows of this
    // session offer no Update now for this server build.
    private static void ShowDiffers(PendingJoin pending)
    {
        UpdateNow.SteamLacks.Add(pending.ServerBuild);
        LongEventHandler.ExecuteWhenFinished(() =>
            Find.WindowStack.Add(new Dialog_MessageBox(WorkshopTexts.Differs, "OK".Translate())));
    }

    public static void SetForChildProcess(IConnector connector) =>
        Environment.SetEnvironmentVariable(RestartConnectVariable, connector.GetConnectionString());
}
