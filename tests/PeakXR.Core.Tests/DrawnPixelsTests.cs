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

    // Ten pixels: 0-1 off the ghost, 2-4 its rim band, 5-9 its fill. Hidden, every pixel is 100.
    private static byte[] Ghost(byte off, byte band, byte fill)
    {
        var data = Image(10, off);
        Array.Fill(data, band, 2 * 4, 3 * 4);
        Array.Fill(data, fill, 5 * 4, 5 * 4);
        return data;
    }

    private static readonly byte[] Hidden = Image(10, 100);
    private static readonly byte[] Solid = Ghost(100, 255, 255);
    private static readonly byte[] FillSolid = Ghost(100, 100, 255);

    [Theory]
    [InlineData(110, 110, false)] // #271's pale ghost: nothing past the step
    [InlineData(30, 160, true)] // rim band and fill both read
    [InlineData(30, 120, true)] // a ground the fill matches: the rim band alone outlines the shape
    [InlineData(110, 160, true)] // dark ground: the fill alone
    public void ShapeReadsWhenItsRimBandOrItsFillMostlyChanges(int band, int fill, bool read)
    {
        var shown = Ghost(100, (byte)band, (byte)fill);
        Assert.Equal(
            read,
            DrawnPixels.ShapeReads(shown, shown, Hidden, Solid, FillSolid, out _, out _)
        );
    }

    [Fact]
    public void ShapeReadsCountsPerPart()
    {
        DrawnPixels.ShapeReads(
            Ghost(100, 30, 160),
            Ghost(100, 30, 120),
            Hidden,
            Solid,
            FillSolid,
            out var rim,
            out var fill
        );
        Assert.Equal(1f, rim);
        Assert.Equal(0f, fill); // the fill moved past the step the frame before: scene motion, not the ghost
    }

    [Fact]
    public void ShapeReadsNothingWithoutASilhouette() =>
        Assert.False(DrawnPixels.ShapeReads(Hidden, Hidden, Hidden, Hidden, Hidden, out _, out _));

    // The b49 screenshot (#313): the cream fill tile, the stow ghost's black rim over it and its pale fill over it,
    // which the apple mesh's vertex paint turned pink. The solid probe paints the silhouette magenta.
    private static readonly byte[] Tile = [243, 244, 223];
    private static readonly byte[] Rim = [164, 156, 134];
    private static readonly byte[] PinkFill = [198, 153, 152];
    private static readonly byte[] Magenta = [255, 0, 255];

    private static byte[] Pixels(params byte[][] pixels)
    {
        var data = new byte[pixels.Length * 4];
        for (int p = 0; p < pixels.Length; p++)
        {
            pixels[p].CopyTo(data, p * 4);
            data[p * 4 + 3] = 255;
        }
        return data;
    }

    private static bool Tone(byte[] over, out float spread, out float darken) =>
        DrawnPixels.GhostTone(Pixels(over), Pixels(Tile), Pixels(Magenta), out spread, out darken);

    [Fact]
    public void GhostTonePassesTheBlackRimOverTheTile()
    {
        Assert.True(Tone(Rim, out var spread, out var darken));
        Assert.Equal(0.074f, spread, 0.002f);
        Assert.Equal(0.644f, darken, 0.002f);
    }

    [Fact]
    public void GhostToneFailsThePinkFillTheVertexPaintTinted()
    {
        Assert.False(Tone(PinkFill, out var spread, out _));
        Assert.Equal(0.188f, spread, 0.002f);
    }

    [Fact]
    public void GhostTonePassesAPureGreyDarkening()
    {
        Assert.True(Tone([73, 73, 67], out var spread, out _));
        Assert.True(spread < 0.01f);
    }

    [Fact]
    public void GhostToneFailsAPaleOverlayOnItsLuminance()
    {
        // An untinted pale layer over a mid grey ground: no tint, but it lightens.
        bool ok = DrawnPixels.GhostTone(
            Pixels([230, 230, 230]),
            Pixels([180, 180, 180]),
            Pixels(Magenta),
            out var spread,
            out var darken
        );
        Assert.False(ok);
        Assert.True(spread <= DrawnPixels.MaxTintSpread);
        Assert.True(darken > DrawnPixels.MaxGhostDarken);
    }

    [Fact]
    public void GhostToneIgnoresPixelsOffTheSilhouette()
    {
        // The second pixel is pink but the solid probe left it as the tile: not the ghost.
        bool ok = DrawnPixels.GhostTone(
            Pixels(Rim, PinkFill),
            Pixels(Tile, Tile),
            Pixels(Magenta, Tile),
            out var spread,
            out _
        );
        Assert.True(ok);
        Assert.Equal(0.074f, spread, 0.002f);
    }

    [Fact]
    public void GhostToneOfAnEmptySilhouetteFails() =>
        Assert.False(DrawnPixels.GhostTone(Pixels(Rim), Pixels(Tile), Pixels(Tile), out _, out _));

    [Fact]
    public void GhostToneOfMismatchedImagesFails()
    {
        Assert.False(
            DrawnPixels.GhostTone(Pixels(Rim), Pixels(Tile, Tile), Pixels(Magenta), out _, out _)
        );
        Assert.False(DrawnPixels.GhostTone(null, Pixels(Tile), Pixels(Magenta), out _, out _));
    }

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
    public void MeanBlackRefusesTheRedFloorOfAGradedFade()
    {
        // b58 vr.560: a full fade read (12, 0, 0) on average with post-processing over the black (#234).
        Assert.False(DrawnPixels.MeanBlack((12, 0, 0)));
        Assert.False(DrawnPixels.MeanBlack((0, 0, DrawnPixels.FadeBlackMean + 1)));
    }

    [Fact]
    public void MeanBlackTakesBlackAndADitherOfAFewLevels()
    {
        Assert.True(DrawnPixels.MeanBlack((0, 0, 0)));
        Assert.True(
            DrawnPixels.MeanBlack(
                (DrawnPixels.FadeBlackMean, DrawnPixels.FadeBlackMean, DrawnPixels.FadeBlackMean)
            )
        );
    }

    [Fact]
    public void DarkShareOfAnEmptyImageIsZero()
    {
        Assert.Equal(0f, DrawnPixels.DarkShare([]));
        Assert.Equal(0f, DrawnPixels.DarkShare(null));
    }
}
