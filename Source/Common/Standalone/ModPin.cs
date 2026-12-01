using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

public enum JoinDecision { Proceed, Replace, Refuse }

public sealed class ModPinException(string reason) : Exception(reason);

/// <summary>
/// The pinned mod and def reference of a standalone server: modpin.bin, who may supply or replace it, and the
/// mismatch report limit. Everything runs on the server thread.
/// </summary>
public sealed class ModPin
{
    public const string FileName = "modpin.bin", BadFileName = "modpin.bin.bad";
    public const string BuildFileName = "modpin.build";
    public const string PrevFileName = "modpin.bin.prev";

    public const string NoReferenceText = "The server has no mod reference yet. An admin must join first.";
    public const string NewBuildText =
        "The server runs a new build of the mod and waits for an admin to join once. Try again in a few minutes.";
    public const string WaitsForAdminText = "The server waits for an admin's first join after a build change.";
    public const string JoinTooSlowText =
        "Your join did not finish in time, so the server did not pin your mod list. Join again to pin it.";
    private const string PinsAgain = ", so the first verified admin login pins the mod reference again.";

    private const int FormatVersion = 1;
    private const int HeaderBytes = 24;      // magic, format, pinnedUtc and the length of pinnedBy, before pinnedBy
    private const int HashBytes = 32;
    private const string ListedChangedText =
        "The server's mod list changed. Restart the game with the new mods and join again.";
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MPMODPIN");
    private static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public sealed record PinFile(DateTime PinnedUtc, string PinnedBy, byte[] Payload, ClientInitDataPacket Packet);

    private readonly MultiplayerServer server;
    private readonly string dataDir;

    private PinFile? pinFile;
    private ServerPlayer? pendingSupplier;
    private ClientInitDataPacket pendingPacket;
    private int pendingMinutes;
    private int pendingSecondsLeft;
    private long seconds;
    private long? lastRefusalAt;
    private string? armedName;
    private string? armedKey;
    private int armedSecondsLeft;
    private bool armedNoticeGiven;
    private readonly Dictionary<string, long> mismatchReports = new();

    public ModPin(MultiplayerServer server, string dataDir)
    {
        this.server = server;
        this.dataDir = dataDir;
    }

    public string FilePath => Path.Combine(dataDir, FileName);

    /// <summary>modpin.build beside modpin.bin: the build that wrote the pin and the SHA-256 of that modpin.bin.</summary>
    public string BuildFilePath => Path.Combine(dataDir, BuildFileName);

    /// <summary>modpin.bin.prev: the modpin.bin that the last re-pin after a build change replaced.</summary>
    public string PrevFilePath => Path.Combine(dataDir, PrevFileName);

    /// <summary>
    /// The joiner whose mod list waits in memory after a build change. It is pinned when that join reaches
    /// Client_WorldRequest (I-1 of the Task 9 review).
    /// </summary>
    public string? PendingBy => pendingSupplier?.Username;

    /// <summary>
    /// True when the start found a modpin.bin that modpin.build does not vouch for: another build, or a modpin.build
    /// that is missing, unreadable, empty, without a hash or with the hash of another modpin.bin. The server holds no
    /// reference and keeps the file until the first verified admin pins again.
    /// </summary>
    public bool BuildChanged { get; private set; }

    /// <summary>
    /// True while the server waits after a build change: it holds no reference, or the list of the first admin waits
    /// for their join to finish. A list left in memory by a failed store is a reference, so the wait is over. With pin
    /// Off nobody waits (N-2 of the Task 9 re-review).
    /// </summary>
    public bool WaitsForAdmin => PinOn && BuildChanged && (server.InitData == null || pendingSupplier != null);

    /// <summary>
    /// True when Decide would not refuse a joiner who is not an admin for want of a reference. With pin On that is a
    /// reference in memory that no admin's join still has to finish. Otherwise it is a reference in memory, or no admin
    /// account that has to supply it.
    /// </summary>
    public bool AdmitsEveryone => PinOn
        ? server.InitData != null && pendingSupplier == null
        : server.InitData != null || !AdminSuppliesWithPinOff;

