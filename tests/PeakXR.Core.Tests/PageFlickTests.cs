namespace PeakXR.Core.Tests;

public class PageFlickTests
{
    private static readonly Vector2 Right = new(1f, 0f);
    private static readonly Vector2 Left = new(-1f, 0f);

    /// <summary>A flick on an open wheel whose stick has been centred.</summary>
    private static PageFlick Ready()
    {
        var f = new PageFlick();
        f.Reset();
        Assert.Equal(0, f.Update(Vector2.Zero));
        return f;
    }

    [Fact]
    public void Right_IsNext_Left_IsPrevious()
    {
        Assert.Equal(1, Ready().Update(Right));
        Assert.Equal(-1, Ready().Update(Left));
    }

    [Fact]
    public void HeldStick_FlipsOnce()
    {
        var f = Ready();
        Assert.Equal(1, f.Update(Right));
        for (int i = 0; i < 100; i++)
            Assert.Equal(0, f.Update(Right));
    }

    [Fact]
    public void ShortPush_DoesNothing()
    {
        var f = Ready();
        Assert.Equal(0, f.Update(new Vector2(0.69f, 0f)));
        Assert.False(f.Held);
        // The same push carried on to the threshold is still one flick.
        Assert.Equal(1, f.Update(new Vector2(PageFlick.Flick, 0f)));
    }

    [Fact]
    public void StraightAcross_NeedsTheCentreFirst()
    {
        var f = Ready();
        f.Update(Right);
        Assert.Equal(0, f.Update(Left));
        Assert.Equal(0, f.Update(new Vector2(-0.31f, 0f)));
        Assert.Equal(0, f.Update(Left));
        Assert.Equal(0, f.Update(new Vector2(-0.29f, 0f)));
        Assert.Equal(-1, f.Update(Left));
    }

    [Fact]
    public void StickOverWhenTheWheelOpens_WaitsForTheCentre()
    {
        var f = Ready();
        f.Reset();
        Assert.Equal(0, f.Update(Right));
        Assert.False(f.Held);
        f.Update(Vector2.Zero);
        Assert.Equal(1, f.Update(Right));
    }

    [Fact]
    public void MoreUpOrDownThanSideways_DoesNothing()
    {
        var f = Ready();
        Assert.Equal(0, f.Update(new Vector2(0.7f, 0.71f)));
        Assert.Equal(0, f.Update(new Vector2(-0.7f, -0.7f)));
        Assert.False(f.Held);
    }

    [Fact]
    public void Held_FromTheFlickToTheCentre()
    {
        var f = Ready();
        Assert.False(f.Held);
        f.Update(Right);
        Assert.True(f.Held);
        f.Update(new Vector2(0.4f, 0f));
        Assert.True(f.Held);
        f.Update(new Vector2(0.2f, 0f));
        Assert.False(f.Held);
        f.Update(Right);
        f.Reset();
        Assert.False(f.Held);
    }

    [Theory]
    [InlineData(0, 2, true, false, "Page 1/2\nLeft stick: flick right")]
    [InlineData(1, 2, true, false, "Page 2/2\nLeft stick: flick left")]
    [InlineData(1, 3, false, false, "Page 2/3\nRight stick: flick left or right")]
    [InlineData(0, 2, false, true, "Page 1/2\nRight pad: click right")]
    [InlineData(0, 1, true, false, "")]
    [InlineData(0, 0, true, false, "")]
    public void Label_NamesThePageAndTheControlThatFlipsIt(
        int page,
        int pages,
        bool left,
        bool pad,
        string label
    ) => Assert.Equal(label, PageFlick.Label(page, pages, left, pad));
}
