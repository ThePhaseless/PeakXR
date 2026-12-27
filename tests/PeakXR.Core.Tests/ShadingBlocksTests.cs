namespace PeakXR.Core.Tests;

public class ShadingBlocksTests
{
    const int Size = 128;

    /// <summary>Seeded noise drawn in <paramref name="block"/> px blocks, moved by <paramref name="shift"/> px.</summary>
    static byte[] Noise(int block, int shift = 0)
    {
        var random = new Random(531);
        var noise = new byte[4 * Size * Size];
        random.NextBytes(noise);
        var image = new byte[noise.Length];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int from = (y + shift) / block * Size + (x + shift) / block;
            Array.Copy(noise, 4 * from, image, 4 * (y * Size + x), 4);
        }
        return image;
    }

    /// <summary>A 1-2-1 blur across and down, as a filter such as FXAA smears the blocks.</summary>
    static byte[] Blur(byte[] image) => Blur(Blur(image, 4), 4 * Size);

    static byte[] Blur(byte[] image, int step)
    {
        var blurred = (byte[])image.Clone();
        for (int i = step; i < image.Length - step; i++)
            blurred[i] = (byte)((image[i - step] + 2 * image[i] + image[i + step]) / 4);
        return blurred;
    }

    static float Contrast(byte[] image) =>
        ShadingBlocks.Contrast(image, Size, 8, 8, Size - 8, Size - 8);

    [Fact]
    public void PixelNoise_HasNoBlocks()
    {
        Assert.InRange(Contrast(Noise(1)), 0.85f, 1f);
        Assert.InRange(Contrast(Blur(Noise(1))), 0.85f, 1f);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public void Blocks_ReadLow(int block, int shift)
    {
        var image = Noise(block, shift);
        Assert.InRange(Contrast(image), 0f, 0.01f);
        Assert.InRange(Contrast(Blur(image)), 0f, 0.6f);
    }

    [Fact]
    public void FlatImage_ReadsOne() => Assert.Equal(1f, Contrast(new byte[4 * Size * Size]));

    [Fact]
    public void OnlyTheRectangleCounts()
    {
        var image = Noise(4);
        Array.Copy(Noise(1), image, image.Length / 2);
        Assert.InRange(ShadingBlocks.Contrast(image, Size, 0, 0, Size, Size / 2), 0.85f, 1f);
        Assert.Equal(0f, ShadingBlocks.Contrast(image, Size, 0, Size / 2, Size, Size));
    }
}
