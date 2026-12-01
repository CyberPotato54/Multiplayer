#nullable enable
using System.Linq;
using Multiplayer.Client.Social;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The board of requests and offers, as a section of the Factions window. The rows come from the server's page (PageCache
/// asks at most every five seconds while the window is open), and every action is a chat line that the server already
/// understands: /need, /spare, /board remove n and /board done n. The section draws and types; it changes no game state.
/// </summary>
public partial class FactionsWindow
{
    private string boardDraft = "";

    // The row texts are built once for each page that arrives, not on every frame.
    private PageRow[]? boardRowsSeen;
    private string[] boardRowTexts = [];

    private void DoBoardSection()
    {
        if (Multiplayer.game?.gameComp?.multifaction != true) return;
        if (Multiplayer.session?.ConnectedToStandaloneServer != true) return;

        using (MpStyle.Set(GameFont.Medium))
            Layouter.Label(BoardTexts.SectionTitle);

        PageCache.Request(PageKind.Board);
        var rows = PageCache.Get(PageKind.Board)?.Rows;
        if (rows == null || rows.Length == 0)
            Layouter.Label(BoardTexts.Empty);
        else
        {
            if (!ReferenceEquals(rows, boardRowsSeen))
            {
                boardRowsSeen = rows;
                boardRowTexts = rows.Select(r => BoardTexts.RowText(r.f2 ?? "", r.f1 ?? "", r.f3 ?? "")).ToArray();
            }

            for (var i = 0; i < rows.Length; i++)
                DoBoardRow(boardRowTexts[i], rows[i]);
        }

        // The editor: one line of at most 60 characters, posted as a need or as something to spare.
        Layouter.FixedHeight(28f);
        boardDraft = Widgets.TextField(Layouter.LastRect(), boardDraft, BoardRules.MaxText);
        Layouter.BeginHorizontal();
        var hasText = boardDraft.Trim().Length > 0;
        if (Layouter.Button(BoardTexts.NeedButton, 110f, 24f) && hasText) PostBoardLine("/need ");
        if (Layouter.Button(BoardTexts.SpareButton, 110f, 24f) && hasText) PostBoardLine("/spare ");
        Layouter.EndHorizontal();

        // The chronicle of the week is one click away from the board.
        Layouter.BeginHorizontal();
        if (Layouter.Button(ChronicleTexts.ChronicleButton, 110f, 24f)) ToggleChronicleWindow();
        Layouter.EndHorizontal();
    }

    private static void ToggleChronicleWindow()
    {
        var open = Find.WindowStack.WindowOfType<ChronicleWindow>();
        if (open != null)
            open.Close();
        else
            Find.WindowStack.Add(new ChronicleWindow());
    }

    private static void DoBoardRow(string text, PageRow row)
    {
        var filled = row.f1 == "filled";
        Layouter.BeginHorizontal();
        Layouter.Label(text, true);
        if (row.f5 == "1")
        {
            // The id of the post, not its place: the list moves while the page is a few seconds old.
            if (!filled && Layouter.Button(BoardTexts.FilledButton, 70f, 24f)) SendBoardLine("/board done #" + row.f0);
            if (Layouter.Button(BoardTexts.RemoveButton, 80f, 24f)) SendBoardLine("/board remove #" + row.f0);
        }

        Layouter.EndHorizontal();
    }

    private void PostBoardLine(string verb)
    {
        SendBoardLine(verb + boardDraft.Trim());
        boardDraft = "";
    }

    private static void SendBoardLine(string line)
    {
        if (Multiplayer.Client is not { State: ConnectionStateEnum.ClientPlaying }) return;
        Multiplayer.Client.Send(ClientChatPacket.Create(line));
    }
}
