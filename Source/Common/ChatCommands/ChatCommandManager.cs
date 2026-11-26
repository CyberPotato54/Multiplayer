using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common;

namespace Multiplayer.Common.ChatCommands;

public class ChatCommandManager
{
    private readonly MultiplayerServer server;
    private readonly IDictionary<string, ChatCommandRegistration> handlers = new Dictionary<string, ChatCommandRegistration>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> replacedNames = [];

    /// <summary>Every name that a registration took over from a different command object.</summary>
    public IReadOnlyList<string> ReplacedNames => replacedNames;

    public ChatCommandManager(MultiplayerServer server)
    {
        this.server = server;
    }

    public void Handle(IChatSource source, string cmd)
    {
        if (!CommandTokenizer.TryTokenize(cmd, out var parts, out var error))
        {
            source.SendMsg(error ?? "Invalid command arguments.");
            return;
        }

        if (parts.Length == 0)
            return;

        if (handlers.TryGetValue(parts[0], out var registration))
        {
            if (!registration.Info.CanUse(source))
                source.SendMsg(registration.Info.PermissionDeniedMessage);
            else
            {
                // The level is read before the command runs, so a command that changes its caller's rights still
                // raises its event, and a command that promotes its caller raises none.
                var level = CommandAuthority.Of(source);
                var context = new ChatCommandContext(source, parts[0], parts.Skip(1).ToArray());
                registration.Command.Execute(context);

                if (level >= CommandAccess.Admin && (registration.Command as ChatCommand)?.RaisesRunEvent(context) != false)
                {
                    var who = CommandAuthority.SourceName(source);
                    var name = registration.Info.PrimaryName;
                    server.events.Raise("command.run", $"{who} ran {name}.",
                        source is ServerPlayer player ? player.Username : null,
                        new Dictionary<string, string> { ["command"] = name, ["source"] = who });
                }
            }
        }
        else
        {
            source.SendMsg("Invalid command. Use help or ? to list available commands.");
        }
    }

    public void AddCommand(string name, IChatCommand command, ChatCommandInfo info) =>
        AddCommands([name], command, info);

    public void AddCommand(string name, IChatCommand command)
    {
        var names = handlers
            .Where(entry => ReferenceEquals(entry.Value.Command, command))
            .Select(entry => entry.Key)
            .Append(name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var info = new ChatCommandInfo(command, names, GetDescription(command), GetUsage(command), RequiresHost(command));
        AddCommands(names, command, info);
    }

    public void AddCommands(string[] names, IChatCommand command, string description, string usage, bool requiresHost)
    {
        var registeredNames = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var info = new ChatCommandInfo(command, registeredNames, description, usage, requiresHost);
        AddCommands(registeredNames, command, info);
    }

    private void AddCommands(string[] names, IChatCommand command, ChatCommandInfo info)
    {
        if (command is ChatCommand chatCommand)
            chatCommand.ConfigurePermissions(info.RequiresHost);

        foreach (var name in names)
        {
            if (handlers.TryGetValue(name, out var existing) && !ReferenceEquals(existing.Command, command) &&
                !replacedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                replacedNames.Add(name);

            handlers[name] = new ChatCommandRegistration(command, info);
        }
    }

    private static string GetDescription(IChatCommand command) =>
        command is IChatCommandMetadata metadata ? metadata.Description : string.Empty;

    private static string GetUsage(IChatCommand command) =>
        command is IChatCommandMetadata metadata ? metadata.Usage : string.Empty;

    private static bool RequiresHost(IChatCommand command) =>
        command is IChatCommandMetadata { RequiresHost: true };

    public IEnumerable<string> GetCommandNames() => handlers.Keys.OrderBy(name => name);

    public IEnumerable<ChatCommandInfo> GetCommandInfos()
    {
        return handlers
            .Select(entry => entry.Value.Info)
            .Distinct()
            .OrderBy(info => info.PrimaryName);
    }

    public bool TryGetCommandInfo(string name, out ChatCommandInfo info)
    {
        if (handlers.TryGetValue(name, out var registration))
        {
            info = registration.Info;
            return true;
        }

        info = null!;
        return false;
    }
}
