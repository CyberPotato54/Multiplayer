using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("mods", Description = "Show the server mod list summary.",
    Usage = "mods [page] [amount] | mods status | mods pin <player> | mods export | mods plan reload|clear | mods diff")]
public class ModsCommand : ChatCommand
{
    private const string ListUsage = "Usage: mods [page] [amount]";

    public override CommandAccess Access => CommandAccess.Everyone;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        if (args.Count > 0)
        {
            if (args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                Status(context);
                return;
            }

            if (args[0].Equals("pin", StringComparison.OrdinalIgnoreCase))
            {
                Pin(context);
                return;
            }

            if (args[0].Equals("export", StringComparison.OrdinalIgnoreCase))
            {
                Export(context);
                return;
            }

            if (args[0].Equals("plan", StringComparison.OrdinalIgnoreCase))
            {
                Plan(context);
                return;
            }

            if (args[0].Equals("diff", StringComparison.OrdinalIgnoreCase))
            {
                Diff(context);
                return;
            }
        }

        var page = 1;
        var amount = 20;
        if (args.Count > 2 ||
            (args.Count > 0 && !TryInt(args[0], out page)) ||
            (args.Count > 1 && !TryInt(args[1], out amount)) ||
            page < 1 || amount < 1)
        {
            context.Source.SendMsg(ListUsage);
            return;
        }

