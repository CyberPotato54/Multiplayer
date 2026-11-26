using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;

namespace Multiplayer.Common;

public class ServerJoiningState : AsyncConnectionState
{
    public ServerJoiningState(ConnectionBase connection) : base(connection)
    {
    }

    // The setup's refusal of a listed player who proved their own password. The planned list goes out before it.
    private string? setupRefusal;

    protected override async Task RunState()
    {
        HandleProtocol(await TypedPacket<ClientProtocolPacket>());
        HandleUsername(await TypedPacket<ClientUsernamePacket>());
        await EndIfDead();

        // The login has no game name, so it takes no slot and the login deadline still applies to it
        // (PlayerManager.Overdue). It reaches no other join step.
        if (setupRefusal != null)
        {
            if (await ExchangePlannedList())
                Player.Disconnect(setupRefusal);
            return;
        }

        if (!Server.playerManager.AdmitLogin(Player))
            return;

        // Before any refusal: LiteNetLib drops what is queued before a close, so the list goes out and its answer is
        // in before the mod pin decides.
        if (!await ExchangePlannedList())
            return;

        var decision = Server.modPin?.Decide(Player) ?? JoinDecision.Proceed;
        if (decision == JoinDecision.Refuse)
        {
            Player.Disconnect(Server.modPin!.RefusalText);
            return;
        }

        // On a standalone server every joiner waiting for the init data resumes on the server thread, which sets it.
        while (await Server.InitDataTask().ResumeInline(Server.IsStandaloneServer) is null && await EndIfDead())
            if (Server.InitDataState == InitDataState.Waiting)
                await RequestInitData();

        if (decision == JoinDecision.Replace && !await ReplaceInitData())
            return;

        connection.Send(Packets.Server_UsernameOk);

        if (!HandleClientJoinData(await TypedPacket<ClientJoinDataPacket>()))
            return;

        if (Server.settings.pauseOnJoin)
            Server.commands.PauseAll();

        if (!Server.IsStandaloneServer && Server.settings.autoJoinPoint.HasFlag(AutoJoinPointFlags.Join))
            Server.worldData.TryStartJoinPointCreation(sourcePlayer: Player);

        Server.playerManager.OnJoin(Player);
        Server.playerManager.SendInitDataCommand(Player);

        await Packet(Packets.Client_WorldRequest);
        // The client passed its build check against this server's build, so a list kept after a build change is
        // pinned now.
        Server.modPin?.OnWorldRequest(Player);

        connection.ChangeState(ConnectionStateEnum.ServerLoading);
    }

    private void HandleProtocol(ClientProtocolPacket packet)
    {
        if (packet.protocolVersion != MpVersion.Protocol)
            RefuseProtocol(Player, packet.protocolVersion, Server.standaloneSettings.Ops.BuildHint);
        else
        {
            Player.protocolAccepted = true;
            Player.SendPacket(new ServerProtocolOkPacket(Server.settings.hasPassword || Server.accounts != null, Server.IsStandaloneServer)
            {
                autosaveInterval = Server.settings.autosaveInterval,
                autosaveUnit = Server.settings.autosaveUnit,
                loginMode = LoginModeOf(),
                allowUnsafeActions = Server.settings.allowUnsafeActions
            });

            if (Server.BootstrapMode)
                connection.Send(ServerBootstrapState.StatePacket(Server));
        }
    }

    /// <summary>
    /// What this server asks of a joiner, for the login window. A hosted game says Unspecified, which keeps its
    /// Server_ProtocolOk bytes as they were.
    /// </summary>
    private LoginMode LoginModeOf()
    {
        if (!Server.IsStandaloneServer) return LoginMode.Unspecified;
        if (Server.accounts != null) return LoginMode.Accounts;
        return Server.settings.hasPassword ? LoginMode.SharedPassword : LoginMode.None;
    }

    /// <summary>
    /// MpVersion.Version, or "MpVersion.Version; buildHint" on a standalone server with a non-empty hint.
    /// </summary>
    internal static string ProtocolRefusalVersion(bool standalone, string buildHint) =>
        standalone && buildHint.Length > 0 ? $"{MpVersion.Version}; {buildHint}" : MpVersion.Version;

    /// <summary>Logs the refusal on a standalone server, then closes with the Protocol reason.</summary>
    internal static void RefuseProtocol(ServerPlayer player, int clientProtocol, string buildHint)
    {
        var standalone = player.Server.IsStandaloneServer;
        if (standalone)
            ServerLog.Log($"Refused {player.conn}: client protocol {clientProtocol}, this server uses {MpVersion.Protocol}.");

        player.Disconnect(MpDisconnectReason.Protocol,
            ByteWriter.GetBytes(ProtocolRefusalVersion(standalone, buildHint), MpVersion.Protocol));
    }

