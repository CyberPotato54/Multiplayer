using System.Globalization;
using System.Linq;
using System.Text;
using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Common;

/// <summary>
/// The <c>shutdown</c> command of a standalone server: <c>shutdown &lt;time&gt; [reason]</c>,
/// <c>shutdown warn &lt;time&gt; [reason]</c>, <c>shutdown cancel</c> and <c>shutdown status</c>. It parses
/// <see cref="ChatCommandContext.RawArgs"/> itself and refuses through <see cref="CommandReply.Fail"/>.
/// </summary>
public sealed class ShutdownCommand(ShutdownCountdown countdown) : ChatCommand
{
    public const int MaxReasonLength = 100;

    public const string UsageText =
        "Usage: shutdown <time> [reason] | shutdown warn <time> [reason] | shutdown cancel | shutdown status. <time> is minutes, or a number with s or m, at most 1440 minutes.";

    public override CommandAccess Access => CommandAccess.Admin;

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        if (args.Count == 0)
        {
            CommandReply.Fail(context, UsageText);
            return;
        }

        var first = args[0];
        if (first == "cancel" && args.Count == 1)
            Cancel(context);
        else if (first == "status" && args.Count == 1)
            Status(context);
        else if (first == "warn")
            Start(context, ShutdownMode.Warn, 1);
        else
            Start(context, ShutdownMode.Exit, 0);
    }

    private void Start(ChatCommandContext context, ShutdownMode mode, int timeIndex)
    {
        var args = context.RawArgs;
        if (args.Count <= timeIndex || !TryParseTime(args[timeIndex], out var seconds))
        {
            CommandReply.Fail(context, UsageText);
            return;
        }

        var reason = CleanReason(string.Join(" ", args.Skip(timeIndex + 1))).Trim();
        if (reason.Length > MaxReasonLength)
        {
            CommandReply.Fail(context, $"The reason may hold at most {MaxReasonLength} characters.");
            return;
        }

        var who = CommandAuthority.SourceName(context.Source);
        switch (countdown.Start(seconds, mode, reason, who))
        {
            case ShutdownStart.AlreadyScheduled:
                CommandReply.Fail(context,
                    $"A shutdown is already scheduled ({countdown.SecondsLeft} s left). Cancel it first.");
                break;
            case ShutdownStart.BadTime:
                CommandReply.Fail(context, UsageText);
                break;
            default:
                if (mode == ShutdownMode.Warn)
                    context.Source.SendMsg(
                        $"Shutdown notice for {seconds} s. The server keeps running; stop it from outside.");
                else
                    context.Source.SendMsg($"Shutdown in {seconds} s." +
                                           (reason.Length > 0 ? $" Reason: {reason}." : ""));
                break;
        }
    }

    private void Cancel(ChatCommandContext context)
    {
        if (countdown.State == ShutdownState.Exiting)
        {
            CommandReply.Fail(context, "The server is already stopping.");
            return;
        }

        if (countdown.Cancel(CommandAuthority.SourceName(context.Source)))
            context.Source.SendMsg("Shutdown cancelled.");
        else
            CommandReply.Fail(context, "No shutdown is scheduled.");
    }

    private void Status(ChatCommandContext context)
    {
        if (!countdown.Active)
        {
            context.Source.SendMsg("No shutdown is scheduled.");
            return;
        }

        if (countdown.State == ShutdownState.Due)
        {
            context.Source.SendMsg("Shutdown notice is due. The server waits to be stopped from outside.");
            return;
        }

        var mode = countdown.Mode == ShutdownMode.Exit ? "exit" : "warn";
        var text = $"Shutdown ({mode}) in {countdown.SecondsLeft} s.";
        if (countdown.Reason.Length > 0)
            text += $" Reason: {countdown.Reason}.";
        context.Source.SendMsg(text + $" Scheduled by {countdown.By}.");
    }

    /// <summary>"&lt;n&gt;", "&lt;n&gt;s" or "&lt;n&gt;m": digits only, at most 1440 minutes.</summary>
    public static bool TryParseTime(string text, out int seconds)
    {
        seconds = 0;
        if (string.IsNullOrEmpty(text))
            return false;

        var factor = 60;
        var digits = text;
        var last = text[text.Length - 1];
        if (last == 's' || last == 'm')
        {
            factor = last == 's' ? 1 : 60;
            digits = text.Substring(0, text.Length - 1);
        }

        if (digits.Length == 0 || digits.Length > 6 || !digits.All(c => c >= '0' && c <= '9'))
            return false;

        var value = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        var total = (long)value * factor;
        if (total > ShutdownCountdown.MaxSeconds)
            return false;

        seconds = (int)total;
        return true;
    }

    /// <summary>The text without control characters and without { } &lt; &gt;, because clients translate and format it.</summary>
    public static string CleanReason(string text)
    {
        var clean = EventText.Clean(text, int.MaxValue);
        var sb = new StringBuilder(clean.Length);
        foreach (var c in clean)
            if (c != '{' && c != '}' && c != '<' && c != '>')
                sb.Append(c);
        return sb.ToString();
    }
}
