using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Social;

namespace Multiplayer.Server.Social;

/// <summary>
/// The <c>distress</c> command. Typed with no arguments it asks the friends for help. The client sends
/// <c>/distress {kind} {mapTick}</c> by itself when a big threat starts on its colony's map (see ColonyReports); that
/// form has a key and never replies. The colony is the sender's own faction, there is no argument to name another.
/// </summary>
public sealed class DistressCommand(SocialService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var automatic = args.Count >= 2 && TryTick(args[1], out _);
        if (context.Source is not ServerPlayer player || !service.HasColony(player))
        {
            if (!automatic) context.Source.SendMsg(SocialTexts.DistressNoColony);
            return;
        }

        if (automatic)
        {
            TryTick(args[1], out var tick);
            service.Report(player, ColonyReportKinds.ParseThreat(args[0]), tick);
            return;
        }

        var verdict = service.Report(player, ColonyReportKind.Other, null);
        player.SendMsg(verdict == ReportVerdict.Announce ? SocialTexts.DistressSent : SocialTexts.DistressLimited);
    }

    internal static bool TryTick(string text, out int tick) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out tick);
}

/// <summary>
/// The <c>report</c> command: <c>/report death {mapTick}</c>, sent by a colony's machines when a colonist's death
/// letter arrives. It counts for the weekly chronicle and announces nothing. An unknown kind or a bad tick is dropped
/// without a reply, and so is a report from a player with no colony.
/// </summary>
public sealed class ReportCommand(SocialService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        if (args.Count != 2 || !ColonyReportKinds.TryParse(args[0], out var kind) ||
            !DistressCommand.TryTick(args[1], out var tick)) return;
        if (context.Source is not ServerPlayer player || !service.HasColony(player)) return;
        service.Report(player, kind, tick);
    }
}