        List(context, page, amount);
    }

    private static bool TryInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private void Status(ChatCommandContext context)
    {
        var pin = Server.modPin;
        if (!Server.IsStandaloneServer || pin == null)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        var initData = Server.InitData;
        if (initData == null)
            context.Source.SendMsg("Mod reference: none yet.");
        else
        {
            var what = $"RimWorld {HistoryText.Clean(initData.RwVersion)}, " +
                       $"{initData.DefInfos.Count.ToString(CultureInfo.InvariantCulture)} def types, " +
                       $"hash {H8(initData.ModsHash)}.";
            if (pin.Pinned)
                context.Source.SendMsg($"Mod reference: pinned by {HistoryText.Clean(pin.PinnedBy)} on " +
                                       $"{HistoryText.Utc(pin.PinnedUtc!.Value)}. {what}");
            else
                context.Source.SendMsg($"Mod reference: supplied by {HistoryText.Clean(pin.SuppliedBy)} at this " +
                                       $"start, not pinned. {what}");
        }

        if (pin.WaitsForAdmin)
            context.Source.SendMsg(ModPin.WaitsForAdminText);

        if (pin.ArmedName != null && CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            var minutes = (pin.ArmedSecondsLeft + 59) / 60;
            context.Source.SendMsg($"Armed: the next verified login of {pin.ArmedName} within " +
                                   $"{minutes.ToString(CultureInfo.InvariantCulture)} minutes replaces it.");
        }

        var plannedLines = Server.plannedMods?.StatusLines();
        if (plannedLines != null)
            foreach (var line in plannedLines)
                context.Source.SendMsg(line);
    }

    private void Plan(ChatCommandContext context)
    {
        var planned = Server.plannedMods;
        if (!Server.IsStandaloneServer || planned == null)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        var args = context.RawArgs;
        var reload = args.Count == 2 && args[1].Equals("reload", StringComparison.OrdinalIgnoreCase);
        var clear = args.Count == 2 && args[1].Equals("clear", StringComparison.OrdinalIgnoreCase);
        if (!reload && !clear)
        {
            CommandReply.Fail(context, "Usage: mods plan reload | mods plan clear");
            return;
        }

        if (reload)
        {
            planned.Load();
            var lines = planned.StatusLines();
            if (lines.Count == 0)
                context.Source.SendMsg(
                    $"Planned list: none. Copy the exported mod list to /data/{PlannedModListFile.FileName}.");
            else
                foreach (var line in lines)
                    context.Source.SendMsg(line);
            return;
        }

        if (planned.Clear())
            context.Source.SendMsg("Removed the planned list.");
        else
            CommandReply.Fail(context, "Could not remove the planned list. The server log says why.");
    }

    private static int diffRunning;

    /// <summary>
    /// mods diff: the planned list against the pinned reference and the stored world. Reads the pin and the world and changes
    /// nothing. The scan of the world runs on a worker thread; its lines arrive through the server's queue, and are also in
    /// the log and in audit/modsdiff.txt, so a source that has gone still gets them.
    /// </summary>
    private void Diff(ChatCommandContext context)
    {
        var planned = Server.plannedMods;
        if (!Server.IsStandaloneServer || planned == null || Server.history == null)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        if (context.RawArgs.Count != 1)
        {
            CommandReply.Fail(context, ModDiffTexts.Usage);
            return;
        }

        if (!planned.Present)
        {
            CommandReply.Fail(context, ModDiffTexts.NoPlanned);
            return;
        }

        var initData = Server.InitData;
        if (initData == null)
        {
            CommandReply.Fail(context, ModDiffTexts.NoReference);
            return;
        }

        if (System.Threading.Interlocked.CompareExchange(ref diffRunning, 1, 0) != 0)
        {
            CommandReply.Fail(context, ModDiffTexts.Running);
            return;
        }

        ModDiffInput input;
        System.Collections.Generic.List<(string Label, byte[] Data)> arrays;
        System.Collections.Generic.IReadOnlyCollection<string> hints;
        try
        {
            var pinned = initData.Mods.Select(m => new DiffMod(m.packageIdNonUnique ?? "", m.name ?? "",
                (m.files ?? new System.Collections.Generic.List<Multiplayer.Common.Networking.Packet.ClientInitDataPacket.ModFile>()).Select(f => f.path ?? "").ToList()))
                .ToList();
            var plan = planned.Entries.Select(e => new DiffMod(e.PackageId, e.Name ?? e.PackageId, new System.Collections.Generic.List<string>())).ToList();
            var (_, removed, _) = ModDiff.Compare(pinned, plan);
            hints = removed.SelectMany(ModDiff.HintsOf).Distinct(StringComparer.Ordinal).ToList();

            // Copies of the references on the server thread; a join point replaces the arrays and never edits them.
            arrays = new System.Collections.Generic.List<(string, byte[])>();
            var world = Server.worldData;
            if (world.savedGame != null) arrays.Add(("", world.savedGame));
            if (world.sessionData != null) arrays.Add(("", world.sessionData));
            var owners = Server.offlinePolicy?.Owners;
            foreach (var (id, data) in world.mapData.OrderBy(p => p.Key))
            {
                if (data == null) continue;
                var label = $"map {id.ToString(CultureInfo.InvariantCulture)}";
                if (owners?.OwnerOf(id) is { } faction) label += $" ({HistoryText.Clean(ColonyLabel.Of(Server, faction).Colony, 40)})";
                arrays.Add((label, data));
            }

            var underPin = Server.history.List().Count(g => g.ModsHash == initData.ModsHash);
            input = new ModDiffInput(pinned, plan, initData.DefInfos.Count, H8(initData.ModsHash), underPin,
                Server.history.List().Count, null);
        }
        catch (Exception e)
        {
            System.Threading.Volatile.Write(ref diffRunning, 0);
            ServerLog.Error($"Mods diff failed: {e.GetType().Name}.");
            CommandReply.Fail(context, ModDiffTexts.Failed);
            return;
        }

        context.Source.SendMsg(ModDiffTexts.Working);
        var source = context.Source;
        var server = Server;
        var file = Path.Combine(Server.history.DataDir, WorldAuditRunner.FolderName, "modsdiff.txt");
        var thread = new System.Threading.Thread(() =>
        {
            System.Collections.Generic.IReadOnlyList<string> lines;
            try
            {
                var scan = arrays.Count == 0
                    ? ((System.Collections.Generic.IReadOnlyDictionary<string, ModHit>?)null, (string?)"there is no world in memory")
                    : ModDiff.Scan(arrays, hints);
                var (hits, problem) = scan;
                lines = ModDiff.Lines(input with { Hits = hits, ScanProblem = problem });
                try { server.auditor?.WriteReport(Path.GetDirectoryName(file)!, Path.GetFileName(file), string.Join("\n", lines) + "\n"); }
                catch (Exception) { /* the lines still go to the source and the log */ }
            }
            catch (Exception e)
            {
                lines = new System.Collections.Generic.List<string> { ModDiffTexts.Failed };
                ServerLog.Error($"Mods diff failed: {e.GetType().Name}.");
            }
            finally { System.Threading.Volatile.Write(ref diffRunning, 0); }

            try
            {
                server.Enqueue(() =>
                {
                    foreach (var line in lines)
                    {
                        ServerLog.Log("Mods diff: " + line);
                        try { source.SendMsg(line); }
                        catch (Exception) { }
                    }
                });
            }
            catch (Exception) { }
        }) { IsBackground = true, Name = "rwmp-modsdiff", Priority = System.Threading.ThreadPriority.Lowest };
        try
        {
            thread.Start();
        }
        catch (Exception e)
        {
            System.Threading.Volatile.Write(ref diffRunning, 0);
            ServerLog.Error($"Mods diff failed: {e.GetType().Name}.");
            CommandReply.Fail(context, ModDiffTexts.Failed);
        }
    }

    private void Pin(ChatCommandContext context)
    {
        var pin = Server.modPin;
        if (!Server.IsStandaloneServer || pin == null)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        if (HistorySettings.Of(Server).Mods.Pin != PinMode.On)
        {
            CommandReply.Fail(context, "Pinning is off on this server. Set pin = \"On\" under [mods] in settings.toml.");
            return;
        }

        var args = context.RawArgs;
        if (args.Count != 2 || args[1].Length < 3 || args[1].Length > 15 ||
            !MultiplayerServer.UsernamePattern.IsMatch(args[1]))
        {
            CommandReply.Fail(context, "Usage: mods pin <player>");
            return;
        }

        pin.Arm(args[1], CommandAuthority.SourceName(context.Source));
        var minutes = HistorySettings.Of(Server).Mods.ArmMinutes;
        context.Source.SendMsg($"Armed. The next verified login of {args[1]} within " +
                               $"{minutes.ToString(CultureInfo.InvariantCulture)} minutes replaces the mod reference. " +
                               "Players who are online then are disconnected.");
    }

    /// <summary>
    /// Writes modlist.json beside modpin.bin: the list with its Workshop ids, for the drift watch and the rig.
    /// </summary>
    private void Export(ChatCommandContext context)
    {
        var pin = Server.modPin;
        if (!Server.IsStandaloneServer || pin == null)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        var initData = Server.InitData;
        if (initData == null)
        {
            CommandReply.Fail(context, "Mod data is not available yet.");
            return;
        }

        try
        {
            var mods = initData.Mods;
            AtomicFile.Write(Path.Combine(pin.DataDir, ModListJson.FileName),
                Encoding.UTF8.GetBytes(ModListJson.Build(initData.RwVersion, initData.ModsHash, pin.PinnedUtc, mods)));
            context.Source.SendMsg(
                $"Wrote {ModListJson.FileName} with {mods.Count.ToString(CultureInfo.InvariantCulture)} mods to the data folder.");
        }
        catch (Exception e)
        {
            ServerLog.Error($"Failed to write {ModListJson.FileName}: {e}");
            CommandReply.Fail(context, $"Could not write {ModListJson.FileName}.");
        }
    }

    private static string H8(string hash) => hash.Length > 8 ? hash.Substring(0, 8) : hash;

    private void List(ChatCommandContext context, int pageNumber, int amount)
    {
        var initData = Server.InitData;
        if (initData == null)
        {
            context.Source.SendMsg("Mod data is not available yet.");
            return;
        }

        try
        {
            var mods = initData.Mods;
            var totalPages = Math.Max(1, (int)Math.Ceiling(mods.Count / (double)amount));
            if (pageNumber > totalPages)
            {
                context.Source.SendMsg($"Page {pageNumber} is out of range. Last page is {totalPages}.");
                return;
            }

            var pageMods = mods
                .Skip((pageNumber - 1) * amount)
                .Take(amount)
                .ToList();

            context.Source.SendMsg($"RimWorld: {initData.RwVersion}");
            context.Source.SendMsg(totalPages == 1
                ? $"Mods ({mods.Count}):"
                : $"Mods ({mods.Count}), page {pageNumber}/{totalPages}:"
            );

            foreach (var mod in pageMods)
                context.Source.SendMsg($"- {mod.name} ({mod.packageIdNonUnique})");
        }
        catch (Exception e)
        {
            ServerLog.Error($"Failed to read server mod data: {e}");
            context.Source.SendMsg("Could not read mod data.");
        }
    }
}
