namespace PeakXR.Core.Tests;

public class LoadingLooksTests
{
    const float Eps = 1e-4f;

    [Theory]
    [InlineData("LoadingScreen", LoadingLook.Plane)]
    [InlineData("LoadingScreen(Clone)", LoadingLook.Plane)]
    [InlineData("LoadingScreenSimpleWhite", LoadingLook.White)]
    [InlineData("LoadingScreenSimpleWhite(Clone)", LoadingLook.White)]
    [InlineData("LoadingScreenSimpleWhiteInstant(Clone)", LoadingLook.White)]
    [InlineData("LoadingScreenSimple", LoadingLook.Simple)]
    [InlineData("LoadingScreenSimple(Clone)", LoadingLook.Simple)]
    // The splash look needs the splash camera, so the name alone never picks it.
    [InlineData("Pretitle", LoadingLook.Simple)]
    [InlineData("Pretitle(Clone)", LoadingLook.Simple)]
    [InlineData("", LoadingLook.Simple)]
    [InlineData(null, LoadingLook.Simple)]
    public void ForScreen_ClassifiesByRootName(string name, LoadingLook expected) =>
        Assert.Equal(expected, LoadingLooks.ForScreen(name));

    [Fact]
    public void HasFloor_OnlyForSimple()
    {
        foreach (var look in Enum.GetValues<LoadingLook>())
            Assert.Equal(look == LoadingLook.Simple, LoadingLooks.HasFloor(look));
    }

    [Fact]
    public void CapBrightness_LeavesDarkColoursAlone()
    {
        var dark = new Rgba(0.1f, 0.2f, 0.3f, 0.5f);
        Assert.Equal(dark, LoadingLooks.CapBrightness(dark, LoadingLooks.VoidCap));
    }

    [Fact]
    public void CapBrightness_CapsCreamKeepingRatioAndAlpha()
    {
        var cream = new Rgba(0.87f, 0.86f, 0.76f, 0.7f);
        var capped = LoadingLooks.CapBrightness(cream, LoadingLooks.VoidCap);
        Assert.Equal(LoadingLooks.VoidCap, capped.Max, Eps);
        Assert.Equal(cream.G / cream.R, capped.G / capped.R, Eps);
        Assert.Equal(cream.B / cream.R, capped.B / capped.R, Eps);
        Assert.Equal(0.7f, capped.A);
    }

    [Fact]
    public void Over_CompositesOneFill()
    {
        var under = new Rgba(0f, 0.2f, 0.4f, 0.3f);
        var fill = new Rgba(1f, 0.6f, 0f, 0.5f);
        Assert.Equal(new Rgba(0f, 0.2f, 0.4f, 1f), LoadingLooks.Over(under, fill, 0f));
        Assert.Equal(new Rgba(1f, 0.6f, 0f, 1f), LoadingLooks.Over(under, fill, 1f));
        Assert.Equal(new Rgba(1f, 0.6f, 0f, 1f), LoadingLooks.Over(under, fill, 3f));
        var mid = LoadingLooks.Over(under, fill, 0.5f);
        Assert.Equal(0.5f, mid.R, Eps);
        Assert.Equal(0.4f, mid.G, Eps);
        Assert.Equal(0.2f, mid.B, Eps);
        Assert.Equal(1f, mid.A);
    }

    [Fact]
    public void Luma_WhiteIsOneBlackIsZero()
    {
        Assert.Equal(1f, LoadingLooks.Luma(new Rgba(1f, 1f, 1f)), Eps);
        Assert.Equal(0f, LoadingLooks.Luma(new Rgba(0f, 0f, 0f)), Eps);
    }

    [Fact]
    public void WhiteVoid_WithoutDestinationIsCappedGrey()
    {
        var c = LoadingLooks.WhiteVoid(null);
        Assert.Equal(LoadingLooks.VoidCap, c.Max, Eps);
        Assert.Equal(0f, c.Chroma, Eps);
        Assert.Equal(1f, c.A);
    }

    [Fact]
    public void WhiteVoid_TakesAStrongDestinationHue()
    {
        var c = LoadingLooks.WhiteVoid(new Rgba(0.1f, 0.2f, 0.9f));
        Assert.True(c.B > c.R && c.B > c.G);
        Assert.True(c.Max <= LoadingLooks.VoidCap + Eps);
        Assert.Equal(1f, c.A);
    }

    [Fact]
    public void WhiteVoid_IgnoresGreyAndInvisibleDestinations()
    {
        var plain = LoadingLooks.WhiteVoid(null);
        Assert.Equal(plain, LoadingLooks.WhiteVoid(new Rgba(0.5f, 0.5f, 0.5f)));
        Assert.Equal(plain, LoadingLooks.WhiteVoid(new Rgba(0f, 0f, 1f, 0f)));
    }

    [Fact]
    public void ScreenWidth_MatchesTheFrustum()
    {
        var expected = 2f * MathF.Tan(30f * MathF.PI / 180f) * 16f / 9f;
        Assert.Equal(expected, LoadingLooks.ScreenWidth(1f, 60f, 16f / 9f), Eps);
        Assert.Equal(0f, LoadingLooks.ScreenWidth(0f, 60f, 1f));
        Assert.Equal(0f, LoadingLooks.ScreenWidth(1f, 0f, 1f));
        Assert.Equal(0f, LoadingLooks.ScreenWidth(1f, 180f, 1f));
        Assert.Equal(0f, LoadingLooks.ScreenWidth(1f, 60f, float.NaN));
    }

    [Fact]
    public void SkyScale_RoundTrips()
    {
        float units = 800f,
            mpu = 0.002f,
            distance = 12f,
            half = 50f;
        var scale = LoadingLooks.SkyScale(units, mpu, distance, half);
        Assert.Equal(2f * distance * MathF.Tan(half * MathF.PI / 180f), units * mpu * scale, 1e-3f);
        Assert.Equal(1f, LoadingLooks.SkyScale(0f, mpu, distance, half));
        Assert.Equal(1f, LoadingLooks.SkyScale(units, -1f, distance, half));
    }

    [Fact]
    public void OrbitAlpha_FadesOverTheBackHalf()
    {
        Assert.Equal(1f, LoadingLooks.OrbitAlpha(-1f));
        Assert.Equal(1f, LoadingLooks.OrbitAlpha(0f));
        Assert.Equal(0f, LoadingLooks.OrbitAlpha(0.35f), Eps);
        Assert.Equal(0f, LoadingLooks.OrbitAlpha(2f));
        var mid = LoadingLooks.OrbitAlpha(0.175f);
        Assert.InRange(mid, 0.4f, 0.6f);
    }

    [Fact]
    public void MotePoint_StaysInTheBand()
    {
        const int count = 24;
        for (int i = 0; i < count; i++)
        {
            var p = LoadingLooks.MotePoint(i, count);
            var radius = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
            Assert.InRange(radius, 2.5f - Eps, 6f + Eps);
            Assert.InRange(p.Y, 0.4f - Eps, 2.6f + Eps);
        }
    }
}
