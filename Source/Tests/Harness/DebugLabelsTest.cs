using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class DebugLabelsTest
{
    [TestCase("Spawn Pawn...", true)]
    [TestCase("Spawn pawn...", true)]
    [TestCase("Spawn pawn (lifestage)...", false)]
    [TestCase("Spawn Pawn Lifestage...", false)]
    [TestCase("Spawn thing...", false)]
    [TestCase("T: Destroy", false)]
    [TestCase(null, false)]
    public void IsSpawnPawn_MatchesTheGamesLabel(string? label, bool expected) =>
        DebugLabels.IsSpawnPawn(label).Should().Be(expected);

    [TestCase("Generate Map", "generatemap", true)]
    [TestCase("Generate Map With Caves", "generatemap", false)]
    [TestCase("Destroy Map", "destroymap", true)]
    [TestCase("Destroy map...", "destroymap", false)]
    [TestCase(null, "generatemap", false)]
    // A229: AddGameCondition returns its children, so 1.6 labels it "Add Game Condition...".
    [TestCase("Add Game Condition...", DebugLabels.AddGameCondition, true)]
    [TestCase("Remove Game Condition...", DebugLabels.AddGameCondition, false)]
    [TestCase("Add Game Condition", DebugLabels.AddGameCondition, false)]
    public void IsAction_MatchesTheWholeLabel(string? label, string normalized, bool expected) =>
        DebugLabels.IsAction(label, normalized).Should().Be(expected);

    [TestCase("Map-16-PlayerHome", 16, true)]
    [TestCase("Map-16", 16, true)]
    [TestCase("Map-16 (x)", 16, true)]
    [TestCase("Map-16(x)", 16, true)]
    [TestCase("Map-16-PlayerHome", 1, false)]
    [TestCase("Map-1-PlayerHome", 16, false)]
    [TestCase("Map-160", 16, false)]
    [TestCase(null, 16, false)]
    public void IsMapOption_AcceptsTheHomeSuffixAndNotAnotherId(string? label, int id, bool expected) =>
        DebugLabels.IsMapOption(label, id).Should().Be(expected);

    // A234 L7: a devaction child token has no spaces (plan tokens split on whitespace), and "Generate quest"'s points
    // children carry a " [not now]" suffix in the label field itself, so a child matches after both drop spaces and
    // case and the label drops one trailing bracket group.
    [TestCase("500 points [not now]", "500points", true)]
    [TestCase("500 points", "500Points", true)]
    [TestCase("SeasonalFlooding", "seasonalflooding", true)]
    [TestCase("1 day", "1day", true)]
    [TestCase("15 days", "1day", false)]
    [TestCase("HumanlikePreTeenager", "HumanlikeTeenager", false)]
    [TestCase(null, "x", false)]
    public void ChildMatch_IsExactAfterSpacesAndCase_AndDropsABracketSuffix(string? label, string token, bool match) =>
        DebugLabels.ChildMatches(label, token).Should().Be(match);

    [TestCase("Generate quest...", "generatequest", true)]
    [TestCase("Generate quest", "generatequest...", true)]
    [TestCase("Do incident", "doincident", true)]
    [TestCase("Do incident x10", "doincident", false)]
    [TestCase("Set Anomaly level...", "setanomalylevel...", true)]
    // 1.6 puts "T: " before the label of every tool (DebugTabMenu_Actions.GenerateCacheForMethod), so the pawn tools
    // read "T: Kidnap colonist" and "T: Toggle Movement".
    [TestCase("T: Kidnap colonist", "kidnapcolonist", true)]
    [TestCase("T: Toggle Movement", "togglemovement", true)]
    [TestCase("T: Destroy", "t:destroy", true)]
    [TestCase("T: Kidnap colonist", "kidnap", false)]
    [TestCase(null, "doincident", false)]
    public void IsActionLoose_ToleratesTheEllipsisAndTheToolPrefixOnly(string? label, string normalized, bool match) =>
        DebugLabels.IsActionLoose(label, normalized).Should().Be(match);

    [TestCase("500 points [not now]", "500points")]
    [TestCase("Kidnap colonist [NO]", "kidnapcolonist")]
    [TestCase("a [b] c", "a[b]c")]
    [TestCase("Spawn pawn...", "spawnpawn...")]
    public void Normalize_DropsSpacesCaseAndOneTrailingBracketGroup(string label, string normalized) =>
        DebugLabels.Normalize(label).Should().Be(normalized);
}
