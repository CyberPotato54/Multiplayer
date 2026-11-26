using System;
using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("rollback", Description = "Roll the world back to a stored generation at the next start.",
    Usage = "rollback <id or number> [confirm]", RequiresHost = true)]
public class RollbackCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.history != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var history = Server.history;
        if (history == null) return;

        var source = context.Source;
        if (!HistorySettings.Of(Server).History.RollbackFromChat && CommandAuthority.Of(source) != CommandAccess.Local)
        {
            CommandReply.Fail(context, "A rollback from chat is turned off on this server. Use the console.");
            return;
        }

        var args = context.RawArgs;
        var confirm = args.Count == 2 && string.Equals(args[1], "confirm", StringComparison.OrdinalIgnoreCase);
        if (args.Count is < 1 or > 2 || (args.Count == 2 && !confirm))
        {
            CommandReply.Fail(context, "Usage: rollback <id or number> [confirm]");
            return;
        }

        if (Server.BootstrapMode || Server.worldData.savedGame == null)
        {
            CommandReply.Fail(context, "There is no world to roll back.");
            return;
        }

        var target = history.Resolve(args[0]);
        if (target == null)
        {
            CommandReply.Fail(context, $"No generation \"{HistoryText.Clean(args[0])}\". Use saves to list them.");
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        if (!confirm)
        {
            var who = target.Issuer.Length > 0 ? $"issuer {target.Issuer}" : $"kind {target.Kind}";
            source.SendMsg($"Generation {target.Seq.ToString(inv)} ({target.Id}): {HistoryText.Utc(target.CreatedUtc)}, " +
                           $"tick {target.Tick.ToString(inv)}, {HistoryText.MiB1(target.Bytes)} MiB, {who}.");
            source.SendMsg(target.Tick > Server.gameTimer
                ? $"A rollback moves the world forward to tick {target.Tick.ToString(inv)} and disconnects everyone. The state of now is kept as a new generation."
                : $"A rollback discards {((long)Server.gameTimer - target.Tick).ToString(inv)} ticks of play and disconnects everyone. The state of now is kept as a new generation.");
            var inForce = Server.InitData?.ModsHash ?? "";
            if (target.ModsHash.Length > 0 && target.ModsHash != inForce)
                source.SendMsg("The mod reference has changed since this generation was written.");
            source.SendMsg($"To do it, send: rollback {target.Seq.ToString(inv)} confirm");
            return;
        }

        if (!Server.running || history.RestoreRequested)
        {
            CommandReply.Fail(context, "A rollback is already requested.");
            return;
        }

        var why = history.Verify(target.Id, out _);
        if (why != null)
        {
            CommandReply.Fail(context, $"Generation {target.Seq.ToString(inv)} cannot be used: {why}.");
            return;
        }

        var cannotKeep = history.CannotKeepCurrent(Server.worldData, target.Id);
        if (cannotKeep != null)
        {
            CommandReply.Fail(context,
                $"The current state cannot be kept as a restore point: {cannotKeep}. Let a player save, then try again.");
            return;
        }

        var name = CommandAuthority.SourceName(source);
        try
        {
            history.RequestRestore(target, name, "command");
        }
        catch (Exception e)
        {
            CommandReply.Fail(context, $"Could not write the request: {e.Message}.");
            return;
        }

        var text = $"Rollback: {name} asked for generation {target.Id} (tick {target.Tick.ToString(inv)}). The server stops now and applies it at the next start.";
        ServerLog.Log(text);
        source.SendMsg($"Rollback to generation {target.Seq.ToString(inv)} is requested. The server stops now and applies it at the next start.");
        Server.SendChat($"Server: rolling back to the save of {HistoryText.Utc(target.CreatedUtc)}, asked by {name}. The server restarts now.");
        Server.events.Raise("rollback.requested", text, source is ServerPlayer p ? p.Username : null,
            new Dictionary<string, string>
            {
                ["generation"] = target.Id,
                ["tick"] = target.Tick.ToString(inv),
            });
        Server.running = false;
    }
}
