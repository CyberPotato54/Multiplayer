using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class GetModsFlowTest
{
    private const uint Installed = 4, NeedsUpdate = 8, Downloading = 16, Pending = 32;

    private class FakeSteam : IWorkshopPort
    {
        public bool SteamRunning { get; set; } = true;
        public List<string> Calls = new();
        public Dictionary<ulong, uint> States = new();
        public Dictionary<ulong, int?> Percents = new();

        public void Subscribe(ulong workshopId) => Calls.Add("S" + workshopId);
        public void Download(ulong workshopId) => Calls.Add("D" + workshopId);
        public uint ItemState(ulong workshopId) => States.TryGetValue(workshopId, out var s) ? s : 0;
        public int? Percent(ulong workshopId) => Percents.TryGetValue(workshopId, out var p) ? p : null;
    }

    private static GetModsItem A => new("a.id", "a", 1);
    private static GetModsItem B => new("b.id", "b", 2);
    private static GetModsItem C => new("c.id", "c", 0);

    private static (GetModsFlow flow, FakeSteam steam) Make(bool syncAfter, params GetModsItem[] items)
    {
        var steam = new FakeSteam();
        return (new GetModsFlow(items, syncAfter, steam), steam);
    }

    [Test]
    public void Start_SubscribesAndDownloadsEachItemWithAnId_AndMarksTheRestAskOwner()
    {
        var (flow, steam) = Make(true, A, B, C);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Ready));
        flow.Start(0);
        Assert.That(steam.Calls, Is.EqualTo(new[] { "S1", "S2", "D1", "D2" }));
        Assert.That(flow.Rows.Select(r => r.State), Is.EqualTo(new[]
            { GetModsRowState.Subscribed, GetModsRowState.Subscribed, GetModsRowState.AskOwner }));
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
    }

    [Test]
    public void SteamNotRunningAtStart_FailsWithoutSubscribing()
    {
        var (flow, steam) = Make(true, A, B);
        steam.SteamRunning = false;
        flow.Start(0);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.NoSteam));
        Assert.That(steam.Calls, Is.Empty);
    }

    [Test]
    public void EveryItemIdle_GivesDone_AndKeepsSyncAfter()
    {
        var (flow, steam) = Make(true, A, B, C);
        flow.Start(0);
        steam.States[1] = Installed;
        steam.States[2] = Installed;
        flow.Update(1);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
        Assert.That(flow.SyncAfter, Is.True);
        Assert.That(flow.Rows.Select(r => r.State), Is.EqualTo(new[]
            { GetModsRowState.Installed, GetModsRowState.Installed, GetModsRowState.AskOwner }));
    }

    [Test]
    public void Downloading_ShowsThePercent()
    {
        var (flow, steam) = Make(true, A, B);
        flow.Start(0);
        steam.States[1] = Downloading;
        steam.Percents[1] = 40;
        steam.States[2] = Installed;
        flow.Update(1);
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.Downloading));
        Assert.That(flow.Rows[0].Percent, Is.EqualTo(40));
        Assert.That(flow.Rows[1].State, Is.EqualTo(GetModsRowState.Installed));
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
    }

    [Test]
    public void NoProgressFor300Seconds_Stalls_AndKeepWaitingResumes()
    {
        var (flow, steam) = Make(true, A);
        flow.Start(0);
        steam.States[1] = Downloading;
        steam.Percents[1] = 10;
        flow.Update(0);
        flow.Update(299);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
        flow.Update(300);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Stalled));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.Stalled));

        flow.KeepWaiting(300);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
        Assert.That(flow.StopText, Is.Null);

        steam.Percents[1] = 20;
        flow.Update(500);
        flow.Update(799);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
        flow.Update(800);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Stalled));
    }

    [Test]
    public void AFailedDownload_StopsTheFlow_AndNamesTheMod()
    {
        var (flow, steam) = Make(true, A, B);
        flow.Start(0);
        flow.OnSteamResult(1, true, "");
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));

        flow.OnSteamResult(2, false, "k_EResultFileNotFound");
        Assert.That(flow.Rows[1].State, Is.EqualTo(GetModsRowState.Failed));
        Assert.That(flow.Rows[1].Failure, Is.EqualTo("k_EResultFileNotFound"));
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.Failed("b")));

        steam.States[1] = Installed;
        steam.States[2] = Installed;
        flow.Update(5);
        flow.OnSteamResult(1, true, "");
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.Subscribed));
        Assert.That(flow.Rows[1].State, Is.EqualTo(GetModsRowState.Failed));
    }

    // Lead ruling for Task 10: a friend who walks away during a stall comes back to Done when Steam finished. Progress
    // alone keeps the stall; only Keep waiting or every item idle leaves it.
    [Test]
    public void AStalledFlow_EndsDone_WhenEveryItemTurnsIdle()
    {
        var (flow, steam) = Make(true, A, B, C);
        flow.Start(0);
        steam.States[1] = Downloading;
        steam.States[2] = Downloading;
        steam.Percents[1] = 10;
        flow.Update(0);
        flow.Update(300);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Stalled));

        steam.States[1] = Installed;
        steam.Percents[2] = 50;
        flow.Update(310);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Stalled));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.Stalled));
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.Installed));
        Assert.That(flow.Rows[1].Percent, Is.EqualTo(50));

        steam.States[2] = Installed;
        flow.Update(320);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
        Assert.That(flow.StopText, Is.Null);
        Assert.That(flow.Rows.Select(r => r.State), Is.EqualTo(new[]
            { GetModsRowState.Installed, GetModsRowState.Installed, GetModsRowState.AskOwner }));
    }

    [Test]
    public void AFailedDownload_DuringAStall_Fails()
    {
        var (flow, steam) = Make(true, A, B);
        flow.Start(0);
        steam.States[1] = Downloading;
        steam.States[2] = Downloading;
        flow.Update(0);
        flow.Update(300);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Stalled));

        flow.OnSteamResult(2, false, "k_EResultTimeout");
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.Failed("b")));
        Assert.That(flow.Rows[1].State, Is.EqualTo(GetModsRowState.Failed));
        Assert.That(flow.Rows[1].Failure, Is.EqualTo("k_EResultTimeout"));
    }

    // The window refreshes the mod list at Done before it opens Sync. A refresh that throws stops the flow with a text.
    [Test]
    public void RefreshFailed_TurnsASyncDoneIntoFailed_AndNothingElse()
    {
        var (flow, steam) = Make(true, A);
        flow.Start(0);
        flow.RefreshFailed();
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working), "only a finished flow can fail its refresh");

        steam.States[1] = Installed;
        flow.Update(1);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
        flow.RefreshFailed();
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
        Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.RefreshFailed));

        var (planned, plannedSteam) = Make(false, A);
        planned.Start(0);
        plannedSteam.States[1] = Installed;
        planned.Update(1);
        planned.RefreshFailed();
        Assert.That(planned.Phase, Is.EqualTo(GetModsPhase.Done), "a planned flow never refreshes for Sync");
    }

    [Test]
    public void SteamStopping_Fails()
    {
        foreach (var stall in new[] { false, true })
        {
            var (flow, steam) = Make(true, A);
            flow.Start(0);
            if (stall) { flow.Update(0); flow.Update(300); }
            Assert.That(flow.Phase, Is.EqualTo(stall ? GetModsPhase.Stalled : GetModsPhase.Working));
            steam.SteamRunning = false;
            flow.Update(301);
            Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Failed));
            Assert.That(flow.StopText, Is.EqualTo(GetModsTexts.SteamStopped));
        }
    }

    [Test]
    public void AnItemAlreadyBusyOrInstalled_IsWaitedFor_NotFailed()
    {
        var (flow, steam) = Make(true, A, B);
        steam.States[1] = Installed;
        steam.States[2] = Pending;
        flow.Start(0);
        Assert.That(steam.Calls, Is.EqualTo(new[] { "S1", "S2", "D1", "D2" }));
        flow.Update(1);
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.Installed));
        Assert.That(flow.Rows[1].State, Is.EqualTo(GetModsRowState.Downloading));
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
        steam.States[2] = Installed;
        flow.Update(2);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
    }

    [Test]
    public void AnInstalledItemThatNeedsAnUpdate_IsNotIdle()
    {
        var (flow, steam) = Make(true, A);
        steam.States[1] = Installed | NeedsUpdate;
        flow.Start(0);
        flow.Update(1);
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.Downloading));
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Working));
    }

    [Test]
    public void APlannedFlow_EndsDone_WithoutSync()
    {
        var (flow, steam) = Make(false, A);
        flow.Start(0);
        steam.States[1] = Installed;
        flow.Update(1);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
        Assert.That(flow.SyncAfter, Is.False);
    }

    [Test]
    public void NoItemWithAnId_IsDoneAtStart()
    {
        var (flow, steam) = Make(true, C);
        flow.Start(0);
        Assert.That(flow.Phase, Is.EqualTo(GetModsPhase.Done));
        Assert.That(flow.Rows[0].State, Is.EqualTo(GetModsRowState.AskOwner));
        Assert.That(steam.Calls, Is.Empty);
    }
}
