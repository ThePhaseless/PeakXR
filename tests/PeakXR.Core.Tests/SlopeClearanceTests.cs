namespace PeakXR.Core.Tests;

public class SlopeClearanceTests
{
    const float Slope = 40f;
    const float Half = 1f;
    const float Height = 2f;
    const float Lift = 0.02f;

    static readonly float Tan = MathF.Tan(Slope * MathF.PI / 180f);

    static SlopeClearance.Box[] Boxes() => SlopeClearance.Boxes(Slope, Half, Height, Lift);

    static bool Inside(SlopeClearance.Box b, Vector3 p)
    {
        // Into the box's frame: undo its pitch about x (its z axis rises by Pitch).
        float a = b.Pitch * MathF.PI / 180f;
        var d = p - b.Centre;
        float z = d.Z * MathF.Cos(a) + d.Y * MathF.Sin(a);
        float y = -d.Z * MathF.Sin(a) + d.Y * MathF.Cos(a);
        return MathF.Abs(d.X) <= b.Half.X && MathF.Abs(y) <= b.Half.Y && MathF.Abs(z) <= b.Half.Z;
    }

    static bool Covered(Vector3 p)
    {
        foreach (var b in Boxes())
            if (Inside(b, p))
                return true;
        return false;
    }

    [Fact]
    public void CoversEverythingFromJustOverTheSurfaceToTheHeight()
    {
        // Whole-number steps, so float drift does not carry a point past the edge.
        for (int i = -20; i <= 20; i++)
        for (int k = -20; k <= 20; k++)
        for (int j = 0; j <= 39; j++)
        {
            float x = i * Half / 20f,
                z = k * Half / 20f,
                over = 0.04f + j * 0.05f;
            Assert.True(Covered(new Vector3(x, z * Tan + over, z)), $"x {x} z {z} over {over}");
        }
    }

    [Theory]
    // #240's review: a blocker 0.9 m uphill at 0.9-1.5 m over the feet slipped past the tilted box.
    [InlineData(0f, 0.9f, 0.9f)]
    [InlineData(0f, 0.9f, 1.5f)]
    // A 7 cm lip 0.3-0.6 m off the stand, downhill, uphill and to the side.
    [InlineData(0f, 0.45f, 0.45f * 0.839f + 0.05f)]
    [InlineData(0f, -0.45f, -0.45f * 0.839f + 0.05f)]
    [InlineData(0.45f, 0f, 0.05f)]
    public void CoversTheReviewCases(float x, float z, float y) =>
        Assert.True(Covered(new Vector3(x, y, z)));

    [Fact]
    public void NoBoxReachesBelowTheSlabsPlaneOrPastItsFootprint()
    {
        var up = new Vector3(
            0f,
            MathF.Cos(Slope * MathF.PI / 180f),
            -MathF.Sin(Slope * MathF.PI / 180f)
        );
        foreach (var b in Boxes())
        {
            float a = b.Pitch * MathF.PI / 180f;
            var bz = new Vector3(0f, MathF.Sin(a), MathF.Cos(a));
            var by = new Vector3(0f, MathF.Cos(a), -MathF.Sin(a));
            for (int i = 0; i < 8; i++)
            {
                var c =
                    b.Centre
                    + Vector3.UnitX * ((i & 1) == 0 ? -b.Half.X : b.Half.X)
                    + by * ((i & 2) == 0 ? -b.Half.Y : b.Half.Y)
                    + bz * ((i & 4) == 0 ? -b.Half.Z : b.Half.Z);
                // Height over the slab's plane along its normal (a column's lift is vertical); the slab (3 by 6 m) runs
                // 1.5 m to each side.
                Assert.True(
                    Vector3.Dot(c, up) >= Lift * up.Y * 0.99f,
                    $"corner {c} under the plane"
                );
                Assert.True(MathF.Abs(c.X) < 1.5f, $"corner {c} past the slab's side");
            }
        }
    }
}