    /// <summary>The text a joiner gets when Decide refuses it.</summary>
    public string RefusalText => PinOn && BuildChanged ? NewBuildText : NoReferenceText;

    public const string PinOffWithAccountsText =
        "Mods: pin is \"Off\" with accounts on. Once an account is an admin, the first join after each start must be a " +
        "verified admin's, because that join supplies the mod reference with its dev-only and admin-only command " +
        "lists. pin = \"On\" keeps the reference across restarts.";

    /// <summary>The server's data folder, where modpin.bin and the modlist.json export live.</summary>
    public string DataDir => dataDir;

    // Deviation 11: unit tests replace it; the default is what a real login gives.
    internal Func<ServerPlayer, bool> IsVerified = p => p.Identity is { Verified: true };

    public bool Pinned => pinFile != null;
    public string? PinnedBy => pinFile?.PinnedBy;
    public DateTime? PinnedUtc => pinFile?.PinnedUtc;
    public string? SuppliedBy { get; private set; }
    public string? ArmedName => armedName;
    public int ArmedSecondsLeft => armedName == null ? 0 : armedSecondsLeft;

    /// <summary>The number of accounts in the mismatch table.</summary>
    internal int MismatchTableCount => mismatchReports.Count;

    // Bootstrap mode counts as pin Off in every member: the pin is neither loaded nor written then.
    private bool PinOn => HistorySettings.Of(server).Mods.Pin == PinMode.On && !server.BootstrapMode;

    // --- The file ---

    public static byte[] Encode(byte[] payload, string pinnedBy, DateTime pinnedUtc)
    {
        var name = Encoding.UTF8.GetBytes(pinnedBy);
        if (name.Length > HistoryLimits.MaxModPinNameBytes)
            throw new ArgumentException("pinnedBy is over " + HistoryLimits.MaxModPinNameBytes + " bytes");

        using var body = new MemoryStream();
        using (var w = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write((long)(pinnedUtc.ToUniversalTime() - Epoch).TotalSeconds);
            w.Write(name.Length);
            w.Write(name);
            w.Write(payload.Length);
            w.Write(payload);
        }

        var bytes = body.ToArray();
        using var sha = SHA256.Create();
        return bytes.Concat(sha.ComputeHash(bytes)).ToArray();
    }

    public static PinFile Decode(byte[] file)
    {
        if (file.Length > HistoryLimits.MaxModPinBytes) throw new ModPinException("it is over 8 MiB");
        if (file.Length < HeaderBytes + 4 + HashBytes) throw new ModPinException("it is cut short");
        if (!file.Take(Magic.Length).SequenceEqual(Magic)) throw new ModPinException("the magic is wrong");

        using var r = new BinaryReader(new MemoryStream(file, 0, file.Length - HashBytes));
        r.ReadBytes(Magic.Length);
        var format = r.ReadInt32();
        if (format != FormatVersion) throw new ModPinException($"format {format} is not {FormatVersion}");

        using (var sha = SHA256.Create())
        {
            var expected = sha.ComputeHash(file, 0, file.Length - HashBytes);
            if (!expected.SequenceEqual(file.Skip(file.Length - HashBytes)))
                throw new ModPinException("the hash does not match");
        }

        var seconds = r.ReadInt64();
        var nameLength = r.ReadInt32();
        if (nameLength < 0 || nameLength > HistoryLimits.MaxModPinNameBytes || nameLength > Left(r))
            throw new ModPinException("it is cut short");
        var pinnedBy = Encoding.UTF8.GetString(r.ReadBytes(nameLength));
        if (Left(r) < 4) throw new ModPinException("it is cut short");
        var payloadLength = r.ReadInt32();
        if (payloadLength < 0 || payloadLength != Left(r)) throw new ModPinException("the payload does not bind");
        var payload = r.ReadBytes(payloadLength);

        ClientInitDataPacket packet;
        try
        {
            packet = BinderOf.Identity<ClientInitDataPacket>().Deserialize(payload);
        }
        catch (Exception)
        {
            throw new ModPinException("the payload does not bind");
        }

        DateTime utc;
        try
        {
            utc = Epoch.AddSeconds(seconds);
        }
        catch (Exception)
        {
            throw new ModPinException("it is cut short");
        }

        return new PinFile(utc, pinnedBy, payload, packet);
    }

