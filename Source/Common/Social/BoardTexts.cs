namespace Multiplayer.Common.Social;

/// <summary>
/// The texts of the request and offer board, server and client. The [Board] lines are built from
/// <see cref="ChatPrefixes.Board"/>; a line holds player text, so the server sends it raw.
/// </summary>
public static class BoardTexts
{
    public const string SectionTitle = "Board";
    public const string NeedButton = "Need";
    public const string SpareButton = "Can spare";
    public const string RemoveButton = "Remove";
    public const string FilledButton = "Filled";
    public const string Empty = "Nothing is posted.";

    public const string Description = "The board: what colonies need or can spare.";
    public const string NeedDescription = "Post what your colony needs on the board.";
    public const string SpareDescription = "Post what your colony can spare on the board.";
    public const string BoardUsage = "Usage: /board | /board remove <n> | /board done <n>";
    public const string NeedUsage = "Usage: /need <text>, at most 60 characters.";
    public const string SpareUsage = "Usage: /spare <text>, at most 60 characters.";
    public const string TooLong = "Keep it to 60 characters.";
    public const string TooManyOwn = "You have 3 lines on the board. Remove or fill one first.";
    public const string Full = "The board is full. Try again when a line has gone.";
    public const string NoSuchLine = "There is no such line on the board.";
    public const string NotYours = "Only the one who posted a line, or an admin, can remove it.";
    public const string OnlyPoster = "Only the one who posted a line can mark it filled.";
    public const string AlreadyFilled = "That line is already filled.";
    public const string Posted = "Posted. It stays on the board for 14 days.";
    public const string Removed = "Removed.";
    public const string MarkedFilled = "Marked filled. It stays on the board for a day.";
    public const string NoAccount = "The board is for players.";

    public static string KindWord(BoardKind kind) => kind == BoardKind.Need ? "needs" : "can spare";

    /// <summary>A line of /board: <c>[Board] 1: ben's colony needs: 300 steel (2 days ago)</c>, or the filled form.</summary>
    public static string ListLine(int number, string colony, BoardKind kind, string text, string ago, bool filled) =>
        ChatPrefixes.Board + number + ": " + PlayerText.Show(colony) + (filled ? " filled: " : " " + KindWord(kind) + ": ") +
        PlayerText.Show(text) + " (" +
        (filled ? "filled, " : "") + ago + ")";

    public static string JoinLine(int count) =>
        ChatPrefixes.Board + count + (count == 1 ? " line" : " lines") + " on the board. /board shows them.";

    public static string PostedEvent(string colony, BoardKind kind, string text) =>
        PlayerText.Show(colony) + " " + KindWord(kind) + ": " + PlayerText.Show(text) + ".";

    /// <summary>The row of the Factions window: the colony, what it needs or can spare (or that it is filled), the text.</summary>
    public static string RowText(string colony, string kindField, string text) =>
        PlayerText.Show(colony) + " " +
        (kindField == "filled" ? "filled" : kindField == "need" ? KindWord(BoardKind.Need) : KindWord(BoardKind.Spare)) + ": " +
        PlayerText.Show(text);

    public static string KindField(BoardKind kind, bool filled) => filled ? "filled" : kind == BoardKind.Need ? "need" : "spare";
}
