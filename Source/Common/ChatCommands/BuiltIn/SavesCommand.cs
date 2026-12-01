using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("saves", Description = "List the stored generations of the world.", Usage = "saves [page] | saves export [n|latest|label]", RequiresHost = true)]
public class SavesCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.history != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var history = Server.history;
        if (history == null) return;

        if (context.RawArgs.Count >= 1 && string.Equals(context.RawArgs[0], "export", StringComparison.OrdinalIgnoreCase))
        {
            Export(context, history);
            return;
        }

        var args = context.RawArgs;
        var page = 1;
        if (args.Count > 1 || (args.Count == 1 &&
                               !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)))
        {
            CommandReply.Fail(context, UsageText);
            return;
        }

        var all = history.List();
        var pages = Math.Max(1, (all.Count + HistoryLimits.SavesPageSize - 1) / HistoryLimits.SavesPageSize);
        if (page < 1 || page > pages)
        {
            CommandReply.Fail(context, $"Page {page.ToString(CultureInfo.InvariantCulture)} is out of range. Last page is {pages.ToString(CultureInfo.InvariantCulture)}.");
            return;
        }

        var inForce = Server.InitData?.ModsHash ?? "";
        var max = HistorySettings.Of(Server).History.MaxTotalMiB;
        context.Source.SendMsg($"Saves: {all.Count.ToString(CultureInfo.InvariantCulture)} generations, " +
                               $"{HistoryText.MiBRound(history.UsedBytes).ToString(CultureInfo.InvariantCulture)} MiB of " +
                               $"{max.ToString(CultureInfo.InvariantCulture)} MiB. " +
                               $"Page {page.ToString(CultureInfo.InvariantCulture)} of {pages.ToString(CultureInfo.InvariantCulture)}.");

        var rows = all.Skip((page - 1) * HistoryLimits.SavesPageSize).Take(HistoryLimits.SavesPageSize).ToList();
        var width = rows.Count == 0 ? 0 : rows.Max(g => IssuerOf(g).Length);
        foreach (var g in rows)
        {
            var flags = new List<string>();
            if (g.Tiers.Length > 0) flags.Add(g.Tiers);
            if (g.IssuerState == "diverged") flags.Add("!");
            if (g.ModsHash.Length > 0 && g.ModsHash != inForce) flags.Add("M");

            var line = $"{g.Seq.ToString(CultureInfo.InvariantCulture)}  {HistoryText.Utc(g.CreatedUtc)}  " +
                       $"tick {g.Tick.ToString(CultureInfo.InvariantCulture)}  {HistoryText.MiB1(g.Bytes)} MiB  {g.Kind}  " +
                       IssuerOf(g).PadRight(width);
            if (flags.Count > 0) line += "  " + string.Join(" ", flags);
            if (g.Label.Length > 0) line += "  [" + g.Label + "]";
            foreach (var keep in g.Keep.Length == 0 ? Array.Empty<string>() : g.Keep.Split(' ')) line += "  [" + keep + "]";
            context.Source.SendMsg(line.TrimEnd());
        }

        context.Source.SendMsg("Flags: R recent, H hourly, D daily, P restore point, K checkpoint, A auto-kept, ! issuer differed from the desync reference, M other mods.");
    }

    private const string UsageText = "Usage: saves [page] | saves export [n|latest|label]";

    // saves export: console and control channel only, because the archive holds the server secret and the accounts.
    private void Export(ChatCommandContext context, StandaloneHistory history)
    {
        var source = context.Source;
        if (CommandAuthority.Of(source) != CommandAccess.Local)
        {
            CommandReply.Fail(context, "saves export runs from the console or the control channel.");
            return;
        }

        var args = context.RawArgs;
        if (args.Count > 2)
        {
            CommandReply.Fail(context, UsageText);
            return;
        }

        var which = args.Count == 2 ? args[1] : "latest";
        GenerationInfo? target;
        if (string.Equals(which, "latest", StringComparison.OrdinalIgnoreCase))
        {
            target = history.List().FirstOrDefault();
            if (target == null)
            {
                CommandReply.Fail(context, "There is no generation to export.");
                return;
            }
        }
        else
        {
            // Only ever looked up as an id, a number or a label, so the text never becomes a path.
            target = history.Resolve(which) ?? history.ResolveLabel(which);
            if (target == null)
            {
                CommandReply.Fail(context, $"No generation \"{HistoryText.Clean(which)}\". Use saves to list them.");
                return;
            }
        }

        var exporter = Server.exporter;
        if (exporter == null)
        {
            CommandReply.Fail(context, "Exports are not available on this server.");
            return;
        }

        var refusal = history.PrepareExport(target, out var plan);
        if (refusal != null)
        {
            CommandReply.Fail(context, refusal);
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        source.SendMsg($"Export of generation {target.Seq.ToString(inv)} started. " +
                       $"It is written to {GenerationExport.FolderName}/{GenerationExport.ArchiveName(target.Id)} in the data folder.");

        // The callback runs on the export thread. It captures source, history and the outcome, never the context.
        var server = Server;
        try
        {
            exporter.Start(plan!, outcome =>
            {
                try { server.Enqueue(() => Finish(source, history, outcome)); }
                catch (Exception) { history.ReleaseExportHold(outcome.Id); }   // the queue refused it: never keep the hold
            });
        }
        catch (Exception)
        {
            history.ReleaseExportHold(target.Id);
            CommandReply.Fail(context, "The export could not be started.");
        }
    }

    // Server thread. Releases the hold first, then the lines of the outcome.
    private static void Finish(IChatSource source, StandaloneHistory history, ExportOutcome outcome)
    {
        var inv = CultureInfo.InvariantCulture;
        string text;
        try
        {
            if (outcome.Ok)
            {
                var note = outcome.Note.Length > 0 ? $" Note: {outcome.Note}." : "";
                ServerLog.Log($"History: exported generation {outcome.Id} ({outcome.ArchiveBytes.ToString(inv)} bytes).{note}");
                text = $"Export of generation {outcome.Seq.ToString(inv)} written: {GenerationExport.FolderName}/" +
                       $"{GenerationExport.ArchiveName(outcome.Id)} ({HistoryText.MiB1(outcome.ArchiveBytes)} MiB).{note}";
            }
            else
            {
                ServerLog.Error($"History: the export of generation {outcome.Id} failed: {outcome.Reason}.");
                text = $"Export of generation {outcome.Seq.ToString(inv)} failed: {outcome.Reason}.";
            }
        }
        finally
        {
            history.ReleaseExportHold(outcome.Id);
        }

        try { source.SendMsg(text); }
        catch (Exception) { }
    }

    private static string IssuerOf(GenerationInfo g) => g.Issuer.Length == 0 ? "-" : g.Issuer;
}
