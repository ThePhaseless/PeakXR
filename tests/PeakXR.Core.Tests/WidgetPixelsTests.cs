namespace PeakXR.Core.Tests;

public class WidgetPixelsTests
{
    const int W = 20;
    const int H = 10;
    static readonly PixelBox All = new(0, 0, W, H);

    static byte[] Image(byte value)
    {
        var data = new byte[W * H * 4];
        Array.Fill(data, value);
        return data;
    }

    /// <summary>Paints <paramref name="pixels"/> pixels of <paramref name="box"/>, row by row.</summary>
    static byte[] Paint(byte[] image, PixelBox box, int pixels, byte value)
    {
        for (int i = 0; i < pixels; i++)
        {
            int at = ((box.Y + i / box.Width) * W + box.X + i % box.Width) * 4;
            image[at] = image[at + 1] = image[at + 2] = value;
        }
        return image;
    }

    static bool Drawn(byte[] on, byte[] off, byte[] again, PixelBox box) =>
        WidgetPixels.Drawn(on, off, again, W, box, out _, out _);

    [Fact]
    public void AWidgetThatGoesAndComesBackIsDrawn()
    {
        var on = Paint(Image(100), All, 20, 250);
        Assert.True(
            WidgetPixels.Drawn(on, Image(100), on, W, All, out float signal, out float noise)
        );
        Assert.Equal(0.1f, signal);
        Assert.Equal(0f, noise);
    }

    [Fact]
    public void HidingWhatWasNeverDrawnChangesNothing() =>
        Assert.False(Drawn(Image(100), Image(100), Image(100), All));

    [Fact]
    public void ASceneThatMovesOnItsOwnIsNotTheWidget()
    {
        // Something drifts off during the hide and stays off: the two frames with the widget on differ as much.
        var on = Paint(Image(100), All, 40, 250);
        Assert.False(Drawn(on, Image(100), Image(100), All));
        // It flickers every frame: as noisy as it is loud.
        Assert.False(
            Drawn(on, Image(100), Paint(Paint(Image(100), All, 40, 250), All, 38, 180), All)
        );
    }

    [Fact]
    public void OnlyTheWidgetsOwnBoxCounts()
    {
        var box = new PixelBox(4, 2, 5, 4);
        var on = Paint(Image(100), new PixelBox(10, 7, 10, 3), 30, 250);
        Assert.False(Drawn(on, Image(100), on, box));
        on = Paint(Image(100), box, 5, 250);
        Assert.True(WidgetPixels.Drawn(on, Image(100), on, W, box, out float signal, out _));
        Assert.Equal(0.25f, signal);
    }

    [Fact]
    public void UnreadOrMismatchedImagesProveNothing()
    {
        var on = Paint(Image(100), All, 40, 250);
        Assert.False(Drawn(null, Image(100), on, All));
        Assert.False(Drawn(on, new byte[4], on, All));
        Assert.False(Drawn(on, Image(100), on, new PixelBox(0, 0, 0, 0)));
    }

    [Fact]
    public void ADarkEdgeDarkensWhatItCovers()
    {
        // 40 pixels covered: all darker, all lighter, and a quarter of them lighter.
        var bright = Image(230);
        var dark = Paint(Image(230), All, 40, 70);
        Assert.Equal(1f, WidgetPixels.DarkerShare(dark, bright, dark, W, All));
        Assert.Equal(0f, WidgetPixels.DarkerShare(bright, dark, bright, W, All));
        var mixed = Paint(Paint(Image(100), All, 40, 20), All, 10, 250);
        Assert.Equal(0.75f, WidgetPixels.DarkerShare(mixed, Image(100), mixed, W, All));
        Assert.Equal(0f, WidgetPixels.DarkerShare(bright, bright, bright, W, All));
    }

    [Fact]
    public void OnlyTheEdgesOwnBoxCountsAsDarker()
    {
        var box = new PixelBox(4, 2, 5, 4);
        var on = Paint(Paint(Image(100), new PixelBox(10, 7, 10, 3), 30, 250), box, 5, 20);
        Assert.Equal(1f, WidgetPixels.DarkerShare(on, Image(100), on, W, box));
    }

