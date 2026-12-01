using System.Runtime.CompilerServices;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Modules;

/// <summary>
/// The notes module. AfterLoad loads mailbox.toml from the data directory, registers /note, /notes and /mail and adds
/// the once-a-second delivery pass; Stopped writes the final state. A hosted game runs no module and gets no command.
/// </summary>
public static class NotesModule
{
    private static readonly ConditionalWeakTable<MultiplayerServer, MailboxService> Services = new();

    public static void BeforeLoad(ServerHost host) { }

    public static void AfterLoad(ServerHost host)
    {
        var server = host.Server;
        if (!server.IsStandaloneServer) return;

        var store = new MailboxStore(Path.Combine(host.DataDir, MailboxStore.FileName), () => server.UtcNow());
        store.Load();
        var journal = new JournalStore(Path.Combine(host.DataDir, JournalStore.FileName), () => server.UtcNow());
        journal.Load();
        var service = new MailboxService(server, store, journal);
        server.joinersSince = since =>
        {
            IReadOnlyList<string> names = journal.Entries.Where(e => e.Kind == "joined" && e.Utc > since && e.Name.Length > 0)
                .Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // The journal keeps 200 entries and 30 days: it reaches back to the time when it is younger than that and
            // not full, or when its oldest entry is not newer than the time.
            var complete = since >= server.UtcNow().AddDays(-JournalStore.MaxDays) &&
                           (journal.Entries.Count < JournalStore.MaxEntries || journal.Entries[0].Utc <= since);
            return (names, complete);
        };
        Services.Remove(server);
        Services.Add(server, service);

        ServerLog.Log($"Notes: {store.Notes.Count} notes, {store.Mails.Count} mails and " +
                      $"{journal.Entries.Count} journal entries" +
                      (store.Enabled ? "." : ", switched off; an admin turns them on with /notes on."));

        Register(server, "note", new NoteCommand(service), MailTexts.NoteDescription, "note <text>");
        Register(server, "notes", new NotesCommand(service), MailTexts.NotesDescription,
            "notes | notes remove <n> | notes clear | notes on | notes off");
        Register(server, "mail", new MailCommand(service), MailTexts.MailDescription, "mail <name> <text> | mail");
        Register(server, "seen", new SeenCommand(service), MailTexts.SeenDescription, "seen");
        server.events.Raised += service.OnEvent;
        server.EverySecond += service.OnSecond;
    }

    /// <summary>The service of a server, for tests and for later modules that add lines to the mailbox.</summary>
    public static MailboxService? For(MultiplayerServer server) =>
        Services.TryGetValue(server, out var service) ? service : null;

    public static void Started(ServerHost host) { }

    public static void Stopped(ServerHost host)
    {
        if (Services.TryGetValue(host.Server, out var service))
        {
            service.Store.Flush();
            service.Journal.Flush();
        }
    }

    private static void Register(MultiplayerServer server, string name, IChatCommand command, string description,
        string usage)
    {
        if (server.chatCmdManager.TryGetCommandInfo(name, out _))
            ServerLog.Error($"Command {name} is already registered; the notes module left it in place.");
        else
            server.RegisterChatCommand(new[] { name }, command, description, usage);
    }
}
