using System;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("evidence", Description = "List the stored desync incidents.", Usage = "evidence [page]", RequiresHost = true)]
public class EvidenceCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.evidence != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var evidence = Server.evidence;
        if (evidence == null) return;

        var args = context.RawArgs;
        var page = 1;
        if (args.Count > 1 || (args.Count == 1 &&
                               !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out page)))
        {
            CommandReply.Fail(context, "Usage: evidence [page]");
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        var all = evidence.Incidents;
        var pages = Math.Max(1, (all.Count + HistoryLimits.SavesPageSize - 1) / HistoryLimits.SavesPageSize);
        if (page < 1 || page > pages)
        {
            CommandReply.Fail(context, $"Page {page.ToString(inv)} is out of range. Last page is {pages.ToString(inv)}.");
            return;
        }

        var max = HistorySettings.Of(Server).Evidence.MaxTotalMiB;
        context.Source.SendMsg($"Evidence: {all.Count.ToString(inv)} incidents, " +
                               $"{HistoryText.MiB1(evidence.IncidentBytes)} MiB of {max.ToString(inv)} MiB. " +
                               $"Page {page.ToString(inv)} of {pages.ToString(inv)}.");

        foreach (var i in all.Skip((page - 1) * HistoryLimits.SavesPageSize).Take(HistoryLimits.SavesPageSize))
            context.Source.SendMsg($"{i.Seq.ToString(inv)}  {HistoryText.Utc(i.CreatedUtc)}  tick {i.Tick.ToString(inv)}  " +
                                   $"{i.Player} differs from {i.Reference}: {i.Mismatch}  {HistoryText.MiB1(i.Bytes)} MiB");
    }
}
