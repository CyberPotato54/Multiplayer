using Multiplayer.Common;

namespace Tests;

// SaveCompression stores a plant's growth as one byte and reads it back as b / 255f. The old writer took the ceiling of
// growth * 255. b / 255f is a little above b / 255 for b in 1..254, so where the product is evaluated above float
// precision (Mono may do so) the ceiling gave b + 1 and each save and reload grew every immature plant by a step.
[TestFixture]
public class PlantGrowthByteTest
{
    // The old writer with the product in double, the way Mono may evaluate it.
    private static byte OldFormulaWide(float growth) => (byte)Math.Ceiling((double)growth * 255);

    // The old writer with the product forced to float32, the way a strict JIT evaluates it.
    private static byte OldFormulaStrict(float growth)
    {
        float product = growth * 255f;
        return (byte)Math.Ceiling(product);
    }

    [Test]
    public void EveryByteRoundTrips()
    {
        for (int b = 0; b <= 255; b++)
            Assert.That(PlantGrowthByte.ToByte(PlantGrowthByte.ToGrowth((byte)b)), Is.EqualTo((byte)b), $"byte {b}");
    }

    // A float times 255 is exact in double (24 + 8 bits), so ToByte cannot depend on the JIT. These floats sit just
    // below a midpoint between two steps: the exact product is a hair under n + 0.5, but the float32 product rounds up
    // onto n + 0.5, and a product kept in float (or evaluated in float32) would round that midpoint up by one.
    [TestCase(0x3F010101, 128)]
    [TestCase(0x3F212121, 160)]
    [TestCase(0x3F494949, 200)]
    [TestCase(0x3F7F7F7F, 254)]
    public void ProductJustBelowAMidpointIsNotRoundedUpByAFloatProduct(int bits, int expected)
    {
        var growth = BitConverter.Int32BitsToSingle(bits);
        Assert.That(PlantGrowthByte.ToByte(growth), Is.EqualTo((byte)expected));
    }

    [Test]
    public void OldFormulaWithDoubleProductMovesEveryByteFrom1To254UpByOne()
    {
        for (int b = 1; b <= 254; b++)
            Assert.That(OldFormulaWide(PlantGrowthByte.ToGrowth((byte)b)), Is.EqualTo((byte)(b + 1)), $"byte {b}");
        Assert.That(OldFormulaWide(PlantGrowthByte.ToGrowth(0)), Is.EqualTo((byte)0));
        Assert.That(OldFormulaWide(PlantGrowthByte.ToGrowth(255)), Is.EqualTo((byte)255));
    }

    [Test]
    public void OldFormulaInStrictFloatRoundTripsSoItsResultDependsOnTheJit()
    {
        for (int b = 0; b <= 255; b++)
            Assert.That(OldFormulaStrict(PlantGrowthByte.ToGrowth((byte)b)), Is.EqualTo((byte)b), $"byte {b}");
    }

    [Test]
    public void EveryByteRoundTripsAfterManyCycles()
    {
        for (int b = 0; b <= 255; b++)
        {
            var current = (byte)b;
            for (int i = 0; i < 10; i++)
                current = PlantGrowthByte.ToByte(PlantGrowthByte.ToGrowth(current));
            Assert.That(current, Is.EqualTo((byte)b), $"byte {b}");
        }
    }

    [Test]
    public void ValuesBetweenStepsRoundToNearest()
    {
        for (int b = 0; b < 255; b++)
        {
            double low = b / 255.0, high = (b + 1) / 255.0, step = high - low;
            if (b > 0)
                Assert.That(PlantGrowthByte.ToByte((float)(low + step * 0.4)), Is.EqualTo((byte)b),
                    $"just below the middle after {b}");
            Assert.That(PlantGrowthByte.ToByte((float)(low + step * 0.6)), Is.EqualTo((byte)(b + 1)),
                $"just above the middle after {b}");
        }
    }

    [Test]
    public void TinyPositiveGrowthIsAtLeastOneAndZeroIsZero()
    {
        Assert.That(PlantGrowthByte.ToByte(0f), Is.EqualTo((byte)0));
        Assert.That(PlantGrowthByte.ToByte(0.0001f), Is.EqualTo((byte)1));
        Assert.That(PlantGrowthByte.ToByte(float.Epsilon), Is.EqualTo((byte)1));
        Assert.That(PlantGrowthByte.ToByte(0.001f), Is.EqualTo((byte)1));
    }

    [Test]
    public void OutOfRangeAndNaNGrowthMapToAStatedByte()
    {
        Assert.That(PlantGrowthByte.ToByte(float.NaN), Is.EqualTo((byte)0), "NaN");
        Assert.That(PlantGrowthByte.ToByte(-0.5f), Is.EqualTo((byte)0), "negative");
        Assert.That(PlantGrowthByte.ToByte(float.NegativeInfinity), Is.EqualTo((byte)0), "negative infinity");
        Assert.That(PlantGrowthByte.ToByte(1f), Is.EqualTo((byte)255));
        Assert.That(PlantGrowthByte.ToByte(1.5f), Is.EqualTo((byte)255), "above one");
        Assert.That(PlantGrowthByte.ToByte(float.PositiveInfinity), Is.EqualTo((byte)255), "positive infinity");
    }

    [Test]
    public void ToGrowthIsTheByteOver255AsBefore()
    {
        for (int b = 0; b <= 255; b++)
            Assert.That(PlantGrowthByte.ToGrowth((byte)b), Is.EqualTo(b / 255f), $"byte {b}");
    }
}
