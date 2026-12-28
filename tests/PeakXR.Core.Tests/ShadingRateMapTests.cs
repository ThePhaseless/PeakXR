namespace PeakXR.Core.Tests;

public class ShadingRateMapTests
{
    // One 1076x1204 eye with 16 px tiles.
    const int W = 68;
    const int H = 76;
    const float Left = -1f;
    const float Bottom = -1.1f;
    const byte Fine = 1;
    const byte Middle = 2;
    const byte Coarse = 3;
    static readonly Vector2 PerTangent = new(1076f / 1.9f / 16f, 1204f / 2.15f / 16f);

    // The self-test's gaze (vr.531): the middle, then 33 degrees left, right, up and down.
    static readonly float Aside = Tan(33f);
    static readonly Vector2[] Points =
    {
        Vector2.Zero,
        new(-Aside, 0f),
        new(Aside, 0f),
        new(0f, Aside),
        new(0f, -Aside),
    };

    static float Tan(float degrees) => MathF.Tan(degrees * MathF.PI / 180f);

    static (int X, int Y) Window(Vector2 at) =>
        ShadingRateMap.Window(W, H, PerTangent, Left, Bottom, at);

    [Theory]
    [InlineData(0.25f, 36f, 50.5f)]
    [InlineData(0.5f, 30f, 43f)]
    [InlineData(1f, 18f, 28f)]
    [InlineData(-1f, 42f, 58f)] // clamped to 0
    [InlineData(2f, 18f, 28f)] // clamped to 1
    public void Radii_ShrinkWithTheLevel(float level, float fine, float middle)
    {
        var radii = ShadingRateMap.Radii(level);
        Assert.Equal(Tan(fine), radii.Fine, 4);
        Assert.Equal(Tan(middle), radii.Middle, 4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Window_IsSharpWhereTheEyeLooksAndCoarseAtTheOtherPoints(int looked)
    {
        var map = new byte[4 * W * H];
        ShadingRateMap.Fill(map, W, H, PerTangent, 1f, (Fine, Middle, Coarse));
        var (x0, y0) = Window(Points[looked]);
        for (int i = 0; i < Points.Length; i++)
        {
            // Row 0 of the window is the bottom of the view.
            int x = x0 + (int)((Points[i].X - Left) * PerTangent.X);
            int y = y0 + (int)((Points[i].Y - Bottom) * PerTangent.Y);
            Assert.Equal(i == looked ? Fine : Coarse, map[y * 2 * W + x]);
        }
    }

    [Fact]
    public void Fill_PutsTheMiddleRingBetweenTheDiscAndTheRest()
    {
        var map = new byte[4 * W * H];
        ShadingRateMap.Fill(map, W, H, PerTangent, 1f, (Fine, Middle, Coarse));
        int x = W + (int)(Tan(23f) * PerTangent.X);
        Assert.Equal(Middle, map[H * 2 * W + x]);
        Assert.Equal(Middle, map[(H - 1) * 2 * W + (2 * W - 1 - x)]);
    }

    [Fact]
    public void Window_LowerCentreStartsAtALaterRow() =>
        Assert.True(Window(new(0f, -0.5f)).Y > Window(new(0f, 0.5f)).Y);

    [Theory]
    [InlineData(-100f, -100f, W, H)]
    [InlineData(100f, 100f, 0, 0)]
    [InlineData(1e30f, -1e30f, 0, H)]
    public void Window_CentreFarOutsideStaysOnTheImage(float x, float y, int column, int row) =>
        Assert.Equal((column, row), Window(new(x, y)));
}