    private void HandleAccountLogin(AccountRegistry accounts, ClientUsernamePacket packet)
    {
        var settings = Server.settings;
        var serverPassword = settings.hasPassword && settings.password.Length > 0 ? settings.password : null;
        var decision = accounts.Logins.Decide(packet.username, packet.password, serverPassword, Server.BootstrapMode,
            connection.RemoteAddress);
        if (decision.Reason is { } reason)
        {
            Player.Disconnect(reason);
            return;
        }

        if (decision.Text is { } text)
        {
            // A listed player who proved their own password during the setup (plan M deviation 2). The identity names
            // them for the planned list's log lines and is never an admin; without connection.username the login is
            // not admitted.
            if (decision.ProvedInSetup is { } proved)
            {
                setupRefusal = text;
                Player.Identity = new PlayerIdentity(proved.Name, verified: true, admin: false);
                return;
            }

            Player.Disconnect(text);
            return;
        }

        var account = decision.Account!;
        // Open decision P1-7: a second login of one account closes the older connection.
        foreach (var older in Server.playerManager.Players.Where(p => p != Player && p.Identity?.Key == account.Key).ToList())
        {
            older.Disconnect(AccountTexts.LoggedInElsewhere);
            ServerLog.Log($"{account.Name} logged in again. The older connection was closed.");
        }

        Player.Identity = new PlayerIdentity(account.Name, verified: true, admin: account.Admin);
        connection.username = account.Name;
    }

    private void HandleUsername(ClientUsernamePacket packet)
    {
        if (Server.accounts is { } accounts)
        {
            HandleAccountLogin(accounts, packet);
            return;
        }

        if (Server.settings.hasPassword)
        {
            var standalone = Server.IsStandaloneServer;

            // A set or change form is a personal password, which this server has none of. The answer depends on the
            // form's shape and never on what it holds, so it tells nothing about the server password, and the limits
            // on guesses leave it alone.
            if (standalone && LoginField.Parse(packet.password).Kind is LoginFieldKind.Set or LoginFieldKind.Change)
            {
                Player.Disconnect(AccountTexts.NoPersonalPasswords);
                return;
            }

            // A standalone server with accounts off reads a key form as its password line.
            var password = standalone ? LoginField.PlainPasswordOf(packet.password) : packet.password;
            var correct = standalone
                ? PasswordHash.FixedTimeEquals(password!, Server.settings.password ?? "")
                : password == Server.settings.password;

            // The limits on guesses (final sweep L-12) answer before the password does, so a spent budget tells
            // nothing about it. A key form's device key earns that device the reserve.
            var deviceKey = standalone ? LoginField.Parse(packet.password).DeviceKey : null;
            if (standalone &&
                Server.playerManager.SharedPassword.Decide(packet.username, connection.RemoteAddress, correct,
                    deviceKey) is { } refusal)
            {
                Player.Disconnect(refusal);
                return;
            }

            if (!correct)
            {
                Player.Disconnect(MpDisconnectReason.BadGamePassword);
                return;
            }
        }

        string username = packet.username;

        if (username.Length < MultiplayerServer.MinUsernameLength || username.Length > MultiplayerServer.MaxUsernameLength)
        {
            Player.Disconnect(MpDisconnectReason.UsernameLength);
            return;
        }

        if (!Player.IsArbiter && !MultiplayerServer.UsernamePattern.IsMatch(username))
        {
            Player.Disconnect(MpDisconnectReason.UsernameChars);
            return;
        }

        if (Server.GetPlayer(username) != null)
        {
            Player.Disconnect(MpDisconnectReason.UsernameAlreadyOnline);
            return;
        }

        Player.Identity = new PlayerIdentity(username, verified: false, admin: false);
        connection.username = username;
    }

    /// <summary>
    /// A standalone server with a planned mod list sends it to the joiner and waits for the Workshop ids its game
    /// reports, which the planned list records or ignores. True at once when there is nothing to send. False when the
    /// player left while the server waited. After AdmitLogin the wait counts toward PlayerManager.JoiningTimeoutSeconds;
    /// for a setup refusal, which has no game name, toward PlayerManager.UnauthenticatedTimeoutSeconds.
    /// </summary>
    private async Task<bool> ExchangePlannedList()
    {
        if (Server.plannedMods is not { } planned || planned.PacketFor(Player) is not { } packet) return true;
        connection.SendFragmented(packet.Serialize());
        if (await TypedPacketOrNull<ClientPlannedModIdsPacket>() is not { } reply) return false;
        planned.OnReply(Player, packet.askIds, reply.copies);
        return true;
    }

    private const string ModListRefusedKey =
        "The server could not accept your mod list as the server's mod list. It is larger than the server allows or " +
        "cannot be read. Ask the server's operator to check the server log.";

