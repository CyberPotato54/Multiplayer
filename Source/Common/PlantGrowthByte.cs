namespace Multiplayer.Common;

/// <summary>
/// The byte that SaveCompression stores for a plant's growth. Growth is a float from 0 to 1; the byte is the nearest of
/// 256 steps. Reading divides by 255f, so a byte that was read back and written again has to come out as the same
/// byte, or every save and reload would move the growth of every immature plant by a step.
/// </summary>
public static class PlantGrowthByte
{
    /// <summary>
    /// The nearest step, with the product taken in double so that every JIT gives the same byte (a float times 255
    /// is exact in double). Growth that is NaN, zero or negative gives 0, growth above one gives 255, and a positive
    /// growth never gives 0. The decompile shows why: Plant.LifeStage is Sowing below 0.0001f and only the Growing
    /// stage grows, and finishing a sow sets Growth to 0.0001f, which is 0.0255 steps. A 0 byte would reload a
    /// freshly sown plant in the Sowing stage for good.
    /// </summary>
    public static byte ToByte(float growth)
    {
        if (!(growth > 0f)) return 0;
        double steps = System.Math.Round((double)growth * 255.0, System.MidpointRounding.AwayFromZero);
        if (steps < 1.0) return 1;
        if (steps > 255.0) return 255;
        return (byte)steps;
    }

    public static float ToGrowth(byte b) => b / 255f;
}
