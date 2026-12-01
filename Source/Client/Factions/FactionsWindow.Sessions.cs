#nullable enable
using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using Multiplayer.API;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

public partial class FactionsWindow
{
    private record PausingRow(
        Session Session, SessionCancelRow Table, string Map, string Owner, FloatMenuOption? Open);

    private void DoPausingDialogs()
    {
        var rows = new List<PausingRow>();

        try
        {
            foreach (var s in SessionCancel.PausingSessions())
            {
                try
                {
                    var owner = SessionCancel.OwnerOf(s);
                    rows.Add(new PausingRow(s, SessionCancel.RowFor(s), SessionCancel.MapLabel(s),
                        owner != null ? PlayerText.Show(owner.Name) : "nobody", SessionCancel.OpenOption(s)));
                }
                catch (Exception e)
                {
                    Log.ErrorOnce($"Pausing dialogs: {s.GetType().Name} failed: {e}", s.GetType().FullName.GetHashCode());
                }
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Pausing dialogs: failed: {e}", 0x4D460601);
        }

        using (MpStyle.Set(GameFont.Medium))
            Layouter.Label("Pausing dialogs");

        if (rows.Count == 0)
        {
            Layouter.Label("No dialog is pausing.");
            return;
        }

        foreach (var row in rows)
        {
            Layouter.BeginHorizontal();
            Layouter.Label(row.Table.Label);
            Layouter.Label(row.Map);
            Layouter.Label(row.Owner);

            if (row.Open != null && Layouter.Button("Open", 70f, 24f))
                row.Open.action?.Invoke();

            if (row.Table.Entry == SessionCancelEntry.Cancel && Layouter.Button("Cancel", 70f, 24f))
                SessionCancel.AskCancel(row.Session, row.Table.Label);

            if (row.Table.Note != null)
                Layouter.Label(row.Table.Note);

            Layouter.EndHorizontal();
        }
    }
}