    private async Task RequestInitData()
    {
        ServerInitData? result = null;
        ClientInitDataPacket? packet = null;
        var completionSource = Server.StartInitData();
        try
        {
            Player.SendPacket(new ServerInitDataRequestPacket(Server.settings.syncConfigs));

            ServerLog.Verbose("Sent initial data request");
            if (await TypedPacketOrNull<ClientInitDataPacket>() is { } initData)
            {
                packet = initData;
                // Every later joiner's defs are checked against these by name.
                if (initData.defInfos.Select(info => info.name).Distinct().Count() != initData.defInfos.Length)
                    throw new PacketReadException("Client_InitData names a def type more than once");

                // Decodes the mod list, so one that cannot be read is refused here and never stored.
                result = Server.IsStandaloneServer ? ModPin.InitDataOf(initData) : ServerInitData.FromNet(initData);
            }
        }
        catch (Exception e) when (e is ReaderException or System.IO.InvalidDataException or ArgumentException)
        {
            result = null;
            ServerLog.Error($"Refused the init data of {connection}: the mod list was not accepted ({e.Message}). " +
                            $"Limits: the compressed list {ClientInitDataPacket.MaxRawDataLength / (1024 * 1024)} MiB, " +
                            $"inflated {BinderExtensions.DefaultMaxInflatedLength / (1024 * 1024)} MiB. " +
                            "The server keeps running and asks the next joiner for its init data.");
            // This player leaves first; the finally block then completes the init data request, so a waiting joiner resumes
            // only after the refused player is gone.
            Player.Disconnect(ModListRefusedKey);
        }
        finally
        {
            // Invoking StartInitData and abandoning the completion source in case of an exception would mean a server
            // restart is necessary to try and set init data again. The result is built inside the try, so the source
            // is always completed here: with null when the joiner left or sent init data that could not be used, which
            // lets the next joiner be asked.
            completionSource.SetResult(result);
        }

        if (result != null && packet != null)
            Server.modPin?.OnSupplied(Player, packet.Value);
    }

    /// An armed, verified login replaces the pinned reference with its own.
    private async Task<bool> ReplaceInitData()
    {
        Player.SendPacket(new ServerInitDataRequestPacket(Server.settings.syncConfigs));
        if (await TypedPacketOrNull<ClientInitDataPacket>() is not { } packet)
            return false;

        if (!Server.modPin!.Replace(Player, packet))
        {
            Player.Disconnect("The server could not store the new mod reference. Tell the server owner.");
            return false;
        }

        return true;
    }

    private bool HandleClientJoinData(ClientJoinDataPacket packet)
    {
        var serverInitData = Server.InitData ??
                             throw new Exception("Server init data is null during handling of client join data");
        if ((packet.modCtorRoundMode, packet.staticCtorRoundMode) != serverInitData.RoundModes)
        {
            Player.Disconnect($"FP round modes don't match: {(packet.modCtorRoundMode, packet.staticCtorRoundMode)} != {serverInitData.RoundModes}");
            return false;
        }

        var defStatus = new DefCheckStatus[packet.defInfos.Length];
        var defsMatch = true;

        for (var i = 0; i < packet.defInfos.Length; i++)
        {
            var status = DefCheckStatus.Ok;

            var defInfo = packet.defInfos[i];
            if (!serverInitData.DefInfos.TryGetValue(defInfo.name, out DefInfo info))
                status = DefCheckStatus.Not_Found;
            else if (info.count != defInfo.count)
                status = DefCheckStatus.Count_Diff;
            else if (info.hash != defInfo.hash)
                status = DefCheckStatus.Hash_Diff;

            if (status != DefCheckStatus.Ok)
                defsMatch = false;

            defStatus[i] = status;
        }

        if (!defsMatch && Server.IsStandaloneServer && Server.modPin is { } pin && pin.ShouldReportMismatch(Player))
            ReportMismatch(packet, serverInitData, defStatus);

        connection.SendFragmented(new ServerJoinDataPacket
        {
            gameName = Server.settings.gameName,
            playerId = Player.id,
            rwVersion = serverInitData.RwVersion,
            mpVersion = MpVersion.Version,
            defStatus = defStatus,
            configsIncluded = serverInitData.IncludeConfigs,
            rawServerInitData = serverInitData.RawData,
            listVerified = Server.modPin?.Pinned == true,
        }.Serialize());

        if (Server.BootstrapMode)
        {
            connection.ChangeState(ConnectionStateEnum.ServerBootstrap);
        }

        return defsMatch;
    }

    private void ReportMismatch(ClientJoinDataPacket packet, ServerInitData reference, DefCheckStatus[] defStatus)
    {
        var listed = packet.defInfos.Select(info => info.name).ToHashSet();
        var missing = reference.DefInfos.Keys.Where(name => !listed.Contains(name)).ToList();
        var differing = defStatus.Count(status => status != DefCheckStatus.Ok);

        string first;
        var firstIndex = Array.FindIndex(defStatus, status => status != DefCheckStatus.Ok);
        if (firstIndex >= 0)
            first = $"{HistoryText.Clean(packet.defInfos[firstIndex].name)} {defStatus[firstIndex]}";
        else
            first = $"{HistoryText.Clean(missing[0])} Missing";

        var count = differing + missing.Count;
        var name = HistoryText.Clean(Player.Username);
        ServerLog.Log($"Mods: {name} differs from the mod reference in {count} of {reference.DefInfos.Count} def types " +
                      $"(first: {first}). Not joined.");
        Server.events.Raise("mods.mismatch", $"Mods: {name} differs from the mod reference.",
            data: new System.Collections.Generic.Dictionary<string, string>
            {
                ["count"] = count.ToString(),
                ["first"] = first
            });
    }
}

public enum DefCheckStatus : byte
{
    Ok,
    Not_Found,
    Count_Diff,
    Hash_Diff,
}