    static readonly Vector2[] UpperLeft = [new(-1f, 0f), new(0f, 0f), new(0f, 1f), new(-1f, 1f)];

    [Theory]
    [InlineData(false, 5)] // rows from the bottom: the upper half is the last rows
    [InlineData(true, 0)]
    public void TheBoxFollowsTheReadsRowOrder(bool rowsFromTop, int y)
    {
        var box = WidgetPixels.Box(UpperLeft, 0f, 0f, W, H, W, H, rowsFromTop, out float inside);
        Assert.Equal(new PixelBox(0, y, 10, 5), box);
        Assert.Equal(1f, inside, 3);
    }

    [Fact]
    public void ABoxPastTheViewsEdgeIsCutAndSaysHowMuchIsLeft()
    {
        Vector2[] across = [new(0.5f, -1f), new(2f, -1f), new(2f, 1f), new(0.5f, 1f)];
        var box = WidgetPixels.Box(across, 0f, 0f, W, H, W, H, false, out float inside);
        Assert.Equal(new PixelBox(15, 0, 5, 10), box);
        Assert.Equal(1f / 3f, inside, 3);
    }

    [Fact]
    public void ABoxOutsideTheViewIsEmpty()
    {
        Vector2[] beside = [new(1.5f, 0f), new(2f, 0f), new(2f, 1f)];
        Assert.Equal(0, WidgetPixels.Box(beside, 0f, 0f, W, H, W, H, false, out float inside).Area);
        Assert.Equal(0f, inside);
        Assert.Equal(0, WidgetPixels.Box([], 0f, 0f, W, H, W, H, false, out _).Area);
    }

    [Fact]
    public void ASolidWidgetInViewIsNotRefused() =>
        Assert.Null(WidgetPixels.Refusal("Text", 0.85f, 1f, 2000));

    [Theory]
    [InlineData(0.3f, 1f, 2000, "its strongest graphic 'Text' is at 30 % alpha, under 50 %")]
    [InlineData(1f, 0.2f, 2000, "20 % of it is inside the eye's view, under 50 %")]
    [InlineData(1f, 1f, 90, "it covers 90 px of the eye, under 200")]
    public void ARefusalNamesWhatItMeasured(float alpha, float inside, int area, string reason) =>
        Assert.Equal(reason, WidgetPixels.Refusal("Text", alpha, inside, area));

    [Fact]
    public void APartCutOutOfAReadJudgesAsItDoesInIt()
    {
        const int width = 7,
            height = 5;
        var box = new PixelBox(2, 1, 3, 3);
        var on = new byte[width * height * 4];
        for (int i = 0; i < on.Length; i++)
            on[i] = (byte)i;
        var off = (byte[])on.Clone();
        // Two of the part's nine pixels, and one beside it.
        foreach (var (x, y) in new[] { (2, 1), (4, 3), (5, 2) })
            off[(y * width + x) * 4] += 100;
        WidgetPixels.Drawn(on, off, on, width, box, out float whole, out _);
        var patch = new PixelBox(0, 0, box.Width, box.Height);

        bool drawn = WidgetPixels.Drawn(
            WidgetPixels.Cut(on, width, box),
            WidgetPixels.Cut(off, width, box),
            WidgetPixels.Cut(on, width, box),
            box.Width,
            patch,
            out float cut,
            out float noise
        );

        Assert.True(drawn);
        Assert.Equal(2f / 9f, cut, 4);
        Assert.Equal(whole, cut);
        Assert.Equal(0f, noise);
        Assert.Null(WidgetPixels.Cut(null, width, box));
        Assert.Null(WidgetPixels.Cut(on, width, new PixelBox(5, 4, 3, 3)));
    }

    static float Grey(byte a, byte b) =>
        Contrast.Ratio(new Vector3(a / 255f), new Vector3(b / 255f));