    private static long Left(BinaryReader r) => r.BaseStream.Length - r.BaseStream.Position;

    public static byte[] PayloadOf(ClientInitDataPacket packet) => packet.Serialize().data;

    public static string HashOf(ClientInitDataPacket packet) => HistoryText.Sha256Hex(PayloadOf(packet));

    public static ServerInitData InitDataOf(ClientInitDataPacket packet) =>
        ServerInitData.FromNet(packet) with { ModsHash = HashOf(packet) };

    // --- Start ---

    /// <summary>
    /// M1, or M2 and the rename. Nothing in bootstrap mode or with pin Off, and no file or directory is created. A pin
    /// that modpin.build does not vouch for is not loaded: modpin.bin stays on disk and the first verified admin login
    /// pins again (spec 6.5b). modpin.build vouches when it names this build and the SHA-256 of this modpin.bin. A pin
    /// without modpin.build (every pin made before Task 9) counts as another build too (I-1 of the whole-branch
    /// review): its list may name the upstream id, so no joiner may meet it before the first verified admin pins again.
    /// A pin whose RimWorld version has another line than this build's is treated the same way (T6a final review I-1).
    /// </summary>
    public void LoadAtStart()
    {
        if (!PinOn) return;
        if (!File.Exists(FilePath)) return;

        BuildChanged = false;
        if (!File.Exists(BuildFilePath))
        {
            ToAnotherBuild("Mods: modpin.bin has no modpin.build beside it" + PinsAgain);
            return;
        }

        if (!TryReadBuild(out var build, out var recordedHash))
        {
            BuildChanged = true;
            return;
        }

        if (build != MpVersion.Version)
        {
            ToAnotherBuild($"Mods: modpin.bin was pinned on build {HistoryText.Clean(build)}. This server runs " +
                           $"{MpVersion.Version}{PinsAgain}");
            return;
        }

        if (recordedHash == null)
        {
            ToAnotherBuild("Mods: modpin.build holds no hash of modpin.bin" + PinsAgain);
            return;
        }

        PinFile decoded;
        ServerInitData initData;
        try
        {
            if (new FileInfo(FilePath).Length > HistoryLimits.MaxModPinBytes)
                throw new ModPinException("it is over 8 MiB");
            var bytes = File.ReadAllBytes(FilePath);
            if (!string.Equals(HistoryText.Sha256Hex(bytes), recordedHash, StringComparison.OrdinalIgnoreCase))
            {
                ToAnotherBuild("Mods: modpin.build describes another modpin.bin" + PinsAgain);
                return;
            }

            decoded = Decode(bytes);
            // A reference of another RimWorld line is not loaded. modpin.bin stays on disk, and the server waits for
            // an admin as after a build change.
            if (OfAnotherLine(decoded.Packet))
            {
                ToAnotherBuild($"Mods: modpin.bin holds a mod reference for RimWorld " +
                               $"{HistoryText.Clean(decoded.Packet.rwVersion)}. This server is for RimWorld " +
                               $"{GameLine.Name}{PinsAgain}");
                return;
            }

            try
            {
                initData = InitDataOf(decoded.Packet);
            }
            catch (Exception)
            {
                throw new ModPinException("the mod list does not decode");
            }
        }
        catch (ModPinException e)
        {
            SetAside(e.Message);
            return;
        }
        catch (Exception e)
        {
            SetAside(e.GetType().Name);
            return;
        }

        pinFile = decoded;
        server.SetInitData(initData);
        ServerLog.Log($"Mods: loaded the pinned mod reference ({Describe(decoded.Packet)}, pinned by " +
                      $"{HistoryText.Clean(decoded.PinnedBy)} on {HistoryText.Utc(decoded.PinnedUtc)}, " +
                      $"hash {H8(initData.ModsHash)}).");
    }

    private void ToAnotherBuild(string line)
    {
        BuildChanged = true;
        ServerLog.Log(line);
    }

