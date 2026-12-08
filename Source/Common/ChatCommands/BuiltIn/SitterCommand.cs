using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

/// <summary>
/// /sitter: lets a friend run a colony while its players are away (D7). The first word is a subcommand (end, take, back,
/// list, grant); any other first word is the friend's name, so a player named like a subcommand is let in with
/// /sitter grant &lt;name&gt;. The rules and the replies are the sitter service's.
/// </summary>
[ChatCommand("sitter", Description = "Lets a friend run your colony while you are away.",
    Usage = "sitter <name> [hours] | sitter end | sitter take | sitter back | sitter list")]
public class SitterCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "list";

        if (Server.sitters is not { } service)
        {
            CommandReply.Fail(context, SitterTexts.Off);
            return;
        }

        if (!Run(context, service, args, sub))
            CommandReply.Fail(context, SitterTexts.Usage);
    }

    // True when the words fit a form, whether or not the service then agreed.
    private static bool Run(ChatCommandContext context, SitterService service, IReadOnlyList<string> args, string sub)
    {
        switch (sub)
        {
            case "list":
                if (args.Count > 1) return false;
                service.List(context.Source);
                return true;
            case "end":
            {
                if (args.Count > 2) return false;
                int? id = null;
                if (args.Count == 2)
                {
                    if (!TryFaction(args[1], out var parsed)) return false;
                    id = parsed;
                }

                service.End(context.Source, id);
                return true;
            }
            case "take":
            {
                if (args.Count > 2) return false;
                int? id = null;
                if (args.Count == 2)
                {
                    if (!TryFaction(args[1], out var parsed)) return false;
                    id = parsed;
                }

                // The service tells the player why when it refuses.
                if (context.Source is ServerPlayer taker) service.Take(taker, id);
                else CommandReply.Fail(context, SitterTexts.NoGrant);
                return true;
            }
            case "back":
                if (args.Count != 1) return false;
                if (context.Source is ServerPlayer backer) service.Back(backer);
                else CommandReply.Fail(context, SitterTexts.NoGrant);
                return true;
            case "grant":
                return args.Count >= 2 && Grant(context, service, args[1], args.Skip(2).ToList());
            default:
                return Grant(context, service, args[0], args.Skip(1).ToList());
        }
    }

    // rest: [hours] [factionId]
    private static bool Grant(ChatCommandContext context, SitterService service, string name, IReadOnlyList<string> rest)
    {
        if (rest.Count > 2) return false;
        int? hours = null, faction = null;
        if (rest.Count >= 1)
        {
            if (!TryHours(rest[0], out var h)) return false;
            hours = h;
        }

        if (rest.Count == 2)
        {
            if (!TryFaction(rest[1], out var f)) return false;
            faction = f;
        }

        service.Grant(context.Source, name, hours, faction);
        return true;
    }

    private static bool IsDigits(string text, int max) =>
        text.Length >= 1 && text.Length <= max && text.All(c => c is >= '0' and <= '9');

    // Hours are one to four digits; the service clamps them.
    private static bool TryHours(string text, out int hours)
    {
        hours = 0;
        return IsDigits(text, 4) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out hours);
    }

    // A faction id of an admin's third word: one to nine digits.
    private static bool TryFaction(string text, out int id)
    {
        id = 0;
        return IsDigits(text, 9) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

}