    [Fact]
    public void InkReadsAtItsContrastWithWhatItCovers()
    {
        var on = Paint(Image(160), All, 40, 60);
        Assert.Equal(Grey(60, 160), WidgetPixels.InkRatio(on, Image(160), W, All), 3);
        on = Paint(Image(60), All, 40, 160);
        Assert.Equal(Grey(160, 60), WidgetPixels.InkRatio(on, Image(60), W, All), 3);
    }

    [Fact]
    public void NothingDrawnOrAFewStrayPixelsReadsAsNoInk()
    {
        Assert.Equal(1f, WidgetPixels.InkRatio(Image(160), Image(160), W, All));
        // 9 of 200 pixels: under a twentieth.
        Assert.Equal(1f, WidgetPixels.InkRatio(Paint(Image(160), All, 9, 0), Image(160), W, All));
    }

    [Fact]
    public void WhiteTextOnAPaleSkyReadsOnlyWithADarkRim()
    {
        var sky = Image(218);
        var text = Paint(Image(218), All, 40, 225);
        Assert.True(WidgetPixels.InkRatio(text, sky, W, All) < WidgetPixels.MinReadable);
        var rimmed = Paint(text, new PixelBox(0, 5, W, 1), 20, 90);
        Assert.True(WidgetPixels.InkRatio(rimmed, sky, W, All) > WidgetPixels.MinReadable);
    }

    static readonly PixelBox Block = new(6, 3, 8, 4);
    static readonly PixelBox BlockAndRim = new(5, 2, 10, 6);

    [Fact]
    public void AMarkReadsAgainstItsRim()
    {
        var on = Paint(Image(218), Block, Block.Area, 225);
        var marked = Paint(Image(218), Block, Block.Area, 0);
        Assert.InRange(WidgetPixels.RimRatio(on, marked, W, All, 1), 1f, 1.1f);

        on = Paint(Paint(Image(218), BlockAndRim, BlockAndRim.Area, 90), Block, Block.Area, 225);
        marked = Paint(Paint(Image(218), BlockAndRim, BlockAndRim.Area, 90), Block, Block.Area, 0);
        Assert.Equal(Grey(225, 90), WidgetPixels.RimRatio(on, marked, W, All, 1), 3);
        // The box ends at the block, so its whole rim lies outside it.
        Assert.Equal(Grey(225, 90), WidgetPixels.RimRatio(on, marked, W, Block, 1), 3);
    }

    [Fact]
    public void AMarksHalfCoveredEdgeIsNeitherMarkNorRim()
    {
        // The ring round the block is 200 with the mark on and 170 (0.7 of its luminance) with it black.
        var on = Paint(
            Paint(Image(90), BlockAndRim, BlockAndRim.Area, 200),
            Block,
            Block.Area,
            225
        );
        var marked = Paint(
            Paint(Image(90), BlockAndRim, BlockAndRim.Area, 170),
            Block,
            Block.Area,
            0
        );
        Assert.Equal(1f, WidgetPixels.RimRatio(on, marked, W, All, 1));
        Assert.Equal(Grey(225, 90), WidgetPixels.RimRatio(on, marked, W, All, 2), 3);
    }

    [Fact]
    public void WithoutAMarkOrARimThereIsNoRimContrast()
    {
        Assert.Equal(1f, WidgetPixels.RimRatio(Image(218), Image(218), W, All, 1));
        Assert.Equal(1f, WidgetPixels.RimRatio(Image(218), Image(0), W, All, 1));
    }

    [Fact]
    public void UnreadImagesAndBoxesOutsideThemReadAsNoContrast()
    {
        var on = Paint(Image(160), All, 40, 60);
        var off = Image(160);
        foreach (
            var (a, b, box) in new[]
            {
                (null, off, All),
                (on, null, All),
                (on, new byte[4], All),
                (on, off, default),
                (on, off, new PixelBox(0, 5, W, H)),
                (on, off, new PixelBox(15, 0, 10, 5)),
            }
        )
        {
            Assert.Equal(1f, WidgetPixels.InkRatio(a, b, W, box));
            Assert.Equal(1f, WidgetPixels.RimRatio(a, b, W, box, 1));
        }
    }
}
