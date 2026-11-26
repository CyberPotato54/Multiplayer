using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("lag", Description = "Show who holds the clock, or stop and start waiting for a player.",
    Usage = "lag | lag skip <player> | lag wait <player>")]
public class LagCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        var ok = args.Count == 0 || (args.Count == 2 && sub is "skip" or "wait");
        if (!ok)
        {
            CommandReply.Fail(context, LagTexts.Usage);
            return;
        }

        var policy = Server.lagPolicy;
        if (policy == null)
        {
            CommandReply.Fail(context, LagTexts.NotLoaded);
            return;
        }

        if (args.Count == 0)
        {
            List(context, policy);
            return;
        }

        if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        var target = PlayerLookup.Find(Server, args[1], out var error);
        if (target == null)
        {
            CommandReply.Fail(context, error!);
            return;
        }

        if (!Server.PlayingIngamePlayers.Contains(target))
        {
            CommandReply.Fail(context, LagTexts.R8(target.Username));
            return;
        }

        var by = CommandAuthority.SourceName(context.Source);
        if (sub == "skip")
        {
            policy.Skip(target, by, true);
            context.Source.SendMsg(LagTexts.R6(target.Username));
        }
        else
        {
            policy.WaitFor(target, by);
            context.Source.SendMsg(LagTexts.R7(target.Username));
        }
    }

    private void List(ChatCommandContext context, LagPolicy policy)
    {
        context.Source.SendMsg(LagTexts.R4(LagSettings.Of(Server)));
        context.Source.SendMsg(policy.ClockAdvanced
            ? LagTexts.ClockSpeed(policy.ClockSpeedPercent)
            : LagTexts.ClockStill);
        foreach (var p in Server.PlayingPlayers.ToList())
        {
            var state = policy.StateOf(p);
            var text = p.status == PlayerStatus.Simulating
                ? LagTexts.StateLoading
                : state.Kind switch
                {
                    LagStateKind.SkippedByRule => LagTexts.StateSkipped(state.SkippedSeconds),
                    LagStateKind.SkippedByAdmin => LagTexts.StateSkippedBy(state.By ?? ""),
                    _ => LagTexts.StateWaited
                };
            context.Source.SendMsg(LagTexts.R5(p.Username, LagPolicy.BehindOf(p), p.frameTime, text));
        }
    }
}
