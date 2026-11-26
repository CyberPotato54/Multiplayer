using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class HandlerNamesTest
{
    public class Inner;

    private static IEnumerable<TestCaseData> TypeCases()
    {
        yield return new TestCaseData(typeof(int), "System.Int32");
        yield return new TestCaseData(typeof(List<int>), "System.Collections.Generic.List<System.Int32>");
        yield return new TestCaseData(typeof(Dictionary<string, List<int>>),
            "System.Collections.Generic.Dictionary<System.String,System.Collections.Generic.List<System.Int32>>");
        yield return new TestCaseData(typeof(Inner), "Tests.HandlerNamesTest/Inner");
        yield return new TestCaseData(typeof(Dictionary<string, int>.Enumerator),
            "System.Collections.Generic.Dictionary<System.String,System.Int32>/Enumerator");
        yield return new TestCaseData(typeof(Dictionary<,>.Enumerator),
            "System.Collections.Generic.Dictionary<TKey,TValue>/Enumerator");
        yield return new TestCaseData(typeof(int[]), "System.Int32[]");
        yield return new TestCaseData(typeof(int).MakeByRefType(), "System.Int32&");
        yield return new TestCaseData(null, "");
    }

    [TestCaseSource(nameof(TypeCases))]
    public void TypeName_PlainGenericNestedArrayByRef(Type? type, string expected)
    {
        Assert.That(HandlerNames.TypeName(type), Is.EqualTo(expected));
    }

    [Test]
    public void TypeName_NeverNamesAnAssembly()
    {
        foreach (var type in new[] { typeof(List<int>), typeof(Dictionary<string, int[]>) })
        {
            var name = HandlerNames.TypeName(type);
            Assert.That(name, Does.Not.Contain("Version="));
            Assert.That(name, Does.Not.Contain("Culture="));
            Assert.That(name, Does.Not.Contain(", "));
        }
    }

    [Test]
    public void Entry_HoldsThePartsTheHashReads()
    {
        var entry = HandlerNames.Entry(3, "SyncMethod", typeof(string), "Concat", [typeof(string), typeof(string)]);

        Assert.That(entry.Position, Is.EqualTo(3));
        Assert.That(entry.Kind, Is.EqualTo("SyncMethod"));
        Assert.That(entry.DeclaringType, Is.EqualTo("System.String"));
        Assert.That(entry.Member, Is.EqualTo("Concat"));
        Assert.That(entry.ArgumentTypes, Is.EqualTo(new[] { "System.String", "System.String" }));
        Assert.That(HandlerListHash.Compute([entry], []), Is.EqualTo(HandlerListHash.Compute(
            [new HandlerEntry(3, "SyncMethod", "System.String", "Concat", ["System.String", "System.String"])], [])));
    }

    [Test]
    public void SyncSimple_KeepsFieldOrder()
    {
        var simple = HandlerNames.SyncSimple(typeof(Inner), ["b", "a"]);

        Assert.That(simple.TypeName, Is.EqualTo("Tests.HandlerNamesTest/Inner"));
        Assert.That(simple.FieldNames, Is.EqualTo(new[] { "b", "a" }));
    }
}
