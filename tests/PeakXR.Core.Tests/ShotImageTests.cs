namespace PeakXR.Core.Tests;

public class ShotImageTests
{
    [Theory]
    [InlineData(1536, 1720, 2)]
    [InlineData(1280, 720, 1)]
    [InlineData(1281, 100, 2)]
    [InlineData(3840, 2160, 3)]
    public void Factor_IsTheSmallestThatFitsTheLongSide(int w, int h, int factor)
    {
        Assert.Equal(factor, ShotImage.Factor(w, h, 1280));
    }

    [Fact]
    public void Downscale_AveragesEachBox()
    {
        // 4x2 RGBA, factor 2: two output pixels, each the mean of a 2x2 box.
        var px = new byte[4 * 2 * 4];
        void Set(int x, int y, byte v)
        {
            for (int c = 0; c < 4; c++)
                px[(y * 4 + x) * 4 + c] = v;
        }
        Set(0, 0, 0);
        Set(1, 0, 100);
        Set(0, 1, 200);
        Set(1, 1, 100);
        Set(2, 0, 10);
        Set(3, 0, 10);
        Set(2, 1, 30);
        Set(3, 1, 30);

        var o = ShotImage.Downscale(px, 4, 2, 2, out int w, out int h);

        Assert.Equal(2, w);
        Assert.Equal(1, h);
        Assert.Equal(new byte[] { 100, 100, 100, 100, 20, 20, 20, 20 }, o);
    }

    [Fact]
    public void Downscale_ByOne_ReturnsTheInput()
    {
        var px = new byte[] { 1, 2, 3, 4 };
        Assert.Same(px, ShotImage.Downscale(px, 1, 1, 1, out _, out _));
    }

    [Fact]
    public void FlipRows_SwapsTopAndBottom()
    {
        var px = new byte[] { 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3 };
        ShotImage.FlipRows(px, 1, 3);
        Assert.Equal(new byte[] { 3, 3, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1 }, px);
    }
}
