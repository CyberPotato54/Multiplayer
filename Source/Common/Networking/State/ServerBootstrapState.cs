using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;

namespace Multiplayer.Common;

[PacketHandlerClass]
public class ServerBootstrapState(ConnectionBase connection) : MpConnectionState(connection)
{
    private static string? configuratorUsername;

    // Settable for tests only.
    internal static string SavePath = Path.Combine(ServerDataDir.Value, "save.zip");
    internal static string SettingsPath = Path.Combine(ServerDataDir.Value, "settings.toml");
    internal static string SavedWorldPath = Path.Combine(ServerDataDir.Value, "Saved", "world.dat");

    public const string WorldExists = "The server already holds a world.";

    /// <summary>
    /// The world rules a client must create the world with: the rules of the server's settings, or of the settings file
    /// a client uploaded to a server that started without one.
    /// </summary>
    public static BootstrapWorldRules RulesOf(MultiplayerServer server) =>
        server.BootstrapUploadedRules ?? BootstrapWorldRules.From(server.settings);

    /// <summary>
    /// What a server with no world tells a client: which files it misses, the world rules of its settings, and why it
    /// did not take the last save upload.
    /// </summary>
    public static ServerBootstrapPacket StatePacket(MultiplayerServer server, string refusal = "") =>
        new(true, SettingsMissing(), SaveMissing()) { rules = RulesOf(server), refusal = refusal };

    public override void StartState()
    {
        if (!Server.BootstrapMode)
        {
            connection.ChangeState(ConnectionStateEnum.ServerJoining);
            return;
        }

        connection.Send(StatePacket(Server));
        if (configuratorUsername != null && configuratorUsername != connection.username)
        {
            return;
        }

        configuratorUsername = connection.username;
        if (SettingsMissing())
            ServerLog.Log($"Bootstrap: configurator '{connection.username}' connected. Waiting for settings.toml upload.");
        else if (SaveMissing())
            ServerLog.Log($"Bootstrap: configurator '{connection.username}' connected. Waiting for save.zip upload.");
        else
            ServerLog.Log($"Bootstrap: configurator '{connection.username}' connected. All files already exist.");
    }

    public override void OnDisconnect()
    {
        if (configuratorUsername == connection.username)
            ResetUploadState();
    }

    [TypedPacketHandler]
    public void HandleSettings(ClientBootstrapSettingsPacket packet)
    {
        if (!IsConfigurator())
            return;

        try
        {
            if (!TryWriteSettings(SettingsPath, packet.settings))
            {
                ServerLog.Error("Bootstrap: refused a settings.toml upload because settings.toml already exists.");
                return;
            }
        }
        catch (FormatException e)
        {
            ServerLog.Error($"Bootstrap: refused a settings.toml upload: {e.Message}");
            return;
        }

        Server.BootstrapUploadedRules = BootstrapWorldRules.From(packet.settings);
        ServerLog.Log("Bootstrap: wrote settings.toml. Waiting for save upload.");
        connection.Send(new ServerBootstrapPacket(true, false, true) { rules = RulesOf(Server) });
    }

    public const string PasswordNotAVerifier = "the server password must arrive as a verifier";

    /// Writes the settings unless settings.toml exists (false). Throws a FormatException, writing nothing, when the
    /// settings hold a value the server would refuse to load at every start, such as an undefined flag bit. The server
    /// password must arrive as a well-formed verifier, and a plain password is refused whether hasPassword is on or
    /// off, so the password never reaches the disk.
    public static bool TryWriteSettings(string settingsPath, ServerSettings settings)
    {
        if (File.Exists(settingsPath))
            return false;

        if (settings.password is { Length: > 0 } ||
            settings.hasPassword && !ScramVerifier.TryParse(settings.passwordVerifier, out _))
            throw new FormatException(PasswordNotAVerifier);

        if (settings.preset.Length > 0 && SettingsPresets.Find(settings.preset) == null)
            throw new FormatException("the preset is not one this server knows");

        if (ServerPasswordSetting.Check(settings) is { } problem)
            throw new FormatException(problem.Render());

        var text = TomlSettings.Serialize(settings);
        TomlSettings.Parse(text);

        var tempPath = settingsPath + ".tmp";

        // The file holds the server password's verifier: owner-only from its first byte, as players.toml. File.Move
        // never replaces a settings.toml that appeared in the meantime.
        AtomicFile.WriteText(tempPath, text, secret: true);
        File.Move(tempPath, settingsPath);
        return true;
    }

