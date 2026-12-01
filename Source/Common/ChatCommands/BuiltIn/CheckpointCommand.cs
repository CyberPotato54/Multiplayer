using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("checkpoint", Description = "Make a named join point that history pruning keeps.",
    Usage = "checkpoint <label> | checkpoint latest <label>", RequiresHost = true)]
public class CheckpointCommand : ChatCommand
{
    public const string LabelRule = "A label is 1 to 24 characters: a letter first, then letters, digits, _ and -.";

    private const string UsageText = "Usage: checkpoint <label> | checkpoint latest <label>";

    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.history != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var latest = args.Count == 2 && string.Equals(args[0], "latest", System.StringComparison.OrdinalIgnoreCase);
        if (args.Count != 1 && !latest)
        {
            CommandReply.Fail(context, UsageText);
            return;
        }
        if (args.Count == 1 && string.Equals(args[0], "latest", System.StringComparison.OrdinalIgnoreCase))
        {
            CommandReply.Fail(context, UsageText);
            return;
        }

        var label = CheckpointLabel.Normalize(args[latest ? 1 : 0]);
        if (label == null)
        {
            CommandReply.Fail(context, LabelRule);
            return;
        }
        if (CheckpointLabel.IsReserved(label))
        {
            CommandReply.Fail(context, $"\"{label}\" is not allowed as a label.");
            return;
        }

        // The auto labels are taken by server code. A player never takes one, and a new join point never carries one.
        if (CheckpointLabel.IsAuto(label) && (!latest || context.Source is ServerPlayer))
        {
            CommandReply.Fail(context, OwnerSafetyTexts.KeptForServer(label));
            return;
        }

        var history = Server.history;
        if (history == null || !HistorySettings.Of(Server).History.Enabled)
        {
            CommandReply.Fail(context, "History is off, so there is nowhere to keep a checkpoint.");
            return;
        }
        if (Server.BootstrapMode || Server.worldData.savedGame == null)
        {
            CommandReply.Fail(context, "There is no world to checkpoint.");
            return;
        }

        if (latest)
        {
            NameLatest(context, history, label);
            return;
        }

        var used = history.ResolveLabel(label);
        if (used != null)
        {
            CommandReply.Fail(context,
                $"The label \"{label}\" is already used by generation {used.Seq.ToString(CultureInfo.InvariantCulture)}. Pick another label.");
            return;
        }

        if (!Server.worldData.TryStartJoinPointCreation(true, sourcePlayer: context.Source as ServerPlayer,
                cause: JoinPointCauses.Command, label: label))
        {
            context.Source.SendMsg("Join point creation already in progress.");
            return;
        }

        context.Source.SendMsg($"Checkpoint \"{label}\" started. It is kept when the join point is written.");
    }

    // checkpoint latest <label>: names the newest stored generation, with no join point and no wait.
    private void NameLatest(ChatCommandContext context, StandaloneHistory history, string label)
    {
        if (CheckpointLabel.IsAuto(label))
        {
            var outcome = history.KeepAuto(label, int.MaxValue, OwnerSafetyTexts.WhyOf(label));
            if (outcome == KeepOutcome.Held)
            {
                CommandReply.Fail(context, OwnerSafetyTexts.KeepHeld(label, DesyncSettings.Of(Server).StormMinutes));
                return;
            }
            if (outcome is KeepOutcome.NoGeneration or KeepOutcome.Off)
            {
                CommandReply.Fail(context, OwnerSafetyTexts.NoGenerationToName);
                return;
            }
            var kept = history.ResolveLabel(label);
            context.Source.SendMsg(OwnerSafetyTexts.NowCheckpoint(kept?.Seq ?? 0, label));
            return;
        }

        var used = history.ResolveLabel(label);
        if (used != null)
        {
            CommandReply.Fail(context,
                $"The label \"{label}\" is already used by generation {used.Seq.ToString(CultureInfo.InvariantCulture)}. Pick another label.");
            return;
        }

        GenerationInfo? named;
        try { named = history.KeepOwner(label); }
        catch (System.Exception e)
        {
            CommandReply.Fail(context, $"The checkpoint could not be written: {e.GetType().Name}.");
            return;
        }
        if (named == null)
        {
            CommandReply.Fail(context, OwnerSafetyTexts.NoGenerationToName);
            return;
        }
        context.Source.SendMsg(OwnerSafetyTexts.NowCheckpoint(named.Seq, label));
    }
}
