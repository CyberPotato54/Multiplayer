using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Social;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Social;

/// <summary>
/// <c>/plan</c>: lists the open play dates, makes one (<c>/plan in 3h co-op night</c>) or cancels one
/// (<c>/plan cancel [n]</c>, the maker or an admin). The number is the place in the list. Everyone may use it, and it raises
/// no command.run event; the plan.* events carry only the cleaned note.
/// </summary>
public sealed class PlanCommand(MultiplayerServer server, SocialService service) : ChatCommand
{
    private const int TrackedAccounts = 512, WindowSeconds = 3600;

    private readonly Dictionary<string, List<long>> creates = new();
    private readonly Dictionary<string, List<long>> cancels = new();

    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    /// <summary>True when the account may do one more of the thing; times are the whole seconds of the social service.</summary>
    private bool Under(Dictionary<string, List<long>> table, string key, int limit)
    {
        if (!table.TryGetValue(key, out var times)) return true;
        times.RemoveAll(t => service.Seconds - t >= WindowSeconds);
        return times.Count < limit;
    }

    private void Count(Dictionary<string, List<long>> table, string key)
    {
        if (!table.TryGetValue(key, out var times))
        {
            if (table.Count >= TrackedAccounts)
                foreach (var gone in table.Where(p => p.Value.Count == 0 || service.Seconds - p.Value[^1] >= WindowSeconds)
                             .Select(p => p.Key).ToList())
                    table.Remove(gone);
            if (table.Count >= TrackedAccounts) table.Remove(table.MinBy(p => p.Value.Count == 0 ? 0 : p.Value[^1]).Key);
            table[key] = times = [];
        }

        times.Add(service.Seconds);
    }

    public override void Execute(ChatCommandContext context)
    {
        var plans = service.Plans!;
        var args = context.RawArgs;
        var now = server.UtcNow();
        plans.Prune(now);

        if (args.Count == 0)
        {
            List(context, plans, now);
            return;
        }

        if (context.Source is not ServerPlayer player)
        {
            CommandReply.Fail(context, PlanTexts.NoAccount);
            return;
        }

        if (args[0].ToLowerInvariant() == "cancel")
            Cancel(context, player, plans, args);
        else
            Create(context, player, plans, args, now);
    }

    private static void List(ChatCommandContext context, PlanStore plans, DateTime now)
    {
        var open = plans.Open;
        if (open.Count == 0)
        {
            context.Source.SendMsg(PlanTexts.NoPlans);
            return;
        }

        for (var i = 0; i < open.Count; i++)
            context.Source.SendRawMsg(PlanTexts.ListLine(i + 1, now, open[i].StartUtc, open[i].Note,
                open[i].NamesWith(PlanAnswer.In)));
    }

    private void Create(ChatCommandContext context, ServerPlayer player, PlanStore plans, IReadOnlyList<string> args,
        DateTime now)
    {
        var when = PlanRules.ParseWhen(args, now);
        if (!when.Ok)
        {
            CommandReply.Fail(context, when.Error switch
            {
                PlanWhenError.Past => PlanTexts.Past,
                PlanWhenError.TooFar => PlanTexts.TooFar,
                PlanWhenError.Empty => PlanTexts.Usage,
                _ => PlanTexts.BadWhen
            });
            return;
        }

        var key = MailboxService.KeyOf(player);
        if (plans.Count >= PlanRules.MaxOpen)
        {
            CommandReply.Fail(context, PlanTexts.TooMany);
            return;
        }

        if (plans.Open.Count(p => p.CreatorKey == key) >= PlanRules.MaxOpenPerAccount)
        {
            CommandReply.Fail(context, PlanTexts.TooManyOwn);
            return;
        }

        // A create and cancel loop must not flood plan.created and plan.cancelled, which go to Discord by default.
        if (!Under(creates, key, PlanRules.CreatesPerHour))
        {
            CommandReply.Fail(context, PlanTexts.TooOften);
            return;
        }

        Count(creates, key);
        var note = string.Join(" ", args.Skip(when.Used));
        var plan = plans.Add(when.StartUtc, now, note, key, player.Username)!;
        player.SendMsg(PlanTexts.Set(now, plan.StartUtc, plan.NamesWith(PlanAnswer.In).Count));
        server.events.Raise("plan.created", PlanTexts.CreatedEvent(plan.CreatorName, plan.StartUtc, plan.Note), player.Username,
            new Dictionary<string, string> { ["when"] = EventText.Utc(plan.StartUtc) });
    }

    private void Cancel(ChatCommandContext context, ServerPlayer player, PlanStore plans, IReadOnlyList<string> args)
    {
        var open = plans.Open;
        var plan = Pick(open, args.Count > 1 ? args[1] : null);
        if (plan == null)
        {
            CommandReply.Fail(context, PlanTexts.NoSuchPlan);
            return;
        }

        var admin = CommandAuthority.Of(player) >= CommandAccess.Admin;
        if (plan.CreatorKey != MailboxService.KeyOf(player) && !admin)
        {
            CommandReply.Fail(context, PlanTexts.CancelDenied);
            return;
        }

        var key = MailboxService.KeyOf(player);
        if (!Under(cancels, key, PlanRules.CancelsPerHour))
        {
            CommandReply.Fail(context, PlanTexts.TooOften);
            return;
        }

        Count(cancels, key);
        plans.Remove(plan);
        player.SendMsg(PlanTexts.Cancelled);
        server.events.Raise("plan.cancelled", PlanTexts.CancelledEvent(player.Username, plan.StartUtc, plan.Note),
            player.Username, new Dictionary<string, string> { ["when"] = EventText.Utc(plan.StartUtc) });
    }

    /// <summary>The plan at the 1-based place in the list; with no number, the first.</summary>
    internal static Plan? Pick(IReadOnlyList<Plan> open, string? number)
    {
        if (number == null) return open.Count > 0 ? open[0] : null;
        if (!int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out var n) || n < 1 || n > open.Count)
            return null;
        return open[n - 1];
    }
}

/// <summary><c>/in [n]</c> and <c>/out [n]</c>: answer a play date. With no number it is the next one that has not started.</summary>
public sealed class PlanAnswerCommand(MultiplayerServer server, SocialService service, bool coming) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var plans = service.Plans!;
        var now = server.UtcNow();
        plans.Prune(now);
        if (context.Source is not ServerPlayer player)
        {
            CommandReply.Fail(context, PlanTexts.NoAccount);
            return;
        }

        var args = context.RawArgs;
        var open = plans.Open;
        var plan = args.Count > 0 ? PlanCommand.Pick(open, args[0]) : PlanRules.Next(open, now);
        if (plan == null)
        {
            CommandReply.Fail(context, args.Count > 0 ? PlanTexts.NoSuchPlan : PlanTexts.NothingToAnswer);
            return;
        }

        if (!PlanRules.Answer(plan, MailboxService.KeyOf(player), player.Username,
                coming ? PlanAnswer.In : PlanAnswer.Out))
        {
            CommandReply.Fail(context, PlanTexts.Full);
            return;
        }

        plans.Changed();
        player.SendMsg(coming ? PlanTexts.YouAreIn(now, plan.StartUtc) : PlanTexts.YouAreOut(now, plan.StartUtc));
    }
}
