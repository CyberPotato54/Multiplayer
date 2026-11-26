using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("saves", Description = "List the stored generations of the world.", Usage = "saves [page]", RequiresHost = true)]
public class SavesCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.history != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var history = Server.history;
        if (history == null) return;

        var args = context.RawArgs;
        var page = 1;
        if (args.Count > 1 || (args.Count == 1 &&
                               !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)))
        {
            CommandReply.Fail(context, "Usage: saves [page]");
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
            context.Source.SendMsg(line.TrimEnd());
        }

        context.Source.SendMsg("Flags: R recent, H hourly, D daily, P restore point, ! issuer differed from the desync reference, M other mods.");
    }

    private static string IssuerOf(GenerationInfo g) => g.Issuer.Length == 0 ? "-" : g.Issuer;
}
