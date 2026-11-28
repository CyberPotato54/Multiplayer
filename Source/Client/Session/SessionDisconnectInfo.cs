using System;
using LiteNetLib;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

public struct SessionDisconnectInfo
{
    public string titleTranslated;
    public string descTranslated;
    public string specialButtonTranslated;
    public Action specialButtonAction;
    public bool wideWindow;
    public MpDisconnectReason? reason;
    // The server's text of a GenericKeyed disconnect as it arrived, before Translate. Null for other reasons.
    public string keyedText;
    // The server's build as a Protocol refusal named it, cleaned. Null for other reasons.
    public string serverBuild;
    // Set by ClientJoiningState.OfferKeepTrying: the server waits for an admin and the game can log in by itself.
    public bool pinWaitEligible;

    public static SessionDisconnectInfo From(ServerDisconnectPacket goodbye) =>
        From(goodbye.reason, new ByteReader(goodbye.data));

    public static SessionDisconnectInfo From(MpDisconnectReason reason, ByteReader reader)
    {
        var disconnectInfo = new SessionDisconnectInfo { reason = reason };
        string titleKey = null;
        string descKey = null;

        if (reason == MpDisconnectReason.GenericKeyed)
        {
            titleKey = reader.ReadString();
            disconnectInfo.keyedText = titleKey;
        }

        if (reason == MpDisconnectReason.Protocol)
        {
            titleKey = "MpWrongProtocol";

            string strVersion = reader.ReadString();
            disconnectInfo.serverBuild = BuildCheck.Clean(strVersion);
            int proto = reader.ReadInt32();

            disconnectInfo.wideWindow = true;
            var serverLine = GameLines.LineOf(proto);
            if (serverLine != null && serverLine != GameLine.Name)
            {
                // A server of another RimWorld line. Updating the mod cannot help, so no Update now.
                disconnectInfo.descTranslated = GameLineTexts.ProtocolAcrossLines(serverLine, GameLine.Name,
                    GameLineTexts.LineOfGameVersion(VersionControl.CurrentVersionString), strVersion, proto,
                    MpVersion.Version, MpVersion.Protocol);
            }
            else
            {
                disconnectInfo.descTranslated =
                    "MpWrongMultiplayerVersionDesc".Translate(strVersion, proto, MpVersion.Version, MpVersion.Protocol);

                if (proto < MpVersion.Protocol)
                    disconnectInfo.descTranslated += "\n" + "MpWrongVersionUpdateInfoHost".Translate();
                else
                    disconnectInfo.descTranslated += "\n" + "MpWrongVersionUpdateInfo".Translate();

                // A Workshop install behind the server can let Steam update it. An older server gets today's text, and so
                // does a server build that Steam lacks (found at this session's start).
                var serverBuild = WorkshopUpdate.ServerBuildOf(strVersion);
                if (WorkshopUpdate.OffersUpdate(WorkshopInstall.IsWorkshop, proto, MpVersion.Protocol) &&
                    !UpdateNow.SteamLacks.Contains(serverBuild))
                {
                    var connect = Multiplayer.session?.connector?.GetConnectionString();
                    disconnectInfo.descTranslated =
                        WorkshopUpdate.ProtocolBehindText(strVersion, proto, MpVersion.Version, MpVersion.Protocol);
                    disconnectInfo.specialButtonTranslated = WorkshopTexts.UpdateNowButton;
                    disconnectInfo.specialButtonAction = UpdateNow.ActionFor(connect, serverBuild);
                }
            }
        }

        if (reason == MpDisconnectReason.ConnectingFailed)
        {
            var netReason = reader.ReadEnum<DisconnectReason>();

            disconnectInfo.titleTranslated =
                netReason == DisconnectReason.ConnectionFailed
                    ? "MpConnectionFailed".Translate()
                    : "MpConnectionFailedWithInfo".Translate(netReason.ToString().CamelSpace().ToLowerInvariant());
        }

        if (reason == MpDisconnectReason.NetFailed)
        {
            var netReason = reader.ReadEnum<DisconnectReason>();

            disconnectInfo.titleTranslated =
                "MpDisconnectedWithInfo".Translate(netReason.ToString().CamelSpace().ToLowerInvariant());
        }

        if (reason == MpDisconnectReason.UsernameAlreadyOnline)
        {
            titleKey = "MpInvalidUsernameAlreadyPlaying";
            descKey = "MpChangeUsernameInfo";

            var newName = Multiplayer.username.Substring(0,
                Math.Min(Multiplayer.username.Length, MultiplayerServer.MaxUsernameLength - 3));
            newName += new Random().Next(1000);

            disconnectInfo.specialButtonTranslated = "MpConnectAsUsername".Translate(newName);
            // Once disconnected, Multiplayer.session is set to null, so we need to keep our own copy to be able to
            // reconnect.
            var session = Multiplayer.session;
            disconnectInfo.specialButtonAction = () => session.Reconnect(newName);
        }

        if (reason == MpDisconnectReason.BootstrapCompleted)
        {
            titleKey = "Bootstrap configuration completed";
            descKey = "The server will now shut down; please restart it manually to start normally.";
            disconnectInfo.specialButtonTranslated = "Reconnect";

            // Once disconnected, Multiplayer.session is set to null, so we need to keep our own copy to be able to
            // reconnect.
            var session = Multiplayer.session;
            disconnectInfo.specialButtonAction = () => session.Reconnect(Multiplayer.username);
        }

        if (reason == MpDisconnectReason.UsernameLength)
        {
            titleKey = "MpInvalidUsernameLength";
            descKey = "MpChangeUsernameInfo";
        }

        if (reason == MpDisconnectReason.UsernameChars)
        {
            titleKey = "MpInvalidUsernameChars";
            descKey = "MpChangeUsernameInfo";
        }

        if (reason == MpDisconnectReason.ServerClosed) titleKey = "MpServerClosed";
        if (reason == MpDisconnectReason.ServerFull) titleKey = "MpServerFull";
        if (reason == MpDisconnectReason.ServerStarting) titleKey = "MpDisconnectServerStarting";
        if (reason == MpDisconnectReason.Kick) titleKey = "MpKicked";
        if (reason == MpDisconnectReason.ServerPacketRead) descKey = "MpPacketErrorRemote";
        if (reason == MpDisconnectReason.BadGamePassword) descKey = "MpBadGamePassword";

        disconnectInfo.titleTranslated ??= titleKey?.Translate();
        disconnectInfo.descTranslated ??= descKey?.Translate();

        Log.Message($"Processed disconnect packet ({reason}). Title: {disconnectInfo.titleTranslated} ({titleKey}), " +
                    $"description: {disconnectInfo.descTranslated} ({descKey})");

        return disconnectInfo;
    }

    public static SessionDisconnectInfo FromLocalPacketReadException(Exception e)
    {
        var disconnectInfo = new SessionDisconnectInfo
            { titleTranslated = "MpPacketErrorLocal".Translate() };

        if (e is PacketBadIdException)
        {
            disconnectInfo.descTranslated = "MpPacketErrorLocalBadId".Translate();
            disconnectInfo.descTranslated += '\n' + "MpWrongVersionUpdateInfo".Translate();
            disconnectInfo.wideWindow = true;
        }

        return disconnectInfo;
    }
}
