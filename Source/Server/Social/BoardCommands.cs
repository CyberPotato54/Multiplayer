using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using Multiplayer.Server.Notes;

namespace Multiplayer.Server.Social;

/// <summary>
/// The board of requests and offers: <c>/need</c> and <c>/spare</c> post a line, <c>/board</c> lists them, <c>/board remove
/// n</c> (the poster or an admin) and <c>/board done n</c> (the poster) take one off. Everything is text that the server
/// relays; nothing reads another colony's game. Posting shares the six per ten minutes window of /note and /mail.
/// </summary>
public sealed class BoardService(MultiplayerServer server, SocialService service)
{
    public static string LabelOf(MultiplayerServer server, BoardLine line)
    {
        // The colony the account lives in; failing that, the first colony it belongs to.
        var memory = server.factionMemory;
        int? faction = memory?.FactionOf(line.Key);
        if (faction == null && memory != null)
            foreach (var id in memory.FactionIds)
                if (memory.IsMember(line.Key, id))
                {
                    faction = id;
                    break;
                }

        return faction is { } found ? ColonyLabel.Of(server, found).Colony : line.Name + " (no colony yet)";
    }

    /// <summary>The line at join: how many open lines of other accounts there are, when there are any.</summary>
    public string? JoinLine(ServerPlayer player)
    {
        var board = service.Board;
        if (board == null) return null;
        board.Prune(server.UtcNow());
        var count = BoardRules.OpenOfOthers(board.Lines, MailboxService.KeyOf(player), server.UtcNow());
        return count > 0 ? BoardTexts.JoinLine(count) : null;
    }

    public IReadOnlyList<PageRow> Rows(ServerPlayer viewer)
    {
        var board = service.Board;
        if (board == null) return [];
        var now = server.UtcNow();
        var key = MailboxService.KeyOf(viewer);
        board.Prune(now);
        return board.Lines.Select(l => new PageRow(l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            BoardTexts.KindField(l.Kind, l.IsFilled), PlayerText.Show(LabelOf(server, l)), PlayerText.Show(l.Text),
            ((long)Math.Max(0, (now - l.CreatedUtc).TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            l.Key == key ? "1" : "0")).ToList();
    }
}

/// <summary><c>/need</c> and <c>/spare</c>.</summary>
public sealed class BoardPostCommand(MultiplayerServer server, SocialService service, BoardKind kind) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var board = service.Board!;
        var notes = Modules.NotesModule.For(server);
        if (context.Source is not ServerPlayer player || notes == null)
        {
            CommandReply.Fail(context, BoardTexts.NoAccount);
            return;
        }

        var now = server.UtcNow();
        board.Prune(now);
        var text = PlayerText.Show(string.Join(" ", context.RawArgs));
        if (text.Length == 0)
        {
            CommandReply.Fail(context, kind == BoardKind.Need ? BoardTexts.NeedUsage : BoardTexts.SpareUsage);
            return;
        }

        var key = MailboxService.KeyOf(player);
        switch (BoardRules.CanAdd(board.Lines, key, text))
        {
            case BoardAddResult.TooLong: CommandReply.Fail(context, BoardTexts.TooLong); return;
            case BoardAddResult.TooManyOwn: CommandReply.Fail(context, BoardTexts.TooManyOwn); return;
            case BoardAddResult.Full: CommandReply.Fail(context, BoardTexts.Full); return;
            case BoardAddResult.Empty: CommandReply.Fail(context, BoardTexts.NeedUsage); return;
        }

        if (notes.OverLimit(player))
        {
            CommandReply.Fail(context, MailTexts.RateLimited);
            return;
        }

        notes.CountPost(player);
        var line = board.Add(kind, key, player.Username, text, now);
        player.SendMsg(BoardTexts.Posted);
        server.events.Raise("board.posted", BoardTexts.PostedEvent(BoardService.LabelOf(server, line), kind, text), player.Username,
            new Dictionary<string, string> { ["kind"] = BoardTexts.KindField(kind, false) });
    }
}

/// <summary><c>/board</c>, <c>/board remove n</c>, <c>/board done n</c>.</summary>
public sealed class BoardCommand(MultiplayerServer server, SocialService service) : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;
    public override bool RaisesRunEvent(ChatCommandContext context) => false;

    public override void Execute(ChatCommandContext context)
    {
        var board = service.Board!;
        var now = server.UtcNow();
        board.Prune(now);
        var args = context.RawArgs;
        if (args.Count == 0)
        {
            List(context, board, now);
            return;
        }

        var verb = args[0].ToLowerInvariant();
        if (args.Count != 2 || (verb != "remove" && verb != "done"))
        {
            CommandReply.Fail(context, BoardTexts.BoardUsage);
            return;
        }

        if (context.Source is not ServerPlayer player)
        {
            CommandReply.Fail(context, BoardTexts.NoAccount);
            return;
        }

        // "#12" is the id of a post, which stays the same while others come and go (the window sends it); "3" is the place
        // in the list that /board shows, for typing.
        var lines = board.Lines;
        var byId = args[1].StartsWith('#');
        var number = byId ? args[1].Substring(1) : args[1];
        var line = !int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out var n) || n < 1
            ? null
            : byId ? lines.FirstOrDefault(l => l.Id == n) : n <= lines.Count ? lines[n - 1] : null;
        if (line == null)
        {
            CommandReply.Fail(context, BoardTexts.NoSuchLine);
            return;
        }

        var key = MailboxService.KeyOf(player);
        if (verb == "remove")
        {
            if (!BoardRules.CanRemove(line, key, CommandAuthority.Of(player) >= CommandAccess.Admin))
            {
                CommandReply.Fail(context, BoardTexts.NotYours);
                return;
            }

            board.Remove(line);
            player.SendMsg(BoardTexts.Removed);
            return;
        }

        if (line.Key != key)
        {
            CommandReply.Fail(context, BoardTexts.OnlyPoster);
            return;
        }

        if (line.IsFilled)
        {
            CommandReply.Fail(context, BoardTexts.AlreadyFilled);
            return;
        }

        board.MarkFilled(line, now);
        player.SendMsg(BoardTexts.MarkedFilled);
    }

    private void List(ChatCommandContext context, BoardStore board, DateTime now)
    {
        if (board.Lines.Count == 0)
        {
            context.Source.SendMsg(BoardTexts.Empty);
            return;
        }

        for (var i = 0; i < board.Lines.Count; i++)
        {
            var l = board.Lines[i];
            var since = l.FilledUtc ?? l.CreatedUtc;
            context.Source.SendRawMsg(BoardTexts.ListLine(i + 1, BoardService.LabelOf(server, l), l.Kind, l.Text,
                RelativeTime.Ago(now, since), l.IsFilled));
        }
    }
}
