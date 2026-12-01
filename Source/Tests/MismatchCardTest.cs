using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class MismatchCardTest
{
    private static MismatchFacts Facts(bool build = false, bool update = false, int missing = 0,
        GetModsMode mode = GetModsMode.None, bool steam = true, bool list = false, bool holds = true,
        bool files = false, bool configs = false, int subscribe = 0) =>
        new(build, update, missing, mode, steam, list, holds, files, configs, subscribe);

    private static string[] Texts(MismatchFacts f) => MismatchCard.Steps(f).Select(s => s.Text).ToArray();

    [Test]
    public void ABuildDifference_WithUpdateNow_StartsWithTheUpdateStep()
    {
        var steps = MismatchCard.Steps(Facts(build: true, update: true));
        Assert.That(steps[0].Text, Is.EqualTo("Update the mod to the server's build."));
        Assert.That(steps[0].Button, Is.EqualTo(MismatchButton.Update));
        Assert.That(steps[0].Enabled, Is.True);
        Assert.That(steps.Last().Text, Is.EqualTo("Restart the game."));
        Assert.That(steps.Last().Button, Is.EqualTo(MismatchButton.None));
    }

    [Test]
    public void ABuildDifference_WithoutUpdateNow_HasTheStepButNoButton()
    {
        var steps = MismatchCard.Steps(Facts(build: true));
        Assert.That(steps[0].Text, Is.EqualTo("Update the mod to the server's build."));
        Assert.That(steps[0].Button, Is.EqualTo(MismatchButton.None));
    }

    [Test]
    public void TwoMissingMods_WithAVerifiedList_GetSyncRestart()
    {
        var steps = MismatchCard.Steps(Facts(missing: 2, mode: GetModsMode.DownloadThenSync, list: true));
        Assert.That(steps.Select(s => s.Text), Is.EqualTo(new[]
        {
            "Get 2 of the server's mods.", "Sync your mods with the server's list.", "Restart the game."
        }));
        Assert.That(steps.Select(s => s.Button),
            Is.EqualTo(new[] { MismatchButton.Get, MismatchButton.Sync, MismatchButton.None }));
        Assert.That(MismatchTexts.StepGet(1), Is.EqualTo("Get 1 of the server's mods."));
    }

    [Test]
    public void OnlyFilesDiffer_IsFixAndRestart()
    {
        var steps = MismatchCard.Steps(Facts(files: true));
        Assert.That(steps.Select(s => s.Text), Is.EqualTo(new[] { "Fix your files and restart.", "Restart the game." }));
        Assert.That(steps[0].Button, Is.EqualTo(MismatchButton.Fix));
        Assert.That(Texts(Facts(configs: true)), Is.EqualTo(Texts(Facts(files: true))));
    }

    [Test]
    public void OnlyTheOrderDiffers_IsSync() =>
        Assert.That(Texts(Facts(list: true)), Is.EqualTo(new[] { "Sync your mods with the server's list.", "Restart the game." }));

    [Test]
    public void NothingDiffers_HasNoStepsAndSaysSo()
    {
        Assert.That(MismatchCard.Steps(Facts()), Is.Empty);
        Assert.That(MismatchCard.NothingNeeded(Facts()), Is.True);
        Assert.That(MismatchTexts.NothingNeeded, Is.EqualTo("Nothing is needed. You can join."));
        Assert.That(MismatchCard.NothingNeeded(Facts(files: true)), Is.False);
        Assert.That(MismatchCard.NothingNeeded(Facts(build: true)), Is.False);
    }

    [Test]
    public void WithoutSteam_TheGetStepIsThereAndItsButtonIsOff()
    {
        var step = MismatchCard.Steps(Facts(missing: 3, mode: GetModsMode.DownloadOnly, steam: false))[0];
        Assert.That(step.Button, Is.EqualTo(MismatchButton.Get));
        Assert.That(step.Enabled, Is.False);
        Assert.That(step.DisabledReason, Is.EqualTo(GetModsOffer.DisabledReason(false, 3)));
    }

    [Test]
    public void AServerThatHoldsNoList_ShowsTheSyncStepOff_WithTheSyncOffText()
    {
        var steps = MismatchCard.Steps(Facts(list: true, holds: false));
        var sync = steps.Single(s => s.Button == MismatchButton.Sync);
        Assert.That(sync.Enabled, Is.False);
        Assert.That(sync.DisabledReason, Is.EqualTo(ModSyncGate.SyncOffText));
        Assert.That(MismatchCard.Steps(Facts(holds: false)).Any(s => s.Button == MismatchButton.Sync), Is.False);
    }

    [Test]
    public void TodaysSubscribe_IsNotAGetStep() =>
        Assert.That(MismatchCard.Steps(Facts(missing: 2, mode: GetModsMode.TodaysSubscribe))
            .Any(s => s.Button == MismatchButton.Get), Is.False);

    [Test]
    public void TodaysSubscribe_GetsASubscribeStep_WhenModsCanBeSubscribed()
    {
        var steps = MismatchCard.Steps(Facts(mode: GetModsMode.TodaysSubscribe, subscribe: 2));
        Assert.That(steps[0].Text, Is.EqualTo("Subscribe to 2 of the server's mods."));
        Assert.That(steps[0].Button, Is.EqualTo(MismatchButton.Subscribe));
        Assert.That(steps[0].Enabled, Is.True);
        Assert.That(MismatchCard.Steps(Facts(mode: GetModsMode.TodaysSubscribe, subscribe: 2, steam: false))[0].Enabled, Is.False);
        Assert.That(MismatchCard.Steps(Facts(mode: GetModsMode.TodaysSubscribe, subscribe: 0)), Is.Empty);
        Assert.That(MismatchCard.Steps(Facts(mode: GetModsMode.None, subscribe: 3)), Is.Empty);
    }

    // The enable rule is shared: the bottom row and the mod list tab call these functions, and so does the card.
    [Test]
    public void TheSharedRule_IsTheOldInlineRule_ForEveryInput()
    {
        foreach (var holds in new[] { true, false })
        {
            // before: disabled = !remote.serverHoldsList, tip = holds ? on text : SyncOffText
            Assert.That(MismatchCard.SyncDisabledReason(holds) != null, Is.EqualTo(!holds));
            Assert.That(MismatchCard.SyncDisabledReason(holds), Is.EqualTo(holds ? null : ModSyncGate.SyncOffText));
        }

        foreach (var steam in new[] { true, false })
            for (var n = 0; n < 4; n++)
            {
                // before: GetModsOffer.DisabledReason(SteamManager.Initialized, n)
                Assert.That(MismatchCard.GetDisabledReason(steam, n), Is.EqualTo(GetModsOffer.DisabledReason(steam, n)));
                // before (Subscribe): disabled = !Steam || nothing to subscribe
                Assert.That(MismatchCard.SubscribeEnabled(steam, n), Is.EqualTo(steam && n > 0));
            }
    }

    // Every button of the card against the shared rule and against the legacy twin, over every combination of the facts
    // and all four get modes.
    [Test]
    public void EveryButtonOfTheCard_HasTheEnabledStateOfItsTwin()
    {
        var modes = new[] { GetModsMode.None, GetModsMode.TodaysSubscribe, GetModsMode.DownloadOnly, GetModsMode.DownloadThenSync };
        for (var bits = 0; bits < 256; bits++)
        {
            bool B(int i) => (bits & (1 << i)) != 0;
            var f = Facts(build: B(0), update: B(1), missing: B(2) ? 2 : 0, mode: modes[(bits >> 3) & 3], steam: B(5), list: B(6),
                holds: B(7), files: B(0) && B(3), configs: B(1) && B(4), subscribe: B(2) ? 3 : 0);
            foreach (var step in MismatchCard.Steps(f))
            {
                bool? twin = step.Button switch
                {
                    MismatchButton.Update => true,
                    MismatchButton.Sync => f.ServerHoldsList,
                    MismatchButton.Fix => true,
                    MismatchButton.Get => f.SteamRunning && f.MissingWithId > 0,
                    MismatchButton.Subscribe => f.SteamRunning && f.SubscribeCount > 0,
                    _ => null
                };
                if (twin != null) Assert.That(step.Enabled, Is.EqualTo(twin), $"{step.Button} for {f}");
                Assert.That(step.Enabled || step.DisabledReason != null, Is.True, $"{step.Button} off without a reason");
            }
        }
    }
}
