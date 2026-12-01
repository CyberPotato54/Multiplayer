using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.ChatCommands;

/// <summary>
/// <c>player invite</c> (Q7): a one-time server password for one name. The code is shown once, in the reply of a private
/// local source (the control channel), and is held in a local variable only. It is never logged, evented or written.
/// </summary>
internal static class PlayerInviteCommand
{
    public const string Usage = "player invite <name> [hours] | player invite <name> cancel";
    public const string ControlOnly =
        "The code is shown once, so only the control channel can make one. Run it on the host: docker exec rimworld-mp mpctl player invite <name> [hours]";
    public const string BadHours = "Hours is a whole number from 1 to 168.";
    public const string HasPassword = "{0} has a password already. Run player reset {0} first, then invite again.";
    public const string Banned = "{0} is banned. Run unban first.";
    public const string InvitesFull = "The server holds 64 live invites. Cancel one or wait for one to end.";
    public const string FileInvalid = "invites.toml is invalid. Fix or remove the file, then run the command again.";
    public const string InvitesUnreadable =
        "The invites file could not be read or is invalid ({0}). Invites are off until it is fixed. Fix or remove invites.toml, then run the command again.";
    public const string NotSaved = "Could not save invites.toml. No invite was made.";
    public const string AccountRemoved = " The account that was just added for {0} was removed again.";
    public const string AccountKept = " The account that was just added for {0} is still listed without a password: run player remove {0}, or invite again.";
    public const string CancelMemoryOnly =
        "The invite for {0} is cancelled in memory only. invites.toml could not be written ({1}), so a restart would bring the code back until the file can be written. The server tries again every {2} seconds and at the next invite command. Fix the data folder.";

    public static void Run(PlayerCommand command, ChatCommandContext context, AccountRegistry registry,
        IReadOnlyList<string> args)
    {
        // args[0] is "invite". Two or three arguments in all.
        if (args.Count is not (2 or 3))
        {
            CommandReply.Fail(context, "Usage: " + Usage);
            return;
        }

        var source = CommandAuthority.SourceName(context.Source);

        if (args.Count == 3 && args[2].ToLowerInvariant() == "cancel")
        {
            Cancel(context, registry, args[1], source);
            return;
        }

        // A creation shows a secret. Only a private local source may see it: the control channel. The container
        // console writes its replies to docker logs, and a game chat reply crosses the connection and stays in the
        // admin's chat history. Nothing is created before this check.
        if (!(CommandAuthority.Allows(CommandAccess.Local, context.Source) && context.Source is IPrivateChatSource))
        {
            CommandReply.Fail(context, ControlOnly);
            return;
        }

        var typedName = args[1];
        if (!Account.IsValidName(typedName))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        var hours = InviteBook.DefaultHours;
        if (args.Count == 3 && !TryHours(args[2], out hours))
        {
            CommandReply.Fail(context, BadHours);
            return;
        }

        var key = Account.KeyOf(typedName);
        var existing = registry.Find(key);
        if (existing is { Banned: true })
        {
            CommandReply.Fail(context, string.Format(CultureInfo.InvariantCulture, Banned, existing.Name));
            return;
        }

        if (existing is { Hash: not null })
        {
            CommandReply.Fail(context, string.Format(CultureInfo.InvariantCulture, HasPassword, existing.Name));
            return;
        }

        // Known refusals of the book come before any account is added.
        if (!BookAllows(context, registry.Invites.Precheck(key))) return;

        var shown = existing?.Name;
        var addedHere = false;
        if (existing == null)
        {
            var change = registry.Add(typedName, source);
            if (!AccountCommandReplies.Check(context, registry, change, typedName)) return;
            shown = change.Account!.Name;
            addedHere = true;
        }

        var status = registry.Invites.Create(key, shown!, hours, source, out var code, out var expires);
        if (status == InviteStatus.NotSaved && addedHere)
        {
            // Only an account that this command just added goes again; one that existed before stays as it was.
            var removed = registry.Remove(typedName, source).Status == AccountChangeStatus.Done;
            CommandReply.Fail(context, NotSaved + string.Format(CultureInfo.InvariantCulture,
                removed ? AccountRemoved : AccountKept, shown));
            return;
        }

        if (!BookAllows(context, status)) return;

        // The only place the code leaves this method. It is not in a format string that a log line also uses.
        context.Source.SendMsg(string.Format(CultureInfo.InvariantCulture,
            "Invite for {0}. It is valid until {1} UTC and works once.", shown,
            expires.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        context.Source.SendMsg(code);
        context.Source.SendMsg(string.Format(CultureInfo.InvariantCulture,
            "Send the code to {0} alone. {0} joins, chooses \"Set up my login\", types the code as the server password and chooses a personal password. The code is typed in capitals exactly as shown. This text is shown once. If the name gets locked by wrong tries, run player unlock {0}.",
            shown));
        if (status == InviteStatus.Replaced)
            context.Source.SendMsg(string.Format(CultureInfo.InvariantCulture,
                "The earlier code for {0} no longer works.", shown));
    }

    private static void Cancel(ChatCommandContext context, AccountRegistry registry, string typedName, string source)
    {
        if (!Account.IsValidName(typedName))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        var key = Account.KeyOf(typedName);
        var shown = registry.Find(key)?.Name ?? typedName;
        var cancel = registry.Invites.Cancel(key, shown, source);
        if (cancel == InviteCancel.FileInvalid)
        {
            CommandReply.Fail(context, UnreadableText(registry.Invites));
            return;
        }

        if (cancel == InviteCancel.MemoryOnly)
        {
            CommandReply.Fail(context, string.Format(CultureInfo.InvariantCulture, CancelMemoryOnly, shown,
                registry.Invites.SaveFailure ?? "unknown", InviteBook.RetrySeconds));
            return;
        }

        context.Source.SendMsg(cancel == InviteCancel.Cancelled
            ? $"Cancelled the invite for {shown}."
            : $"{shown} has no live invite.");
    }

    /// <summary>The answer for a book whose file cannot be used: the problem kind and the file name, never a value.</summary>
    internal static string UnreadableText(InviteBook book) =>
        string.Format(CultureInfo.InvariantCulture, InvitesUnreadable, book.ReadProblem?.Render() ?? "invites.toml");

    // True when the status lets the command go on; else fails with its text.
    private static bool BookAllows(ChatCommandContext context, InviteStatus status)
    {
        string text;
        switch (status)
        {
            case InviteStatus.Created:
            case InviteStatus.Replaced:
                return true;
            case InviteStatus.Full:
                text = InvitesFull;
                break;
            case InviteStatus.NotUsable:
                text = FileInvalid;
                break;
            case InviteStatus.BadKey:
                text = AccountCommandReplies.BadName;
                break;
            default:
                text = NotSaved;
                break;
        }

        CommandReply.Fail(context, text);
        return false;
    }

    // Digits only, no sign and no fraction, 1 to 168.
    private static bool TryHours(string text, out int hours)
    {
        hours = 0;
        if (text.Length is 0 or > 3) return false;
        foreach (var c in text)
            if (c is < '0' or > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out hours)
               && hours is >= 1 and <= InviteBook.MaxHours;
    }
}
