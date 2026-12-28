using System.Collections.Generic;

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

    [Theory]
    [InlineData(-30f)]
    [InlineData(0f)]
    [InlineData(30f)]
    public void OrbitTilt_KeepsTheGamesTopArcInFront(float angle)
    {
        // The game flies the plane over the top of the globe only (planeRotationMinMax 30..-30). Rx(tilt) * Rz(angle)
        // puts the top point at depth sin(tilt) cos(angle) over the radius; +z is away from the viewer.
        var depth =
            MathF.Sin(LoadingLooks.OrbitTilt * MathF.PI / 180f)
            * MathF.Cos(angle * MathF.PI / 180f);
        Assert.Equal(1f, LoadingLooks.OrbitAlpha(depth));
        Assert.InRange(MathF.Abs(LoadingLooks.OrbitTilt), 20f, 50f);
    }

    [Fact]
    public void Contrast_IsTheWcagRatio()
    {
        var black = new Rgba(0f, 0f, 0f);
        var white = new Rgba(1f, 1f, 1f);
        Assert.Equal(21f, LoadingLooks.Contrast(black, white), 1e-3f);
        Assert.Equal(21f, LoadingLooks.Contrast(white, black), 1e-3f);
        Assert.Equal(1f, LoadingLooks.Contrast(white, white), Eps);
        // Mid grey (sRGB 0.5, linear 0.214) on white: 1.05 / 0.264.
        Assert.Equal(3.98f, LoadingLooks.Contrast(new Rgba(0.5f, 0.5f, 0.5f), white), 0.01f);
    }

    [Fact]
    public void Contrast_LastRunsWhiteTextWasUnreadable()
    {
        // The white screen's LOADING text kept its cream (0.89, 0.86, 0.82) on the 0.8 void.
        var text = new Rgba(0.89f, 0.86f, 0.82f);
        Assert.True(LoadingLooks.Contrast(text, LoadingLooks.WhiteVoid(null)) < 1.5f);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, 0f)]
    [InlineData(0.1f, 0.2f, 0.9f, 1f)]
    [InlineData(0.9f, 0.1f, 0.1f, 1f)]
    [InlineData(0.1f, 0.9f, 0.1f, 1f)]
    [InlineData(0.9f, 0.9f, 0.1f, 1f)]
    public void WhiteInk_ReadsOnEveryWhiteVoid(float r, float g, float b, float a)
    {
        var bright = LoadingLooks.WhiteVoid(a > 0f ? new Rgba(r, g, b, a) : null);
        var ink = LoadingLooks.WhiteInk(bright);
        Assert.True(LoadingLooks.Contrast(ink, bright) >= 4.5f);
        Assert.Equal(1f, ink.A);
        // Still the void's hue, darker: not a black hole in the room.
        Assert.True(ink.Max > 0.05f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2.03f)]
    public void ArcRadius_KeepsTheArcAtItsPlaceHoweverLargeTheLetters(float letters)
    {
        // The text's transform is scaled by its growth, so the drawn radius is the set one times that growth.
        var drawn = LoadingLooks.ArcRadius(1200f, letters) * letters;
        Assert.Equal(1200f * LoadingLooks.TextArcGrowth, drawn, 0.01f);
    }

    [Fact]
    public void ArcRadius_LeavesABadScaleAlone()
    {
        Assert.Equal(1200f, LoadingLooks.ArcRadius(1200f, 0f));
        Assert.Equal(1200f, LoadingLooks.ArcRadius(1200f, float.NaN));
    }

    [Fact]
    public void PlaneScale_GrowsThePlaneToItsShareOfTheGlobe()
    {
        // The game's sprite: 149 units wide on a 2000-unit globe.
        var k = LoadingLooks.PlaneScale(149f, 2000f);
        Assert.Equal(LoadingLooks.PlaneShare, 149f * k / 2000f, Eps);
        Assert.Equal(1f, LoadingLooks.PlaneScale(900f, 2000f));
        Assert.Equal(1f, LoadingLooks.PlaneScale(0f, 2000f));
        Assert.Equal(1f, LoadingLooks.PlaneScale(149f, float.NaN));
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

    [Fact]
    public void StarPoint_FillsTheWholeSphere()
    {
        const int count = 160;
        int below = 0,
            behind = 0,
            left = 0,
            right = 0;
        for (int i = 0; i < count; i++)
        {
            var p = LoadingLooks.StarPoint(i, count);
            Assert.InRange(p.Length(), 1f - Eps, 1f + Eps);
            if (p.Y < -0.5f)
                below++;
            if (p.Z < -0.5f)
                behind++;
            if (p.X < -0.5f)
                left++;
            if (p.X > 0.5f)
                right++;
        }
        // A cap past 60 degrees off an axis holds a quarter of the sphere: each must hold about that share.
        foreach (var n in new[] { below, behind, left, right })
            Assert.InRange(n, count / 5, count / 3);
    }

    [Fact]
    public void StarPoint_NoTwoStarsClump()
    {
        const int count = 160;
        var points = new System.Numerics.Vector3[count];
        for (int i = 0; i < count; i++)
            points[i] = LoadingLooks.StarPoint(i, count);
        // An even spread of 160 points is about 16 degrees apart; jitter may halve that, never collapse it.
        var minCos = MathF.Cos(6f * MathF.PI / 180f);
        for (int i = 0; i < count; i++)
        for (int j = i + 1; j < count; j++)
            Assert.True(
                System.Numerics.Vector3.Dot(points[i], points[j]) < minCos,
                $"stars {i} and {j} clump"
            );
    }

    [Fact]
    public void StarPoint_IsStable() =>
        Assert.Equal(LoadingLooks.StarPoint(7, 160), LoadingLooks.StarPoint(7, 160));

    [Fact]
    public void StarSize_StaysInItsRange()
    {
        for (int i = 0; i < 160; i++)
            Assert.InRange(LoadingLooks.StarSize(i), 0.5f - Eps, 1.2f + Eps);
    }

    [Theory]
    [InlineData(4f, -4f, 200f, -0.85f, 0.85f)]
    [InlineData(-3f, -5f, 90f, 1f, 1f)]
    [InlineData(2f, -6f, 0f, -1f, 1f)]
    public void LocalOffset_LandsOnTheSameParentOffset(
        float px,
        float py,
        float turn,
        float sx,
        float sy
    )
    {
        // The south land is a turned, mirrored copy: its shadow must still fall the way the original's does.
        var local = LoadingLooks.LocalOffset(new System.Numerics.Vector2(px, py), turn, sx, sy);
        var a = turn * MathF.PI / 180f;
        float x = local.X * sx,
            y = local.Y * sy;
        TestUtil.Near(px, x * MathF.Cos(a) - y * MathF.Sin(a));
        TestUtil.Near(py, x * MathF.Sin(a) + y * MathF.Cos(a));
    }

    [Fact]
    public void LocalOffset_IsZeroForAZeroScale() =>
        Assert.Equal(
            System.Numerics.Vector2.Zero,
            LoadingLooks.LocalOffset(new System.Numerics.Vector2(1f, 1f), 30f, 0f, 1f)
        );

    [Fact]
    public void ExtraLand_EveryPatchLandsOnTheGlobe()
    {
        foreach (var p in LoadingLooks.ExtraLand)
        {
            var land = LoadingLooks.LandPoint(p.X, p.Y, p.TurnDeg, p.Scale);
            Assert.True(land.Length() < 0.95f, $"patch {p} lands at {land}");
            Assert.True(land.Y < 1f / 3f, $"patch {p} lands on the top the game already covers");
        }
    }

    [Fact]
    public void ExtraLand_WithTheGamesOwnLandCoversEveryThird()
    {
        // The game's land: 252 of 1000 units up, unturned, full size.
        var thirds = new HashSet<int>
        {
            LoadingLooks.LandThird(LoadingLooks.LandPoint(0f, 0.252f, 0f, 1f).Y),
        };
        foreach (var p in LoadingLooks.ExtraLand)
            thirds.Add(
                LoadingLooks.LandThird(LoadingLooks.LandPoint(p.X, p.Y, p.TurnDeg, p.Scale).Y)
            );
        Assert.Equal(new HashSet<int> { -1, 0, 1 }, thirds);
    }

    [Fact]
    public void ExtraLand_PatchesDiffer()
    {
        // No two patches share a turn, and both mirror ways and both sides are used: none reads as a copy.
        var turns = new HashSet<float>();
        foreach (var p in LoadingLooks.ExtraLand)
            Assert.True(turns.Add(p.TurnDeg));
        Assert.Contains(LoadingLooks.ExtraLand, p => p.FlipMirror);
        Assert.Contains(LoadingLooks.ExtraLand, p => !p.FlipMirror);
        Assert.Contains(LoadingLooks.ExtraLand, p => p.X < 0f);
        Assert.Contains(LoadingLooks.ExtraLand, p => p.X > 0f);
    }

    [Theory]
    [InlineData(0.5f, 1)]
    [InlineData(0f, 0)]
    [InlineData(-0.5f, -1)]
    public void LandThird_SplitsTheGlobeInThree(float y, int third) =>
        Assert.Equal(third, LoadingLooks.LandThird(y));
}
