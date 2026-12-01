using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class GetModsTextsTest
{
    [TestCase("k_EResultFileNotFound", GetModsTexts.ResultGone)]
    [TestCase("k_EResultItemDeleted", GetModsTexts.ResultGone)]
    [TestCase("k_EResultAccessDenied", GetModsTexts.ResultPrivate)]
    [TestCase("k_EResultInsufficientPrivilege", GetModsTexts.ResultPrivate)]
    [TestCase("k_EResultNoConnection", GetModsTexts.ResultOffline)]
    [TestCase("k_EResultTimeout", GetModsTexts.ResultOffline)]
    [TestCase("k_EResultServiceUnavailable", GetModsTexts.ResultOffline)]
    [TestCase("k_EResultNotLoggedOn", GetModsTexts.ResultOffline)]
    [TestCase("k_EResultDiskFull", GetModsTexts.ResultDiskFull)]
    [TestCase("k_EResultBusy", GetModsTexts.ResultBusy)]
    [TestCase("k_EResultLimitExceeded", GetModsTexts.ResultBusy)]
    [TestCase("k_EResultRateLimitExceeded", GetModsTexts.ResultBusy)]
    public void ACommonSteamResult_GetsAPlainReason(string result, string expected) =>
        Assert.That(GetModsTexts.SteamResult(result), Is.EqualTo(expected));

    [TestCase("k_EResultRegionLocked")]
    [TestCase("k_EResultFail")]
    [TestCase("12345")]
    [TestCase("")]
    public void AnyOtherResult_KeepsItsName(string result) =>
        Assert.That(GetModsTexts.SteamResult(result), Is.EqualTo(result));

    [Test]
    public void ANullResult_GivesAnEmptyReason() =>
        Assert.That(GetModsTexts.SteamResult(null), Is.EqualTo(""));

    [Test]
    public void TheReasons_FitAfterFailed() =>
        Assert.That(GetModsTexts.RowFailed(GetModsTexts.SteamResult("k_EResultDiskFull")),
            Is.EqualTo("failed: " + GetModsTexts.ResultDiskFull));

    [Test]
    public void MergedOffer_NamesTheCount_AndEveryButton() =>
        Assert.That(GetModsTexts.MergedOffer(3), Does.Contain("3 of them are not installed")
            .And.Contain("Download and freeze does both")
            .And.Contain("Freeze only skips the download")
            .And.Contain("Not now joins as it is"));

    [Test]
    public void TheMergedTexts_HaveNoEmDash() =>
        Assert.That(new[]
        {
            GetModsTexts.MergedTitle, GetModsTexts.MergedOffer(3), GetModsTexts.MergedDownloadAndFreeze,
            GetModsTexts.MergedFreezeOnly, GetModsTexts.MergedNotNow
        }, Has.None.Contain("—"));

    [Test]
    public void TheMergedButtons_AreThreeDifferentWords() =>
        Assert.That(new[]
        {
            GetModsTexts.MergedDownloadAndFreeze, GetModsTexts.MergedFreezeOnly, GetModsTexts.MergedNotNow
        }, Is.Unique);
}
