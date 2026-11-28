namespace PeakXR.Core.Tests;

public class PromptGlyphTests
{
    [Fact]
    public void HoldFill_IsNothingAtStart_AndAClockwiseArcOnTheTrack()
    {
        var into = new System.Numerics.Vector2[17];
        Assert.Equal(0, PromptGlyph.HoldFill(0f, into));
        Assert.Equal(0, PromptGlyph.HoldFill(-1f, into));

        int n = PromptGlyph.HoldFill(1f, into);
        Assert.Equal(into.Length, n);
        Assert.Equal(0f, into[0].X, 3);
        Assert.Equal(PromptGlyph.HoldRadius, into[0].Y, 3);
        Assert.Equal(0f, into[n - 1].X, 3);
        Assert.Equal(PromptGlyph.HoldRadius, into[n - 1].Y, 3);

        // A quarter: from the top, clockwise to the right.
        n = PromptGlyph.HoldFill(0.25f, into);
        Assert.InRange(n, 2, into.Length);
        Assert.Equal(PromptGlyph.HoldRadius, into[n - 1].X, 3);
        Assert.Equal(0f, into[n - 1].Y, 3);
        for (int i = 0; i < n; i++)
            Assert.Equal(PromptGlyph.HoldRadius, into[i].Length(), 3);

        // Past done is done.
        Assert.Equal(into.Length, PromptGlyph.HoldFill(1.5f, into));
    }

    [Fact]
    public void Hold_IsTheEmptyTrackRing()
    {
        var ring = PromptGlyph.HoldRing;
        Assert.InRange(ring.Length, 3, GlyphShape.MaxPoints);
        foreach (var p in ring)
            Assert.Equal(PromptGlyph.HoldRadius, p.Length(), 3);
    }
}
