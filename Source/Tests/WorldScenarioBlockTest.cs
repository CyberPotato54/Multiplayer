using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// ODY-10, M3 (v0.1.3 DLC final fixes): a colony creation that names no scenario uses the world's own scenario
/// (Current.Game.Scenario). It is refused, with the text of the named case, when that scenario carries the Gravship
/// arrival method or the pursuing mechanoids part, which the block's reason covers (the colony would get a ship it cannot
/// launch); otherwise it is allowed. The probe reads the saved scenario, so every client reads the same parts. It is
/// compiled from the client file next to stand-ins.
/// </summary>
[TestFixture]
public class WorldScenarioBlockTest
{
    private const string File = "Factions/WorldScenarioBlock.cs";

    private const string Stubs = """
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public enum PlayerPawnsArriveMethod { Standing, DropPods, Gravship }
        public class ScenPart { }
        public class ScenPart_Other : ScenPart { }
        public class ScenPart_PursuingMechanoids : ScenPart { }
        public class ScenPart_PlayerPawnsArriveMethod : ScenPart
        {
            private PlayerPawnsArriveMethod method;
            public ScenPart_PlayerPawnsArriveMethod(PlayerPawnsArriveMethod method) { this.method = method; }
        }
        public class Scenario
        {
            public List<ScenPart> parts = new List<ScenPart>();
            public IEnumerable<ScenPart> AllParts { get { return parts; } }
        }
        public static class Driver
        {
            public static Scenario Of(string kinds)
            {
                var scenario = new Scenario();
                foreach (var kind in kinds.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    scenario.parts.Add(kind == "pursuit" ? new ScenPart_PursuingMechanoids()
                        : kind == "gravship" ? new ScenPart_PlayerPawnsArriveMethod(PlayerPawnsArriveMethod.Gravship)
                        : kind == "droppods" ? new ScenPart_PlayerPawnsArriveMethod(PlayerPawnsArriveMethod.DropPods)
                        : kind == "standing" ? new ScenPart_PlayerPawnsArriveMethod(PlayerPawnsArriveMethod.Standing)
                        : (ScenPart)new ScenPart_Other());
                return scenario;
            }
        }
        """;

    private static bool Blocked(AnomalyStubCode code, string kinds) =>
        (bool)code.Call("WorldScenarioBlock", "IsBlocked", code.Call("Driver", "Of", kinds))!;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, File, "WorldScenarioBlock");

    [TestCase("gravship")]
    [TestCase("pursuit")]
    [TestCase("other,gravship,droppods")]
    [TestCase("standing,pursuit")]
    public void AScenarioWithTheGravshipArrival_OrThePursuit_IsBlocked(string kinds) =>
        Assert.That(Blocked(Code(), kinds), Is.True);

    [TestCase("")]
    [TestCase("other")]
    [TestCase("droppods")]
    [TestCase("standing,other")]
    public void AnyOtherScenario_IsNotBlocked(string kinds) =>
        Assert.That(Blocked(Code(), kinds), Is.False);

    [Test]
    public void NoScenario_IsNotBlocked() =>
        Assert.That((bool)Code().Call("WorldScenarioBlock", "IsBlocked", new object?[] { null })!, Is.False);

    [Test]
    public void TheProbe_ReadsOnlyTheScenarioItIsGiven()
    {
        var text = string.Concat(ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "WorldScenarioBlock").ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(text, Does.Not.Contain("Find.").And.Not.Contain("Faction.OfPlayer").And.Not.Contain("InInterface"));
    }
}
