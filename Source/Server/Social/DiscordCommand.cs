using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Social;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Social;

/// <summary>
/// <c>/discord &lt;id&gt;</c> asks to link the player's Discord user id (it waits for the owner), <c>/discord off</c> removes
/// it, <c>/discord</c> alone says whether it is linked, waiting or not linked. The reply never holds the id. The owner, on the
/// console or the control channel, runs <c>discord approve &lt;account&gt;</c>, <c>discord refuse &lt;account&gt;</c> and
/// <c>discord list</c>; a player who types those words gets the reply for a bad id. Everyone may use the player forms, and
/// the command raises no command.run event, so an admin's id does not reach the event stream either.
/// </summary>
public sealed class DiscordCommand(DiscordLinks links) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        if (context.Source is not ServerPlayer player)
        {
            if (args.Count > 0 && Host(context, args)) return;
            context.Source.SendMsg(SocialTexts.DiscordPlayersOnly);
            return;
        }

        var key = MailboxService.KeyOf(player);
        if (args.Count == 0)
        {
            player.SendMsg(links.StateOf(key) switch
            {
                LinkState.Approved => SocialTexts.DiscordLinkedState,
                LinkState.Pending => SocialTexts.DiscordWaitingState,
                _ => SocialTexts.DiscordNotLinkedState
            });
            return;
        }

        if (args.Count == 1 && args[0].ToLowerInvariant() == "off")
        {
            links.Remove(key);
            player.SendMsg(SocialTexts.DiscordUnlinked);
            return;
        }

        if (args.Count != 1)
        {
            player.SendMsg(SocialTexts.DiscordBadId);
            return;
        }

        // A refusal is one reply for a bad id and for an id that is taken, so nobody learns which ids are in use.
        player.SendMsg(links.Request(key, args[0]) switch
        {
            LinkRequest.Pending => SocialTexts.DiscordPending,
            // The id that is already there: an approved link stays approved and says so.
            LinkRequest.Unchanged => links.StateOf(key) == LinkState.Approved
                ? SocialTexts.DiscordLinkedState
                : SocialTexts.DiscordPending,
            LinkRequest.Full => SocialTexts.DiscordFull,
            _ => SocialTexts.DiscordBadId
        });
    }

    /// <summary>The owner's forms. True when the words were one of them.</summary>
    private bool Host(ChatCommandContext context, IReadOnlyList<string> args)
    {
        var verb = args[0].ToLowerInvariant();
        if (verb == "list" && args.Count == 1)
        {
            var all = links.ListForHost();
            if (all.Count == 0)
            {
                context.Source.SendMsg(SocialTexts.DiscordNoLinks);
                return true;
            }

            foreach (var (key, id, approved) in all) context.Source.SendMsg(SocialTexts.DiscordListLine(key, id, approved));
            return true;
        }

        if ((verb == "approve" || verb == "refuse") && args.Count == 2)
        {
            var key = Account.KeyOf(args[1]);
            var done = verb == "approve" ? links.Approve(key) : links.Remove(key);
            if (done)
                context.Source.SendMsg(verb == "approve" ? SocialTexts.DiscordApproved(args[1]) : SocialTexts.DiscordRefused(args[1]));
            else
                CommandReply.Fail(context, SocialTexts.DiscordNothingPending(args[1]));
            return true;
        }

        return false;
    }
}
