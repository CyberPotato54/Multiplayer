#nullable enable
using Multiplayer.Common.Social;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Exchange;
using Multiplayer.Client.Util;
using Multiplayer.Common.Exchange;
using Verse;

namespace Multiplayer.Client.Factions;

public partial class FactionsWindow
{
    private void DoExchangeSection()
    {
        if (Multiplayer.game?.gameComp?.multifaction != true) return;

        using (MpStyle.Set(GameFont.Medium))
            Layouter.Label(StockTexts.Section);

        var local = Multiplayer.RealPlayerFaction;
        var localIsReal = ExchangeFactions.IsReal(local);
        var colonies = PlayerFactions.AllReal().ToList();
        var rows = StockRules.SectionRows(localIsReal,
            colonies.Select(f => (f.loadID, ExchangeFactions.CanExchange(local, f))));
        var notice = StockRules.SectionNotice(localIsReal, rows.Count);

        if (notice != null)
        {
            Layouter.Label(notice);
            return;
        }

        foreach (var id in rows)
        {
            var faction = colonies.First(f => f.loadID == id);
            var name = PlayerText.Show(ExchangeFactions.NameOf(faction));

            Layouter.BeginHorizontal();
            Layouter.Label(name);
            if (Layouter.Button(StockTexts.StockButton, 80f, 24f))
                ToggleStockWindow(id);
            TooltipHandler.TipRegion(Layouter.LastRect(), StockTexts.StockTip(name));
            Layouter.EndHorizontal();
        }
    }

    private static void ToggleStockWindow(int factionId)
    {
        var open = Find.WindowStack.Windows.OfType<StockViewWindow>().FirstOrDefault(w => w.FactionId == factionId);
        if (open != null)
            open.Close();
        else
            Find.WindowStack.Add(new StockViewWindow(factionId));
    }
}
