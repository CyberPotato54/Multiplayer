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
}