    [TypedPacketHandler]
    public void HandleSaveData(ClientBootstrapSaveDataPacket packet)
    {
        if (!IsConfigurator())
            return;

        if (SettingsMissing())
            throw new PacketReadException("Bootstrap requires settings.toml before save.zip upload");

        // A world already exists: the next start would load Saved/ or seed from save.zip, never this upload.
        if (File.Exists(SavePath) || File.Exists(SavedWorldPath))
        {
            ServerLog.Error("Bootstrap: refused a save.zip upload because save.zip or Saved/world.dat already exists.");
            connection.Send(StatePacket(Server, WorldExists));
            return;
        }

        byte[] hash;
        using (var hasher = SHA256.Create())
        {
            hash = hasher.ComputeHash(packet.saveData);
        }

        if (packet.sha256Hash is { Length: > 0 } && !hash.SequenceEqual(packet.sha256Hash))
            throw new PacketReadException($"Bootstrap upload hash mismatch. " +
                                          $"expected={packet.sha256Hash.ToHexString()} actual={hash.ToHexString()}");

        // A world keeps the rules it was created with, and the server's checks run on its settings. A world with
        // other rules is not stored: the server stays as it is and waits for the next upload.
        var refusal = BootstrapUploadCheck.Refusal(packet.saveData, RulesOf(Server), out var failure);
        if (refusal != null)
        {
            // The exception's type only: its message can quote the upload.
            var stopped = failure == null ? "" : $" The reading stopped on {failure.FullName}.";
            ServerLog.Error($"Bootstrap: refused a save.zip upload: {refusal} Nothing was stored.{stopped}");
            connection.Send(StatePacket(Server, refusal));
            return;
        }

        var tempPath = SavePath + ".tmp";
        File.WriteAllBytes(tempPath, packet.saveData);

        File.Delete(SavePath);
        File.Move(tempPath, SavePath);

        ServerLog.Log("Bootstrap: wrote save.zip. Configuration complete; stopping server.");

        // The uploader's game reported Workshop ids for the planned list when it joined; they count now. save.zip is
        // written, so a failure here is logged and the bootstrap still finishes.
        if (Player is { } uploader)
        {
            try
            {
                Server.plannedMods?.CommitUpload(uploader);
            }
            catch (Exception e)
            {
                ServerLog.Error($"Mods: could not record the uploader's Workshop ids: {e.GetType().Name}.");
            }
        }

        foreach (var player in Server.JoinedPlayers.ToList())
            player.conn.Send(new ServerDisconnectPacket { reason = MpDisconnectReason.BootstrapCompleted, data = Array.Empty<byte>() });

        ResetUploadState();
        Server.running = false;
        Server.TryStop();
    }

    [FragmentedPacketHandler(Packets.Client_BootstrapSave)]
    public void HandleWorldDataFragment(FragmentedPacket packet)
    {
        if (packet.ReceivedPartsCount == 1)
        {
            ServerLog.Log($"Bootstrap: upload start ({packet.ExpectedSize} bytes)");
        }
    }

    [PacketHandler(Packets.Client_Cursor)]
    public void HandleCursor(ByteReader data)
    {
        data.ReadByte();
        data.ReadByte();
    }

    private static bool SettingsMissing() => !File.Exists(SettingsPath);
    private static bool SaveMissing() => !File.Exists(SavePath);

    private bool IsConfigurator() => configuratorUsername == connection.username;

    private static void ResetUploadState() => configuratorUsername = null;
}
