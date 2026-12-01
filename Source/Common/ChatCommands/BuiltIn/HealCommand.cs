namespace Multiplayer.Common.ChatCommands;

[ChatCommand("heal", Description = "Show or end the stop of desync healing that the heal-storm breaker makes.",
    Usage = "heal [status|resume]", RequiresHost = true)]
public class HealCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var word = args.Count == 0 ? "status" : args[0].ToLowerInvariant();
        if (args.Count > 1 || (word != "status" && word != "resume"))
        {
            CommandReply.Fail(context, OwnerSafetyTexts.HealUsage);
            return;
        }

        var healer = Server.driftHealer;
        var settings = DesyncSettings.Of(Server);
        if (word == "resume")
        {
            Resume(context, healer, settings);
            return;
        }

        var source = context.Source;
        if (healer.StormTripped)
            source.SendMsg(OwnerSafetyTexts.HealStoppedFor(healer.StormMinutesLeft, healer.StormReasonText));
        else
            source.SendMsg(healer.Enabled ? OwnerSafetyTexts.HealOn : OwnerSafetyTexts.HealOffInSettings);
        source.SendMsg(OwnerSafetyTexts.ReloadsLine(settings.StormMinutes, healer.ReloadsInWindow, settings.StormHeals));
    }

    private void Resume(ChatCommandContext context, DriftHealer healer, DesyncSettings settings)
    {
        var source = context.Source;
        if (!healer.ResumeStorm(CommandAuthority.SourceName(source)))
        {
            source.SendMsg(OwnerSafetyTexts.HealNotStopped);
            return;
        }

        source.SendMsg(OwnerSafetyTexts.HealResumed);
        if (settings.StormHeals > 0 && healer.ReloadsInWindow >= settings.StormHeals)
            source.SendMsg(OwnerSafetyTexts.CountStands);
    }
}
