using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class CleanJoinChoiceTest
{
    [TestCase(MergedChoice.DownloadAndFreeze, true, true)]
    [TestCase(MergedChoice.FreezeOnly, false, true)]
    [TestCase(MergedChoice.NotNow, false, false)]
    public void OutcomeOf_GivesWhatEachButtonDoes(MergedChoice choice, bool download, bool freeze) =>
        Assert.That(CleanJoinChoice.OutcomeOf(choice), Is.EqualTo(new MergedOutcome(download, freeze)));
}
