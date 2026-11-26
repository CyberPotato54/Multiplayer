using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

// Design-sync 2c: the size of a new colony's map travels in the CreateFaction command. The Create Faction tab offers
// 200, 225 and 250 and preselects the world's own size when it is one of them; the command turns a size outside 150 to
// 300 into 250, so every PC generates the same map from the same command.
[TestFixture]
public class MapSizeTest
{
    private const string Creator = "Factions/FactionCreator.cs";
    private const string Sidebar = "Factions/FactionSidebar.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheTabOffersThreeSizesNoneAboveTodays250()
    {
        Assert.That(MapSizeRules.Offered, Is.EqualTo(new[] { 200, 225, 250 }));
        Assert.That(MapSizeRules.Default, Is.EqualTo(250));
    }

    [TestCase(200, 200)]
    [TestCase(225, 225)]
    [TestCase(250, 250)]
    [TestCase(275, 250)]
    [TestCase(300, 250)]
    [TestCase(120, 250)]
    [TestCase(0, 250)]
    public void TheTabPreselectsTheWorldsSizeWhenItIsOffered(int worldSize, int preselected)
    {
        Assert.That(MapSizeRules.Preselect(worldSize), Is.EqualTo(preselected));
    }

    [TestCase(150, 150)]
    [TestCase(200, 200)]
    [TestCase(300, 300)]
    [TestCase(149, 250)]
    [TestCase(301, 250)]
    [TestCase(0, 250)]
    [TestCase(-200, 250)]
    [TestCase(int.MaxValue, 250)]
    public void TheCommandKeepsASizeFrom150To300AndMakesAnyOther250(int sent, int generated)
    {
        Assert.That(MapSizeRules.InCommand(sent), Is.EqualTo(generated));
    }

    [Test]
    public void TheNoteSaysWhatTheSizeChanges()
    {
        Assert.That(CreationTexts.MapSizeNote, Is.EqualTo("A smaller map runs faster on every PC."));
        Assert.That(CreationTexts.MapSizeLabel, Is.EqualTo("Map size"));
        Assert.That(CreationTexts.MapSizeOption(225), Is.EqualTo("225 x 225"));
    }

    [Test]
    public void TheRigOffersTheTabsSizes()
    {
        Assert.That(Multiplayer.Harness.Shared.CreateFactionArgs.MapSizes, Is.EqualTo(MapSizeRules.Offered));
        Assert.That(Multiplayer.Harness.Shared.CreateFactionArgs.DefaultMapSize, Is.EqualTo(MapSizeRules.Default));
    }

    [Test]
    public void TheCommandCarriesTheSize()
    {
        var record = ClientSource.Root(Creator).DescendantNodes().OfType<RecordDeclarationSyntax>()
            .Single(r => r.Identifier.Text == "FactionCreationData");
        var field = record.Members.OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "mapSize"));

        Assert.That(field.Declaration.Type.ToString(), Is.EqualTo("int"));
        Assert.That(field.Modifiers.Any(m => m.Text == "public"), Is.True);
    }

    [Test]
    public void TheMapIsGeneratedAtTheCommandsSizeDecidedInsideTheCommand()
    {
        var generate = ClientSource.Method(Creator, "FactionCreator", "GenerateNewMap");
        var size = generate.ParameterList.Parameters.Single(p => p.Type!.ToString() == "int").Identifier.Text;
        var body = Squash(generate.Body!.ToString());

        Assert.That(body, Does.Contain($"varmapSize=MapSizeRules.InCommand({size});"));
        Assert.That(body, Does.Contain("newIntVec3(mapSize,1,mapSize)"));
        Assert.That(Squash(ClientSource.Root(Creator).ToString()), Does.Not.Contain("newIntVec3(250,1,250)"));

        var create = ClientSource.Method(Creator, "FactionCreator", "CreateFaction");
        var call = create.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "GenerateNewMap");
        Assert.That(call.ArgumentList.Arguments.Select(a => a.ToString()), Does.Contain("creationData.mapSize"));
    }

    [Test]
    public void TheSidebarSendsThePickedSize()
    {
        var doCreate = ClientSource.Method(Sidebar, "FactionSidebar", "DoCreateFaction");
        Assert.That(Squash(doCreate.Body!.ToString()), Does.Contain("factionCreationDto.mapSize=MapSizeForCommand();"));

        var forCommand = Squash(ClientSource.Method(Sidebar, "FactionSidebar", "MapSizeForCommand").ToString());
        Assert.That(forCommand, Does.Contain("MapSizeRules.Preselect(Find.World.info.initialMapSize.x)"));
    }
}
