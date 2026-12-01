using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Social;

/// <summary>
/// <c>/knock &lt;name&gt; [text]</c>: asks a friend to play. A friend who is online reads a [Knock] line in chat. A friend who is
/// not online and has linked a Discord id (and the owner sends knock.sent to a Discord webhook) is pinged there; the id is
/// looked up by the webhook sink from the account key in the event's attachment and is in no event text, data or reply.
/// Otherwise the knock waits as mail. One knock per friend per 30 minutes, six per player per hour. A knock raises
/// knock.sent whichever way it goes; only the Discord case carries a mention.
/// </summary>
public sealed class KnockCommand(MultiplayerServer server, SocialService service) : ChatCommand
{
    public const int PerTargetSeconds = KnockLimiter.PerPairSeconds, PerSenderSeconds = KnockLimiter.PerSenderSeconds,
        PerSenderCount = KnockLimiter.PerSenderCount, MaxTextLength = 100;

    private readonly KnockLimiter limiter = new();

    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        if (context.Source is not ServerPlayer from)
        {
            CommandReply.Fail(context, SocialTexts.DiscordPlayersOnly);
            return;
        }

        var args = context.RawArgs;
        if (args.Count == 0)
        {
            CommandReply.Fail(context, SocialTexts.KnockUsage);
            return;
        }

        var notes = NotesModule.For(server);
        var target = notes?.Resolve(args[0]);
        if (notes == null || target == null)
        {
            CommandReply.Fail(context, MailTexts.NoPlayer(args[0]));
            return;
        }

        var fromKey = MailboxService.KeyOf(from);
        var (toKey, toName) = target.Value;
        if (toKey == fromKey)
        {
            CommandReply.Fail(context, SocialTexts.KnockSelf);
            return;
        }

        var now = service.Seconds;
        var verdict = limiter.Check(fromKey, toKey, now);
        if (verdict != KnockVerdict.Ok)
        {
            CommandReply.Fail(context, verdict switch
            {
                KnockVerdict.PairRecent => SocialTexts.KnockRecent(toName),
                KnockVerdict.TargetBusy => SocialTexts.KnockBusy(toName),
                _ => SocialTexts.KnockMany
            });
            return;
        }

        var text = PlayerText.Clean(string.Join(" ", args.Skip(1)), MaxTextLength);
        var friend = server.PlayingIngamePlayers.FirstOrDefault(p => MailboxService.KeyOf(p) == toKey);
        string how;
        string reply;
        object? attachment = null;
        if (friend != null)
        {
            try
            {
                friend.SendRawMsg(SocialTexts.KnockLine(from.Username, text));
            }
            catch (Exception e)
            {
                ServerLog.Error($"Social: could not send a knock: {e.GetType().Name}.");
            }

            how = "chat";
            reply = SocialTexts.KnockToldInChat(toName);
        }
        else if (service.Links?.IsLinked(toKey) == true && DiscordCanPing())
        {
            how = "discord";
            reply = SocialTexts.KnockPinged(toName);
            attachment = new MentionList([toKey]);
        }
        else
        {
            if (!notes.Store.Enabled)
            {
                CommandReply.Fail(context, SocialTexts.KnockMailOff);
                return;
            }

            if (notes.Store.UnreadFor(toKey) >= MailboxStore.MaxUnreadPerRecipient)
            {
                CommandReply.Fail(context, MailTexts.MailboxFull(toName));
                return;
            }

            if (notes.Store.AddMail(fromKey, from.Username, toKey, SocialTexts.KnockMailText(text)) == null)
            {
                CommandReply.Fail(context, SocialTexts.KnockUsage);
                return;
            }

            how = "mail";
            reply = SocialTexts.KnockWaitsAsMail(toName);
        }

        limiter.Record(fromKey, toKey, now);
        from.SendMsg(reply);
        server.events.Raise("knock.sent", SocialTexts.KnockEvent(from.Username, toName, text), from.Username,
            new Dictionary<string, string> { ["how"] = how }, attachment);
    }

    /// <summary>True when knock.sent goes to a Discord webhook, so a ping can really leave.</summary>
    private bool DiscordCanPing()
    {
        var ops = server.standaloneSettings.Ops;
        return ops.WebhookUrl != null && ops.WebhookFormat == WebhookFormatKind.Discord && ops.WantsEvent("knock.sent");
    }
}
