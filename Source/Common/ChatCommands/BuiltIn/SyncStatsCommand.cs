using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("syncstats", Description = "Print the desync check counters (server console only).", Usage = "syncstats")]
public class SyncStatsCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Local;

    public override void Execute(ChatCommandContext context)
    {
        var monitor = Server.syncMonitor;
        var stats = monitor.Stats();
        var send = context.Source;

        send.SendMsg(
            $"syncstats monitor mode={Server.settings.standaloneDesyncCheck} " +
            $"reference={monitor.Reference?.Username ?? "none"} " +
            $"lastReferenceTick={monitor.LastReferenceOpinionTick} changes={monitor.ReferenceChanges}");

        var segments = 0;
        foreach (var s in stats)
        {
            send.SendMsg(
                $"syncstats player={s.Player} reference={Bool(s.IsReference)} expected={s.Expected} " +
                $"compared={s.Compared} dropped={s.Dropped} last={s.LastComparedTick} " +
                $"diverged={Bool(s.Diverged)} at={s.DivergedTick}");
        }

        foreach (var s in stats)
        {
            foreach (var seg in s.Segments)
            {
                segments++;
                send.SendMsg(
                    $"syncstats segment player={s.Player} reference={seg.Reference} first={seg.FirstTick} " +
                    $"last={seg.LastTick} expected={seg.Expected} compared={seg.Compared} dropped={seg.Dropped} " +
                    $"closed={seg.ClosedBy}");
            }
        }

        send.SendMsg($"syncstats end players={stats.Count} segments={segments}");
    }

    private static string Bool(bool value) => value ? "true" : "false";
}
