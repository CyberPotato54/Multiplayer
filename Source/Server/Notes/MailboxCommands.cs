using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Server.Notes;

/// <summary>The <c>note</c> command: leaves a note for every account. Everyone may use it.</summary>
public sealed class NoteCommand(MailboxService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;
    public override void Execute(ChatCommandContext context) => service.Note(context);
}

/// <summary>The <c>notes</c> command: lists the notes; removes, clears and the switch are the rest.</summary>
public sealed class NotesCommand(MailboxService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;

    /// <summary>The list is no event; a removal, a clear and the switch are.</summary>
    public override bool RaisesRunEvent(ChatCommandContext context) =>
        context.RawArgs.Count > 0 && context.RawArgs[0].ToLowerInvariant() is "remove" or "clear" or "on" or "off";

    public override void Execute(ChatCommandContext context) => service.Notes(context);
}

/// <summary>The <c>seen</c> command: lists each account's last visit. Everyone may use it.</summary>
public sealed class SeenCommand(MailboxService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;
    public override void Execute(ChatCommandContext context) => service.Seen(context);
}

/// <summary>The <c>mail</c> command: leaves mail for one account, or lists the caller's mail.</summary>
public sealed class MailCommand(MailboxService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;
    public override void Execute(ChatCommandContext context) => service.Mail(context);
}
