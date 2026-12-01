using System;
using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("rollback", Description = "Roll the world back to a stored generation at the next start.",
    Usage = "rollback <id, number or label> [confirm | --preview]", RequiresHost = true)]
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
        var preview = args.Count == 2 && string.Equals(args[1], "--preview", StringComparison.OrdinalIgnoreCase);
        if (args.Count is < 1 or > 2 || (args.Count == 2 && !confirm && !preview))
        {
            CommandReply.Fail(context, OwnerSafetyTexts.PreviewUsage);
            return;
        }

        if (Server.BootstrapMode || Server.worldData.savedGame == null)
        {
            CommandReply.Fail(context, "There is no world to roll back.");
            return;
        }

        var target = history.Resolve(args[0]) ?? history.ResolveLabel(args[0]);
        if (target == null)
        {
            CommandReply.Fail(context, $"No generation \"{HistoryText.Clean(args[0])}\". Use saves to list them.");
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        if (!confirm)
        {
            var who = target.Issuer.Length > 0 ? $"issuer {target.Issuer}" : $"kind {target.Kind}";
            var named = target.Label.Length > 0 ? $" [{target.Label}]" : "";
            source.SendMsg($"Generation {target.Seq.ToString(inv)}{named} ({target.Id}): {HistoryText.Utc(target.CreatedUtc)}, " +
                           $"tick {target.Tick.ToString(inv)}, {HistoryText.MiB1(target.Bytes)} MiB, {who}.");
            source.SendMsg(target.Tick > Server.gameTimer
                ? $"A rollback moves the world forward to tick {target.Tick.ToString(inv)} and disconnects everyone. The state of now is kept as a new generation."
                : $"A rollback discards {((long)Server.gameTimer - target.Tick).ToString(inv)} ticks of play and disconnects everyone. The state of now is kept as a new generation.");
            var inForce = Server.InitData?.ModsHash ?? "";
            foreach (var line in RollbackPreview.Build(PreviewInputOf(history, target, target.ModsHash.Length > 0 && target.ModsHash != inForce)))
                source.SendMsg(line);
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

        var lost = (long)Server.gameTimer - target.Tick;
        var utc = HistoryText.Utc(target.CreatedUtc);
        var text = $"Rollback: {name} asked for generation {target.Id} (tick {target.Tick.ToString(inv)}). The server stops now and applies it at the next start.";
        ServerLog.Log(text);
        source.SendMsg($"Rollback to generation {target.Seq.ToString(inv)} is requested. The server stops now and applies it at the next start.");
        Server.SendChat(OwnerSafetyTexts.RollbackChat(utc, name, lost));
        Server.events.Raise("rollback.requested", OwnerSafetyTexts.RollbackRequested(utc, name, lost),
            source is ServerPlayer p ? p.Username : null,
            new Dictionary<string, string>
            {
                ["generation"] = target.Id,
                ["tick"] = target.Tick.ToString(inv),
                ["lostTicks"] = lost.ToString(inv),
            });
        Server.running = false;
    }

    private const long PreviewReadMillis = 5000, MaxMapFileBytes = 48L * 1024 * 1024, MaxMapInflatedBytes = 128L * 1024 * 1024;

    // The clocks are read from the stored map files on the server thread, 5 seconds in all; what is not read in time
    // prints as "cannot be read", and a failure of one map never fails the preview.
    private PreviewInput PreviewInputOf(StandaloneHistory history, GenerationInfo target, bool modsChanged)
    {
        var async = Server.offlinePolicy?.WorldIsAsync;
        var colonies = new List<PreviewColony>();
        var owners = Server.offlinePolicy?.Owners;
        if (async != false && owners != null)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (var faction in owners.Factions)
            {
                var name = ColonyLabel.Of(Server, faction).Lead;
                long? now = null, then = null;
                var nowOk = true;
                var thenOk = true;
                foreach (var map in owners.MapsOf(faction))
                {
                    var left = PreviewReadMillis - timer.ElapsedMilliseconds;
                    var current = left > 0 ? ClockOf(Server.worldData.mapData.TryGetValue(map, out var data) ? data : null, left) : null;
                    var stored = left > 0 ? ClockOf(history.ReadStoredMap(target.Id, map, MaxMapFileBytes), left) : null;
                    if (current == null) nowOk = false; else now = Math.Max(now ?? 0, current.Value);
                    if (stored == null) thenOk = false; else then = Math.Max(then ?? 0, stored.Value);
                }
                colonies.Add(new PreviewColony(name, nowOk ? now : null, thenOk ? then : null));
            }
        }

        IReadOnlyList<string> joiners = new List<string>();
        var complete = true;
        try
        {
            if (Server.joinersSince?.Invoke(target.CreatedUtc) is { } found) (joiners, complete) = found;
        }
        catch (Exception) { complete = false; }
        return new PreviewInput(target.CreatedUtc, Server.UtcNow(), target.Tick, Server.gameTimer, async, colonies, joiners,
            modsChanged, complete);
    }

    private static long? ClockOf(byte[]? gzip, long millis)
    {
        if (gzip == null) return null;
        try { return StoredWorld.MapTicks(gzip, new StoredWorldLimits(MaxBytes: MaxMapInflatedBytes, MaxMillis: millis)); }
        catch (Exception) { return null; }
    }
}
