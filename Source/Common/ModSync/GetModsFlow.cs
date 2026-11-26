using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>What the flow needs from Steam. The client adapter wraps the Steamworks calls.</summary>
public interface IWorkshopPort
{
    bool SteamRunning { get; }
    void Subscribe(ulong workshopId);
    void Download(ulong workshopId);
    uint ItemState(ulong workshopId);
    int? Percent(ulong workshopId);
}

public enum GetModsRowState : byte { Waiting, Subscribed, Downloading, Installed, Failed, AskOwner }

public enum GetModsPhase : byte { Ready, Working, Stalled, Failed, Done }

public sealed class GetModsRow
{
    public GetModsItem Item { get; }
    public GetModsRowState State { get; internal set; }
    public int? Percent { get; internal set; }
    public string? Failure { get; internal set; }

    internal GetModsRow(GetModsItem item)
    {
        Item = item;
        State = item.WorkshopId == 0 ? GetModsRowState.AskOwner : GetModsRowState.Waiting;
    }

    internal bool HasId => Item.WorkshopId != 0;
}

/// <summary>
/// The download flow of the Get the server's mods window. It subscribes and downloads each item through the port,
/// waits for Steam and reports stalls, failures and Steam stopping. It never touches the active mods.
/// </summary>
public sealed class GetModsFlow
{
    public const double StallSeconds = 300;

    private readonly List<GetModsRow> rows;
    private readonly IWorkshopPort steam;
    private double progressClock;

    public GetModsFlow(IReadOnlyList<GetModsItem> missing, bool syncAfter, IWorkshopPort steam)
    {
        rows = missing.Select(i => new GetModsRow(i)).ToList();
        SyncAfter = syncAfter;
        this.steam = steam;
    }

    public IReadOnlyList<GetModsRow> Rows => rows;
    public GetModsPhase Phase { get; private set; } = GetModsPhase.Ready;
    public bool SyncAfter { get; }
    public string? StopText { get; private set; }

    public void Start(double now)
    {
        if (Phase != GetModsPhase.Ready) return;

        if (!steam.SteamRunning)
        {
            Fail(GetModsTexts.NoSteam);
            return;
        }

        var withId = rows.Where(r => r.HasId).ToList();
        foreach (var row in withId) steam.Subscribe(row.Item.WorkshopId);
        foreach (var row in withId)
        {
            steam.Download(row.Item.WorkshopId);
            row.State = GetModsRowState.Subscribed;
        }

        progressClock = now;
        Phase = GetModsPhase.Working;
        if (withId.Count == 0) Phase = GetModsPhase.Done;
    }

    public void Update(double now)
    {
        if (Phase != GetModsPhase.Working && Phase != GetModsPhase.Stalled) return;

        if (!steam.SteamRunning)
        {
            Fail(GetModsTexts.SteamStopped);
            return;
        }

        // A stall keeps reading the items, so a player who comes back after Steam finished finds the flow done.
        // Progress alone leaves the stall in place; Keep waiting or every item idle ends it.
        var changed = false;
        foreach (var row in rows.Where(r => r.HasId))
        {
            var id = row.Item.WorkshopId;
            var idle = WorkshopUpdate.ItemIdle(steam.ItemState(id));
            var state = idle ? GetModsRowState.Installed : GetModsRowState.Downloading;
            var percent = idle ? null : steam.Percent(id);
            if (row.State != state || row.Percent != percent) changed = true;
            row.State = state;
            row.Percent = percent;
        }

        if (rows.Where(r => r.HasId).All(r => r.State == GetModsRowState.Installed))
        {
            Phase = GetModsPhase.Done;
            StopText = null;
            return;
        }

        if (Phase != GetModsPhase.Working) return;

        if (changed) progressClock = now;

        if (now - progressClock >= StallSeconds)
        {
            Phase = GetModsPhase.Stalled;
            StopText = GetModsTexts.Stalled;
        }
    }

    public void OnSteamResult(ulong workshopId, bool ok, string error)
    {
        if (ok || (Phase != GetModsPhase.Working && Phase != GetModsPhase.Stalled)) return;

        var failed = rows.Where(r => r.HasId && r.Item.WorkshopId == workshopId).ToList();
        if (failed.Count == 0) return;

        foreach (var row in failed)
        {
            row.State = GetModsRowState.Failed;
            row.Failure = error;
            row.Percent = null;
        }

        Fail(GetModsTexts.Failed(string.Join(", ", failed.Select(r => r.Item.Name))));
    }

    public void KeepWaiting(double now)
    {
        if (Phase != GetModsPhase.Stalled) return;
        progressClock = now;
        StopText = null;
        Phase = GetModsPhase.Working;
    }

    /// <summary>The window could not read the mod list again after the downloads, so Sync does not start.</summary>
    public void RefreshFailed()
    {
        if (Phase != GetModsPhase.Done || !SyncAfter) return;
        Fail(GetModsTexts.RefreshFailed);
    }

    private void Fail(string text)
    {
        Phase = GetModsPhase.Failed;
        StopText = text;
    }
}