    /// <summary>
    /// After a reload (N5 of the plan 2 review): with pin On, no reference in memory and modpin.bin on disk, loads the
    /// file as a start with pin On does (M1, or M2 and the rename), before a first admin could supply a list that
    /// replaces it. A reference in memory stays as it is (spec 3.8).
    /// </summary>
    public void AfterReload()
    {
        if (pinFile != null || server.InitData != null) return;
        LoadAtStart();
    }

    // modpin.build: the build on its first line and the SHA-256 of modpin.bin on its second. A file with one line (the
    // format of this branch's first commit) gives a null hash. False, with the line logged, when the file cannot be
    // read or is empty (I-2 and M-8 of the Task 9 review): such a file vouches for no build.
    private bool TryReadBuild(out string build, out string? hash)
    {
        build = "";
        hash = null;
        string text;
        try
        {
            text = File.ReadAllText(BuildFilePath);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not read modpin.build: {e.GetType().Name}{PinsAgain}");
            return false;
        }

        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length == 0)
        {
            ServerLog.Log("Mods: modpin.build is empty" + PinsAgain);
            return false;
        }

        build = lines[0];
        if (lines.Length == 2 && lines[1].Length == 64 && lines[1].All(Uri.IsHexDigit))
            hash = lines[1];
        return true;
    }

    private void SetAside(string reason)
    {
        ServerLog.Error($"Mods: modpin.bin is unreadable ({reason}). It is kept as modpin.bin.bad and the server has no mod reference.");
        try
        {
            var bad = Path.Combine(dataDir, BadFileName);
            if (File.Exists(bad)) File.Delete(bad);
            File.Move(FilePath, bad);
        }
        catch (Exception)
        {
            // The server starts without a reference either way.
        }
    }

    /// <summary>
    /// M11: one line when pin is On and accounts are off. With pin Off and accounts on, outside bootstrap mode, the line
    /// that says who supplies the reference (final sweep M-2). The caller runs it once per start and per reload.
    /// </summary>
    public void LogNeedsAccounts()
    {
        var accounts = server.standaloneSettings.Identity.Accounts;
        if (HistorySettings.Of(server).Mods.Pin != PinMode.On)
        {
            if (accounts && !server.BootstrapMode) ServerLog.Log(PinOffWithAccountsText);
            WarnIfSuppliedByANonAdmin();
            return;
        }

        if (accounts) return;
        ServerLog.Log("Mods: pin = \"On\" needs accounts. Without accounts nobody is a verified admin and every joiner is refused.");
    }

    // --- Time ---

    public void OnSecond()
    {
        seconds++;

        if (armedName != null && --armedSecondsLeft <= 0)
        {
            ServerLog.Log($"Mods: the arming for {armedName} ended unused.");
            Disarm();
        }

        if (pendingSupplier != null && --pendingSecondsLeft <= 0)
            TimeOutPending();

        if (mismatchReports.Count > 0)
            foreach (var key in mismatchReports.Where(e => seconds - e.Value >= HistoryLimits.MismatchReportSeconds)
                         .Select(e => e.Key).ToList())
                mismatchReports.Remove(key);
    }

    // --- Arming ---

    /// <summary>M4 and mods.armed. Replaces an earlier arming.</summary>
    public void Arm(string name, string who)
    {
        var minutes = HistorySettings.Of(server).Mods.ArmMinutes;
        armedName = HistoryText.Clean(name);
        armedKey = name.ToLowerInvariant();
        armedSecondsLeft = minutes * 60;
        armedNoticeGiven = false;
        var text = $"Mods: armed by {HistoryText.Clean(who)}. The next verified login of {armedName} within " +
                   $"{minutes} minutes replaces the mod reference.";
        ServerLog.Log(text);
        server.events.Raise("mods.armed", text, data: new Dictionary<string, string>
        {
            ["name"] = armedName,
            ["minutes"] = minutes.ToString()
        });
    }

    private void Disarm()
    {
        armedName = null;
        armedKey = null;
        armedSecondsLeft = 0;
        armedNoticeGiven = false;
    }

    private static string KeyOf(ServerPlayer player) =>
        player.Identity?.Key ?? (player.Username ?? "").ToLowerInvariant();

    private bool HasArmedKey(ServerPlayer player) => armedKey != null && KeyOf(player) == armedKey;

    // Decide's rule for a joiner when the server has no reference and pin is On: such a joiner may supply it.
    private bool MaySupplyWithPinOn(ServerPlayer player) => player.IsAdmin || (HasArmedKey(player) && IsVerified(player));

    // --- The join ---

    public JoinDecision Decide(ServerPlayer joiner)
    {
        if (!PinOn)
            return server.InitData == null && AdminSuppliesWithPinOff && !joiner.IsAdmin
                ? RefuseWithoutReference(joiner)
                : JoinDecision.Proceed;

        if (pendingSupplier != null)
        {
            var refused = HistoryText.Clean(joiner.Username);
            if (lastRefusalAt == null || seconds - lastRefusalAt >= 60)
            {
                lastRefusalAt = seconds;
                ServerLog.Log($"Mods: refused {refused}: the server waits for " +
                              $"{HistoryText.Clean(pendingSupplier.Username)} to finish joining on this build.");
            }

            return JoinDecision.Refuse;
        }

        var armed = HasArmedKey(joiner);
        var verified = IsVerified(joiner);

        if (server.InitData == null)
        {
            if (MaySupplyWithPinOn(joiner)) return JoinDecision.Proceed;

            if (armed) NoteUnverifiedArmed(joiner);
            return RefuseWithoutReference(joiner);
        }

        if (!armed) return JoinDecision.Proceed;
        if (verified) return JoinDecision.Replace;
        NoteUnverifiedArmed(joiner);
        return JoinDecision.Proceed;
    }

    /// <summary>
    /// Final sweep M-2: the reference that a join supplies carries the dev-only and admin-only command lists that
    /// CommandHandler enforces. With pin Off the server keeps nothing across a start, so on a server with accounts and
    /// an admin account that may log in, the first join after a start must be a verified admin's, as with pin On.
    /// Without such an account nobody is a verified admin, and the first joiner supplies the reference as before.
    /// </summary>
    private bool AdminSuppliesWithPinOff =>
        !server.BootstrapMode && server.accounts is { } accounts && accounts.All.Any(a => a.Admin && !a.Banned);

    private JoinDecision RefuseWithoutReference(ServerPlayer joiner)
    {
        var name = HistoryText.Clean(joiner.Username);
        if (lastRefusalAt == null || seconds - lastRefusalAt >= 60)
        {
            lastRefusalAt = seconds;
            ServerLog.Log($"Mods: refused {name}: the server has no mod reference and {name} is not a verified admin.");
        }

        return JoinDecision.Refuse;
    }

    // M10, once per arming.
    private void NoteUnverifiedArmed(ServerPlayer joiner)
    {
        if (armedNoticeGiven) return;
        armedNoticeGiven = true;
        ServerLog.Log($"Mods: {HistoryText.Clean(joiner.Username)} logged in while armed and is not verified. The arming stays.");
    }

    // --- Supply and replace ---

    /// <summary>
    /// M3, a store when pin is On and not in bootstrap mode, mods.pinned, and the supplier's arming ends. Nothing of
    /// that when a pin file is loaded (r1-m4): a reload that turned pin On loaded modpin.bin while this joiner's list was
    /// on its way, so the file is the reference in memory and the joiner, who passed the pin while it was Off and need
    /// not be an admin, must not replace it on disk. With pin On and no file loaded, the list is pinned only for a
    /// supplier that Decide lets supply with pin On: an admin, or the armed account's verified login (spec 3.6 and
    /// 3.14), checked again when the list arrives. Anyone else passed the pin while it was Off and a reload turned it
    /// On with no usable modpin.bin to load while the list was on its way, or lost the role or the arming meanwhile;
    /// that list stays in memory unpinned, as a first joiner's reference does after a reload from Off to On (spec 3.8),
    /// with no mods.pinned event (F-2 of the round 1 final review).
    /// </summary>
    public void OnSupplied(ServerPlayer supplier, ClientInitDataPacket packet)
    {
        var name = HistoryText.Clean(supplier.Username);
        if (pinFile != null)
        {
            ServerLog.Log($"Mods: modpin.bin was loaded while {name} was sending a mod list, so that list is not used. " +
                          "The pinned reference stays.");
            return;
        }

        SuppliedBy = supplier.Username;
        suppliedByAdmin = supplier.IsAdmin;
        if (PinOn && !MaySupplyWithPinOn(supplier))
        {
            ServerLog.Log($"Mods: {name} supplied the mod reference ({Describe(packet)}, hash {H8(HashOf(packet))}). " +
                          NotPinned(name));
            return;
        }

        // After a build change the list waits in memory until this join reaches Client_WorldRequest (OnWorldRequest),
        // for armMinutes at most (N-4 of the Task 9 re-review).
        if (PinOn && BuildChanged)
        {
            pendingSupplier = supplier;
            pendingPacket = packet;
            pendingMinutes = HistorySettings.Of(server).Mods.ArmMinutes;
            pendingSecondsLeft = pendingMinutes * 60;
            ServerLog.Log($"Mods: {name} supplied the mod reference ({Describe(packet)}, hash {H8(HashOf(packet))}). " +
                          $"It is pinned when {name} finishes joining on this build.");
            return;
        }

        var pinOn = HistorySettings.Of(server).Mods.Pin == PinMode.On;

        var stored = false;
        var pinnedUtc = server.UtcNow();
        if (PinOn)
            stored = TryStore(supplier, packet, pinnedUtc);

        ServerLog.Log($"Mods: {name} supplied the mod reference ({Describe(packet)}, hash {H8(HashOf(packet))})." +
                      (stored ? " It is pinned." : ""));
        if (pinOn) RaisePinned(packet, name, stored);
        if (HasArmedKey(supplier)) Disarm();
        WarnIfSuppliedByANonAdmin();
    }

    // Whether the player named by SuppliedBy was a verified admin when the list arrived.
    private bool suppliedByAdmin;

    /// <summary>
    /// Final sweep M-2, review of lane B: with pin Off, a list that a non-admin supplied before the server had an admin
    /// account (the steps of "Turning accounts on"), or while a reload added the first admin, stays in memory until the
    /// next start. The start and each reload, and a supply in that state, log one line that names the supplier and asks
    /// for a restart, after which an admin's join supplies the list.
    /// </summary>
    private void WarnIfSuppliedByANonAdmin()
    {
        if (PinOn || !AdminSuppliesWithPinOff || server.InitData == null || SuppliedBy == null || suppliedByAdmin)
            return;
        ServerLog.Log($"Mods: the mod reference in memory, with its dev-only and admin-only command lists, came from " +
                      $"{HistoryText.Clean(SuppliedBy)}, who was not a verified admin. Restart the server, so that an " +
                      "admin's join supplies it.");
    }

    /// <summary>
    /// The joiner reached Client_WorldRequest, so their client passed its build check against this server's build. When
    /// their list waits after a build change, it is pinned now: the previous modpin.bin is kept as modpin.bin.prev, then
    /// modpin.bin and modpin.build are written. With pin Off by now (a reload), the list stays in memory unpinned. The
    /// right to pin is checked again here (N-1 of the Task 9 re-review): the player may have sat at a dialog for minutes
    /// while their arming ran out or their admin role was taken away. Then the list stays in memory unpinned, as OnSupplied
    /// leaves it for such a player, and the next start waits for an admin again.
    /// </summary>
    public void OnWorldRequest(ServerPlayer player)
    {
        if (pendingSupplier == null || !ReferenceEquals(pendingSupplier, player)) return;
        var packet = pendingPacket;
        pendingSupplier = null;
        pendingPacket = default;
        if (!PinOn) return;

        var name = HistoryText.Clean(player.Username);
        if (!MaySupplyWithPinOn(player))
        {
            ServerLog.Log($"Mods: {name} joined on this build. " + NotPinned(name));
            return;
        }

        KeepPrevious();
        var stored = TryStore(player, packet, server.UtcNow());
        ServerLog.Log($"Mods: {name} joined on this build." + (stored ? " The mod reference is pinned." : ""));
        RaisePinned(packet, name, stored);
        if (HasArmedKey(player)) Disarm();
    }

    /// <summary>
    /// A player left. When their list waited after a build change, nothing is stored and the server drops that list, so
    /// it waits for an admin again. The other players can only be logins that passed Decide while the server held no
    /// reference and were checked against that list. They are disconnected with NewBuildText.
    /// </summary>
    public void OnLeft(ServerPlayer player)
    {
        if (pendingSupplier == null || !ReferenceEquals(pendingSupplier, player)) return;
        pendingSupplier = null;
        pendingPacket = default;
        if (!PinOn) return;

        DropPendingList($"Mods: {HistoryText.Clean(player.Username)} left before the join finished on this build. " +
                        "Nothing was pinned, and the server waits for an admin again.");
    }

    /// <summary>
    /// N-4 of the Task 9 re-review: the pending supplier did not reach Client_WorldRequest within armMinutes. While their
    /// list waits every other joiner is refused, so the server drops it, disconnects them with JoinTooSlowText and the
    /// others on that list with NewBuildText, and waits for an admin again. With pin Off by now nobody is refused, so
    /// the list stays in memory unpinned, as OnWorldRequest leaves it.
    /// </summary>
    private void TimeOutPending()
    {
        var player = pendingSupplier!;
        pendingSupplier = null;
        pendingPacket = default;
        if (!PinOn) return;

        // The supplier goes first and with their own text. Their leave finds no pending list, so OnLeft does nothing.
        DropPendingList($"Mods: {HistoryText.Clean(player.Username)} did not finish joining within {pendingMinutes} " +
                        "minutes. Nothing was pinned, and the server waits for an admin again.",
            () => player.Disconnect(JoinTooSlowText));
    }

    private void DropPendingList(string line, Action? first = null)
    {
        server.ClearInitData();
        SuppliedBy = null;
        ServerLog.Log(line);
        first?.Invoke();

        // A login that passed Decide before the list arrived was checked against it. It joins again on the next list.
        foreach (var other in server.playerManager.Players.Where(p => p.Username != null).ToList())
            other.Disconnect(NewBuildText);
    }

    // M-5 of the Task 9 review: one copy of the pin that a re-pin after a build change replaces.
    private void KeepPrevious()
    {
        try
        {
            if (File.Exists(FilePath)) File.Copy(FilePath, PrevFilePath, overwrite: true);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not keep modpin.bin as modpin.bin.prev: {e.GetType().Name}.");
        }
    }

    // The end of M3, and of M5 for a replacement that is not pinned (V-3 of hardening round 2's code review: an armed
    // login that is not verified is the armed account, so the line names the verified login).
    private static string NotPinned(string name) =>
        $"It is not pinned, because {name} is neither a verified admin nor the armed account's verified login.";

    /// <summary>
    /// False after M8, and in bootstrap mode or with pin Off, which store nothing. Else spec 3.6 step 5. Decide gave
    /// Replace to the armed account's verified login; the rule is checked again when the list arrives, as OnSupplied
    /// checks it (B3 and V-2 of hardening round 2's verify round). While the list was on its way an admin may have
    /// armed another name, the arming may have run out, or a reload may have left the login unverified. A supplier
    /// that may no longer supply with pin On replaces the reference in memory only: modpin.bin keeps the old pin,
    /// which the next start loads, no mods.pinned is raised, and the arming, a newer one or the supplier's own, stays.
    /// Only the supplier's own arming ends with its replacement.
    /// </summary>
    public bool Replace(ServerPlayer supplier, ClientInitDataPacket packet)
    {
        if (!PinOn) return false;

        var name = HistoryText.Clean(supplier.Username);

        // ServerJoiningState refuses such a supplier before it gets here. This keeps the rule for any other caller.
        if (OfAnotherLine(packet))
        {
            ServerLog.Log($"Mods: the mod list of {name} is for RimWorld {HistoryText.Clean(packet.rwVersion)}. This " +
                          $"server is for RimWorld {GameLine.Name}, so the mod reference stays as it is.");
            return false;
        }

        ServerInitData initData;
        try
        {
            initData = InitDataOf(packet);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: the supplied mod reference of {name} is not usable ({e.GetType().Name}). Nothing was written.");
            return false;
        }

        var pinned = MaySupplyWithPinOn(supplier);
        if (pinned)
        {
            // The world as it stands before the new reference is pinned. A failed keep never stops a re-pin.
            server.history?.KeepAuto("auto-pin", int.MaxValue, "pin");
            if (!TryStore(supplier, packet, server.UtcNow())) return false;
            if (HasArmedKey(supplier)) Disarm();
        }
        else
        {
            pinFile = null;
        }

        server.SetInitData(initData);
        SuppliedBy = supplier.Username;

        var others = server.playerManager.Players
            .Where(p => !ReferenceEquals(p, supplier) && p.Username != null).ToList();
        foreach (var other in others)
            other.Disconnect(ListedChangedText);

        ServerLog.Log($"Mods: {name} replaced the mod reference ({Describe(packet)}, hash {H8(HashOf(packet))}). " +
                      (pinned ? "" : NotPinned(name) + " ") + $"Disconnected {others.Count} other players.");
        if (pinned) RaisePinned(packet, name, true);
        return true;
    }

    // modpin.bin first, then modpin.build. A failed modpin.bin write changes neither file. A failed modpin.build write
    // leaves no modpin.build, or an older one that names another build or the hash of another modpin.bin, so the next
    // start waits for an admin again (M-5 of the whole-branch review).
    private bool TryStore(ServerPlayer supplier, ClientInitDataPacket packet, DateTime utc)
    {
        byte[] bytes;
        try
        {
            var by = Truncate(supplier.Username, HistoryLimits.MaxModPinNameBytes);
            var payload = PayloadOf(packet);
            bytes = Encode(payload, by, utc);
            AtomicFile.Write(FilePath, bytes, secret: true);
            pinFile = new PinFile(utc, by, payload, packet);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not write modpin.bin: {e.GetType().Name}.");
            return false;
        }

        BuildChanged = false;
        try
        {
            AtomicFile.WriteText(BuildFilePath, MpVersion.Version + "\n" + HistoryText.Sha256Hex(bytes) + "\n");
        }
        catch (Exception e)
        {
            ServerLog.Error($"Mods: could not write modpin.build: {e.GetType().Name}.");
        }

        return true;
    }

    // Every caller decoded the packet's mod list before (InitDataOf), so Mods reads here.
    private void RaisePinned(ClientInitDataPacket packet, string name, bool stored)
    {
        server.events.Raise("mods.pinned", $"Mods: the mod reference was pinned by {name}.",
            data: new Dictionary<string, string>
            {
                ["hash"] = HashOf(packet),
                ["by"] = name,
                ["stored"] = stored ? "true" : "false"
            });
        if (stored) server.plannedMods?.OnPinned(packet.Mods);
    }

    // --- Mismatch reports ---

    /// <summary>True at most once per account per 600 seconds.</summary>
    public bool ShouldReportMismatch(ServerPlayer joiner)
    {
        var key = KeyOf(joiner);
        if (mismatchReports.TryGetValue(key, out var last) &&
            seconds - last < HistoryLimits.MismatchReportSeconds)
            return false;
        mismatchReports[key] = seconds;
        return true;
    }

    // --- Text ---

    private static string Describe(ClientInitDataPacket packet) =>
        $"RimWorld {HistoryText.Clean(packet.rwVersion)}, {packet.defInfos?.Length ?? 0} def types";

    // True when the list's RimWorld version has a line other than this build's (GameLineTexts.JoinerOfAnotherLine).
    private static bool OfAnotherLine(ClientInitDataPacket packet) =>
        GameLineTexts.JoinerOfAnotherLine(packet.rwVersion) != null;

    private static string H8(string hash) => hash.Length > 8 ? hash.Substring(0, 8) : hash;

    private static string Truncate(string text, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? "");
        if (bytes.Length <= maxBytes) return text ?? "";
        var cut = maxBytes;
        while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
        return Encoding.UTF8.GetString(bytes, 0, cut);
    }
}
