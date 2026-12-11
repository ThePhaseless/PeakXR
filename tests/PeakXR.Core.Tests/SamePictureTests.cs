namespace PeakXR.Core.Tests;

public class SamePictureTests
{
    private const int W = 128;
    private const int H = 64;

    private static float[] Field(float value)
    {
        var field = new float[W * H];
        Array.Fill(field, value);
        return field;
    }

    private static EyeSwapReading Read(float[] on, float[] before, float[] after) =>
        EyeImageMatch.ReadSwap(on, before, after, W, H, 0f, 0f);

    [Fact]
    public void SameFieldsPass()
    {
        var off = Field(100f);
        Assert.Null(SamePicture.Judge(Read(Field(100f), off, Field(100f))));
    }

    [Fact]
    public void WholeEyeShiftPastLimitFails()
    {
        var off = Field(100f);
        string verdict = SamePicture.Judge(Read(Field(100.6f), off, Field(100f)));
        Assert.NotNull(verdict);
        Assert.Contains("RMS 0.60", verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void SmallWholeEyeShiftUnderLimitPasses()
    {
        var off = Field(100f);
        Assert.Null(SamePicture.Judge(Read(Field(100.3f), off, Field(100f))));
    }

    /// <summary>One 16x16 tile changed by 2 of 255 moves the whole-eye RMS by 2 x sqrt(1/32) = 0.35, under the limit;
    /// the tile check catches it.</summary>
    [Fact]
    public void LocalPatchFailsOnTiles()
    {
        var off = Field(100f);
        var on = Field(100f);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
            on[y * W + x] = 102f;
        string verdict = SamePicture.Judge(Read(on, off, Field(100f)));
        Assert.NotNull(verdict);
        Assert.Contains("tile", verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void ViewMovingAroundTheOnReadVoids()
    {
        var off = Field(100f);
        string verdict = SamePicture.Judge(Read(Field(100f), off, Field(101.5f)));
        Assert.NotNull(verdict);
        Assert.StartsWith(SamePicture.NotStill, verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void StillReadsAreStillUnderTheLimit()
    {
        Assert.True(SamePicture.Still(0.6f));
        Assert.False(SamePicture.Still(1.1f));
    }

    [Fact]
    public void OnlyAMovedViewIsUnjudged()
    {
        Assert.True(
            SamePicture.Unjudged(SamePicture.Judge(Read(Field(100f), Field(100f), Field(101.5f))))
        );
        Assert.False(
            SamePicture.Unjudged(SamePicture.Judge(Read(Field(100.6f), Field(100f), Field(100f))))
        );
        Assert.False(SamePicture.Unjudged(null));
    }
}
