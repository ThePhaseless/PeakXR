namespace PeakXR.Core.Tests;

public class DrawnPixelsTests
{
    private static byte[] Image(int pixels, byte value)
    {
        var data = new byte[pixels * 4];
        Array.Fill(data, value);
        return data;
    }

    [Fact]
    public void ChangedShareCountsPixelsThatMovedPastTheStep()
    {
        var a = Image(4, 100);
        var b = Image(4, 100);
        b[0] = 100 + DrawnPixels.ChannelStep; // first pixel, red, moved far enough
        b[6] = 100 - DrawnPixels.ChannelStep; // second pixel, blue, downward
        b[8] = 100 + DrawnPixels.ChannelStep - 1; // third pixel, just short of it
        Assert.Equal(0.5f, DrawnPixels.ChangedShare(a, b));
    }

    [Fact]
    public void ChangedShareIgnoresAlpha()
    {
        var a = Image(1, 100);
        var b = Image(1, 100);
        b[3] = 255;
        Assert.Equal(0f, DrawnPixels.ChangedShare(a, b));
    }

    [Fact]
    public void ChangedShareOfMismatchedOrEmptyImagesIsZero()
    {
        Assert.Equal(0f, DrawnPixels.ChangedShare([], Image(1, 0)));
        Assert.Equal(0f, DrawnPixels.ChangedShare(Image(1, 0), Image(2, 0)));
    }

    [Fact]
    public void UncoveredAveragesThePixelsOnlyHidingMoved()
    {
        var before = Image(4, 200);
        var shown = Image(4, 200);
        var hidden = Image(4, 200);
        // Pixel 0: a brown glove pixel over sand. Pixel 1: the ghost-3 pale ghost, 25 off the sand.
        (shown[0], shown[1], shown[2]) = (90, 50, 30);
        (shown[4], shown[5], shown[6]) = (175, 175, 175);
        Array.Copy(shown, before, 8);
        // Pixel 2: the scene moved by itself before the hide.
        before[8] = 100;
        hidden[8] = 100;
        int count = DrawnPixels.Uncovered(before, shown, hidden, out int drawn, out int behind);
        Assert.Equal(1, count);
        Assert.Equal(0x5A321E, drawn);
        Assert.Equal(0xC8C8C8, behind);
    }

    [Fact]
    public void UncoveredOfMismatchedImagesIsNothing() =>
        Assert.Equal(
            0,
            DrawnPixels.Uncovered(Image(1, 0), Image(1, 0), Image(2, 90), out _, out _)
        );

    [Theory]
    [InlineData(0f, 0.067f, true)] // the title popup: about 7 % of an eye
    [InlineData(0.004f, 0.02f, true)]
    [InlineData(0f, 0.005f, false)] // a laser dot's worth
    [InlineData(0.03f, 0.031f, false)] // moving scene: hiding the layer changed no more than a frame does anyway
    [InlineData(0f, 0f, false)]
    public void PanelCountsAsDrawnOnlyWhenHidingItChangesMoreThanTheSceneDoes(
        float noise,
        float signal,
        bool drawn
    ) => Assert.Equal(drawn, DrawnPixels.PanelDrawn(noise, signal));

    [Theory]
    [InlineData(0.001f, 0.023f, 0.09f, false)] // #271's first ghost: 2.3 % of the box over a silhouette of about 9 %
    [InlineData(0.001f, 0.085f, 0.09f, true)] // rim and fill both past the step: nearly the whole silhouette
    [InlineData(0.001f, 0.025f, 0.09f, false)] // the rim band alone (a quarter of the silhouette) is not the shape
    [InlineData(0.03f, 0.06f, 0.09f, false)] // moving scene: a third of the silhouette beyond what a frame moves
    [InlineData(0f, 0.05f, 0f, false)] // no silhouette to read
    public void ShapeReadsOnlyWhenHidingItChangesMostOfItsSilhouette(
        float noise,
        float signal,
        float silhouette,
        bool read
    ) =>
        Assert.Equal(
            read,
            DrawnPixels.ShapeShare(noise, signal, silhouette) >= DrawnPixels.MinShapeShare
        );

    [Fact]
    public void SteadyFramesCountsFramesSinceTheLastChange()
    {
        var steady = new SteadyFrames();
        Assert.Equal(0, steady.Feed(7)); // the first look has nothing to match
        Assert.Equal(1, steady.Feed(7));
        Assert.Equal(2, steady.Feed(7));
        Assert.Equal(0, steady.Feed(8)); // a plate arrives
        Assert.Equal(1, steady.Feed(8));
    }

    [Fact]
    public void SteadyFramesFirstLookDoesNotMatchAnUnsetLast() =>
        Assert.Equal(0, new SteadyFrames().Feed(0));

    [Fact]
    public void DarkShareCountsPixelsWhoseColourChannelsAreAllAtMostTheLimit()
    {
        var img = Image(4, 0);
        img[3] = 255; // alpha is ignored
        img[4] = DrawnPixels.FadeDarkRed; // at the limit: still dark
        img[9] = DrawnPixels.FadeDarkOther + 1; // third pixel, green just over it
        img[14] = 200; // fourth pixel, blue
        Assert.Equal(0.5f, DrawnPixels.DarkShare(img));
        Assert.Equal(0.75f, DrawnPixels.DarkShare(img, maxOther: DrawnPixels.FadeDarkOther + 1));
    }

    [Fact]
    public void DarkShareTakesTheGradedBlackTheGameDrawsUnderAFullFade()
    {
        // The four values a fully faded eye read in the 2026-11-25 runs, and a dim grey that is something showing.
        var img = Image(5, 0);
        byte[][] pixels =
        [
            [13, 0, 0],
            [12, 0, 0],
            [13, 1, 1],
            [14, 1, 1],
            [40, 40, 40],
        ];
        for (int p = 0; p < pixels.Length; p++)
            pixels[p].CopyTo(img, p * 4);
        Assert.Equal(0.8f, DrawnPixels.DarkShare(img));
    }

    [Fact]
    public void DarkShareLeavesADimGreyOrADarkGreenUnderTheRedFloor()
    {
        // The grade lifts black in red only: green or blue over a few levels is something showing through the fade.
        var img = Image(4, 0);
        byte[][] pixels =
        [
            [13, 0, 0],
            [20, 20, 20],
            [0, 24, 0],
            [0, 0, 5],
        ];
        for (int p = 0; p < pixels.Length; p++)
            pixels[p].CopyTo(img, p * 4);
        Assert.Equal(0.25f, DrawnPixels.DarkShare(img));
    }

    [Fact]
    public void MeanColourAveragesEachChannelAndIgnoresAlpha()
    {
        var img = Image(2, 0);
        byte[] a = [10, 20, 30, 255];
        byte[] b = [20, 40, 60, 0];
        a.CopyTo(img, 0);
        b.CopyTo(img, 4);
        Assert.Equal((15, 30, 45), DrawnPixels.MeanColour(img));
        Assert.Equal((0, 0, 0), DrawnPixels.MeanColour([]));
    }

    [Fact]
    public void DarkShareOfAnEmptyImageIsZero()
    {
        Assert.Equal(0f, DrawnPixels.DarkShare([]));
        Assert.Equal(0f, DrawnPixels.DarkShare(null));
    }
}
