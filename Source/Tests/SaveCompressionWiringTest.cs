using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// PlantGrowthByteTest covers the two conversions; this test reads the client's source and checks that SaveCompression
// uses them for a plant's growth byte and no longer takes the ceiling of the product itself. It does not run the
// client code; the rig's row 3 (compressedPlantsDeflate before and after a reload) does.
[TestFixture]
public class SaveCompressionWiringTest
{
    private const string Source = "Saving/SaveCompression.cs";

    private static MethodDeclarationSyntax SavePlant() => ClientSource.Method(Source, "SaveCompression", "SavePlant");
    private static MethodDeclarationSyntax LoadPlant() => ClientSource.Method(Source, "SaveCompression", "LoadPlant");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void SavePlant_WritesTheByteFromToByteOfTheGrowth()
    {
        var calls = ClientSource.Calls(SavePlant()).Select(Squash).ToList();
        Assert.That(calls, Does.Contain("PlantGrowthByte.ToByte"));
        var call = SavePlant().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "PlantGrowthByte.ToByte");
        Assert.That(Squash(call.ArgumentList.ToString()), Is.EqualTo("(thing.Growth)"));
        var declaration = call.Ancestors().OfType<VariableDeclaratorSyntax>().Single();
        var written = SavePlant().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(i => Squash(i.ToString())).ToList();
        Assert.That(written, Does.Contain($"writer.Write({declaration.Identifier.Text})"));
    }

    [Test]
    public void LoadPlant_ReadsTheGrowthWithToGrowthOfTheByte()
    {
        var call = LoadPlant().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "PlantGrowthByte.ToGrowth");
        Assert.That(Squash(call.ArgumentList.ToString()), Is.EqualTo("(growthByte)"));
        Assert.That(LoadPlant().ToString(), Does.Not.Contain("255"));
    }

    [Test]
    public void SavePlant_NoLongerTakesTheCeilingItself()
    {
        Assert.That(ClientSource.Calls(SavePlant()), Has.None.Contains("Ceiling"));
        Assert.That(SavePlant().ToString(), Does.Not.Contain("255"));
    }

    [Test]
    public void SaveCompression_HoldsNoCeilingAnywhere()
    {
        Assert.That(ClientSource.Root(Source).ToString(), Does.Not.Contain("Math.Ceiling"));
    }
}
