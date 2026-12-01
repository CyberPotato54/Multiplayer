using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Server.Ops;

/// <summary>
/// The <c>webhook</c> command of a standalone server: <c>webhook status</c> and <c>webhook test</c>. It parses
/// <see cref="ChatCommandContext.RawArgs"/> itself and refuses through <see cref="CommandReply.Fail"/>. The test
/// raises the event <c>webhook.test</c>; the runtime's sink queues it like any other event.
/// </summary>
public sealed class WebhookCommand(MultiplayerServer server, WebhookSender sender) : ChatCommand
{
    public const int TestEverySeconds = 30;
    public const string UsageText = "Usage: webhook status | webhook test";
    public const string TestText = "Test notification from the server.";

    private DateTime? lastTestUtc;

    /// <summary>The last result of the Discord status message while it is on, else null. Set by the runtime.</summary>
    public Func<string?>? StatusMessageResult { get; init; }

    public override CommandAccess Access => CommandAccess.Local;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        if (args.Count == 1 && args[0] == "status")
            Status(context);
        else if (args.Count == 1 && args[0] == "test")
            Test(context);
        else
            CommandReply.Fail(context, UsageText);
    }

    /// <summary>The last result as "ok 40 s ago", or "none". The text of webhook status and of status full.</summary>
    public static string LastText(WebhookCounters c, DateTime now)
    {
        if (c.LastUtc is not { } at) return "none";
        var seconds = Math.Max(0, (long)(now - at).TotalSeconds);
        return $"{c.LastResult} {seconds} s ago";
    }

    private void Status(ChatCommandContext context)
    {
        var c = sender.Counters;
        if (!c.Enabled)
        {
            context.Source.SendMsg("Webhook: off.");
            return;
        }

        var last = LastText(c, server.UtcNow());

        context.Source.SendMsg(
            $"Webhook: {c.Format} to {c.Host}, {c.Kinds} kinds, queued {c.Queued}, sent {c.Sent}, failed {c.Failed}, dropped {c.Dropped}, last {last}.");
        var kinds = sender.Settings.WebhookEvents;
        context.Source.SendMsg(kinds.Count == 0
            ? "Webhook events: none."
            : "Webhook events: " + string.Join(", ", kinds) + ".");
        if (StatusMessageResult?.Invoke() is { } statusMessage)
            context.Source.SendMsg("Status message: " + statusMessage + ".");
    }

    private void Test(ChatCommandContext context)
    {
        var c = sender.Counters;
        if (!c.Enabled)
        {
            CommandReply.Fail(context, "The webhook is off: set url in [webhook] and run reload.");
            return;
        }

        var now = server.UtcNow();
        if (lastTestUtc is { } last)
        {
            var age = (now - last).TotalSeconds;
            if (age >= 0 && age < TestEverySeconds)
            {
                CommandReply.Fail(context,
                    $"A test notification was queued less than {TestEverySeconds} seconds ago.");
                return;
            }
        }

        lastTestUtc = now;
        server.events.Raise("webhook.test", TestText);
        context.Source.SendMsg($"Test notification queued for {c.Host}.");
    }
}
