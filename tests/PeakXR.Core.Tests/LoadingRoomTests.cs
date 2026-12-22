namespace PeakXR.Core.Tests;

public class LoadingDestinationTests
{
    static readonly Rgba Black = new(0f, 0f, 0f, 1f);
    static readonly Rgba Cream = new(0.99f, 0.85f, 0.57f, 0.43f);

    // AscentData "Ascent 4" (resources.assets AscentData.ascents[6]).
    static readonly Rgba AscentRed = new(0.58f, 0.17f, 0.18f, 1f);

    [Fact]
    public void GreyScreenTakesTheDestinationColour()
    {
        Assert.Equal(
            LoadingPalette.FromKey(AscentRed),
            LoadingPalette.For(new[] { Black }, AscentRed)
        );
    }

    [Fact]
    public void ColourfulScreenWinsOverTheDestination()
    {
        Assert.Equal(
            LoadingPalette.FromKey(Cream),
            LoadingPalette.For(new[] { Black, Cream }, AscentRed)
        );
    }

    [Fact]
    public void GreyDestinationFallsBackToDefault()
    {
        var grey = new Rgba(0.24f, 0.25f, 0.24f, 1f);
        Assert.Equal(LoadingPalette.Default, LoadingPalette.For(new[] { Black }, grey));
        Assert.Equal(LoadingPalette.Default, LoadingPalette.For(new[] { Black }, null));
    }
}

public class LoadingLayoutTests
{
    const float Width = 1920f;

    static LoadingLayout Fit(float minX, float maxX, float minY, float maxY) =>
        LoadingLayout.Fit(minX, maxX, minY, maxY, Width, 2.4f, 3f, 1.6f);

    [Fact]
    public void SmallContentKeepsTheDefaultScaleAndSitsAtEyeHeight()
    {
        // LoadingScreenSimple: only the text, 1185x200 at y -300.
        var l = Fit(-592f, 592f, -400f, -200f);
        TestUtil.Near(2.4f / Width, l.MetersPerUnit);
        TestUtil.Near(1.6f, l.CenterHeight + -300f * l.MetersPerUnit);
    }

    [Fact]
    public void TallContentShrinksToTheComfortableViewAndStaysAboveTheFloor()
    {
        // LoadingScreen (plane): polar grid disc 3439 units across, centred 1054 units below the canvas centre.
        var l = Fit(-1720f, 1720f, -2774f, 666f);
        var bottom = l.CenterHeight + -2774f * l.MetersPerUnit;
        var top = l.CenterHeight + 666f * l.MetersPerUnit;
        Assert.True(l.MetersPerUnit < 2.4f / Width);
        Assert.True(bottom >= LoadingLayout.FloorMargin - 1e-4f, $"bottom {bottom}");
        var halfAngle = MathF.Atan((top - bottom) * 0.5f / 3f) * 180f / MathF.PI;
        Assert.True(halfAngle <= LoadingLayout.MaxHalfAngleV + 0.01f, $"half angle {halfAngle}");
        TestUtil.Near(bottom, l.ContentBottom);
    }

    static LoadingLayout Centered(LoadingLayout fit, float x, float y, float eye) =>
        fit.CenteredOn(x, y, -1720f, 1720f, -2774f, 666f, 3f, eye);

    [Fact]
    public void CenteredOnPutsThePointStraightAheadAtTheEye()
    {
        // The flight screen: the globe (orbit pivot) sits off the art's middle; it goes in front of the eye.
        var l = Centered(Fit(-1720f, 1720f, -2774f, 666f), 120f, -1800f, 1.45f);
        TestUtil.Near(1.45f, l.CenterHeight + -1800f * l.MetersPerUnit);
        TestUtil.Near(0f, l.CenterX + 120f * l.MetersPerUnit);
        TestUtil.Near(l.CenterHeight + -2774f * l.MetersPerUnit, l.ContentBottom);
    }

    [Fact]
    public void CenteredOnKeepsTheScaleWhenTheArtStillFits()
    {
        // Centred on its own middle, the fitted art needs no shrink.
        var fit = Fit(-1720f, 1720f, -2774f, 666f);
        TestUtil.Near(fit.MetersPerUnit, Centered(fit, 0f, -1054f, 1.6f).MetersPerUnit);
    }

    [Theory]
    [InlineData(-400f)]
    [InlineData(-2500f)]
    [InlineData(-1054f)]
    public void CenteredOnShrinksSoTheFarEdgeStaysInTheComfortableView(float y)
    {
        // Off the art's middle, one edge comes further from the eye: it must stay within the vertical half angle.
        var l = Centered(Fit(-1720f, 1720f, -2774f, 666f), 0f, y, 1.6f);
        var up = MathF.Atan((666f - y) * l.MetersPerUnit / 3f) * 180f / MathF.PI;
        var down = MathF.Atan((y + 2774f) * l.MetersPerUnit / 3f) * 180f / MathF.PI;
        Assert.True(up <= LoadingLayout.MaxHalfAngleV + 0.01f, $"top {up}");
        Assert.True(down <= LoadingLayout.MaxHalfAngleV + 0.01f, $"bottom {down}");
        Assert.True(
            MathF.Max(up, down) >= LoadingLayout.MaxHalfAngleV - 0.01f
                || l.MetersPerUnit >= 2.4f / Width - 1e-7f
        );
    }

    [Fact]
    public void CenteredOnShrinksForAnOffCentreSideToo()
    {
        var l = Fit(-1720f, 1720f, -2774f, 666f)
            .CenteredOn(1000f, -1054f, -1720f, 1720f, -2774f, 666f, 3f, 1.6f);
        var side = MathF.Atan(2720f * l.MetersPerUnit / 3f) * 180f / MathF.PI;
        Assert.True(side <= LoadingLayout.MaxHalfAngleH + 0.01f, $"side {side}");
    }

    [Fact]
    public void ContentIsNeverPushedBelowTheFloorMargin()
    {
        // A very low eye (seated on the floor): the art centred on it would dip under the margin.
        var l = LoadingLayout.Fit(-100f, 100f, -900f, -700f, Width, 2.4f, 3f, 0.3f);
        TestUtil.Near(LoadingLayout.FloorMargin, l.ContentBottom);
    }

    [Fact]
    public void WideContentShrinksToFitHorizontally()
    {
        var l = Fit(-6000f, 6000f, -10f, 10f);
        var halfAngle = MathF.Atan(6000f * l.MetersPerUnit / 3f) * 180f / MathF.PI;
        TestUtil.Near(LoadingLayout.MaxHalfAngleH, halfAngle, 0.01f);
    }

    [Fact]
    public void ArtOffTheCanvasCentreIsCentredInFrontOfTheEyes()
    {
        // Art drawn right of the canvas centre: the panel shifts left so the art's middle is straight ahead.
        var l = Fit(200f, 1000f, -100f, 100f);
        TestUtil.Near(-600f * l.MetersPerUnit, l.CenterX);
        TestUtil.Near(2.4f / Width, l.MetersPerUnit);
    }

    [Fact]
    public void LopsidedWideArtFitsByItsOwnWidth()
    {
        // 0..8000 is 8000 wide: centred, each half is 4000, not the 8000 a canvas-centred fit would see.
        var l = Fit(0f, 8000f, -10f, 10f);
        var halfAngle = MathF.Atan(4000f * l.MetersPerUnit / 3f) * 180f / MathF.PI;
        TestUtil.Near(LoadingLayout.MaxHalfAngleH, halfAngle, 0.01f);
    }

    [Fact]
    public void EmptyContentUsesTheDefaults()
    {
        var l = Fit(0f, 0f, 0f, 0f);
        TestUtil.Near(2.4f / Width, l.MetersPerUnit);
        TestUtil.Near(1.6f, l.CenterHeight);
    }
}

public class HoldToConfirmTests
{
    [Fact]
    public void FiresOnceAfterAFullHold()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.5f };
        Assert.False(h.Update(0.25f, held: true));
        TestUtil.Near(0.5f, h.Progress);
        Assert.True(h.Update(0.25f, held: true));
        Assert.False(h.Update(0.25f, held: true));
    }

    [Fact]
    public void ReleasingDrainsTheRing()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.5f };
        h.Update(0.25f, held: true);
        h.Update(0.1f, held: false);
        Assert.True(h.Progress < 0.5f);
        h.Update(1f, held: false);
        Assert.Equal(0f, h.Progress);
    }

    [Fact]
    public void AButtonAlreadyHeldWhenArmedDoesNotCount()
    {
        // The controller is often picked up with a finger on the trigger: only a fresh press counts.
        var h = new HoldToConfirm { HoldSeconds = 0.5f };
        h.Arm(held: true);
        Assert.False(h.Update(1f, held: true));
        Assert.Equal(0f, h.Progress);
        h.Update(0.1f, held: false);
        h.Update(0.3f, held: true);
        Assert.True(h.Update(0.3f, held: true));
    }
}

public class LoadingRingTests
{
    static readonly LoadingLayout Art = new(0.001f, 1.6f, 1.5f);

    [Fact]
    public void OldSizedRing_SitsWhereTheOldOneDid()
    {
        Assert.Equal(1.4f, Art.RingCenter(0.12f), 4);
        Assert.Equal(0.15f, new LoadingLayout(0.001f, 0.4f, 0.1f).RingCenter(0.12f), 4);
    }

    [Theory]
    [InlineData(0.12f)]
    [InlineData(0.42f)]
    public void Ring_StaysUnderTheArt(float size) =>
        Assert.True(Art.RingCenter(size) + size * 0.5f <= Art.ContentBottom - 0.04f + 1e-4f);

    [Fact]
    public void BigRing_StaysClearOfTheFloor()
    {
        var low = new LoadingLayout(0.001f, 0.6f, 0.3f);
        Assert.True(low.RingCenter(0.42f) - 0.21f >= 0.09f - 1e-4f);
    }

    static float RingSize(float distance) =>
        2f * distance * MathF.Tan(LoadingLayout.RingDegrees * 0.5f * MathF.PI / 180f);

    static LoadingLayout UnderLogo(float eye, float distance) =>
        new(0.001f, eye, LoadingLayout.UnderEye(eye, LoadingLayout.SplashLogoDegrees, distance));

    [Fact]
    public void SplashLogo_CoversTheMeasuredRestingLogo() =>
        // vr.05c on 2026-12-02: the resting LandCrab rect ends 18.8 deg under the eye.
        Assert.True(LoadingLayout.SplashLogoDegrees >= 18.8f);

    [Theory]
    [InlineData(1.7f)]
    [InlineData(1.6f)]
    [InlineData(1.2f)]
    public void SplashRing_SitsUnderTheLogoAndOverTheFloor(float eye)
    {
        var size = RingSize(LoadingLayout.SplashRingDistance);
        var layout = UnderLogo(eye, LoadingLayout.SplashRingDistance);
        var centre = layout.RingCenter(size);
        Assert.True(centre + size * 0.5f <= layout.ContentBottom + 1e-4f);
        Assert.True(centre - size * 0.5f >= 0.09f - 1e-4f);
    }

    [Fact]
    public void SplashRing_AtThePanelDistance_WouldCoverTheLogoForASeatedEye()
    {
        const float panel = 2.95f;
        var size = RingSize(panel);
        var layout = UnderLogo(1.2f, panel);
        Assert.True(layout.RingCenter(size) + size * 0.5f > layout.ContentBottom);
    }

    [Theory]
    [InlineData(0.5f)] // lying down
    [InlineData(1f)]
    [InlineData(1.15f)] // seated
    [InlineData(1.6f)]
    public void ProgressRing_FitsUnderAFullScreen_AtAnyEyeHeight(float eye)
    {
        var size = RingSize(2.95f);
        // Art that fills a 16:9 canvas.
        var layout = LoadingLayout.Fit(-960f, 960f, -540f, 540f, 1920f, 2.4f, 3f, eye);
        Assert.True(layout.RingCenter(size) + size * 0.5f <= layout.ContentBottom + 1e-4f);
    }

    [Fact]
    public void UnderEye_AtTheEyesLevel_IsTheEye() =>
        Assert.Equal(1.6f, LoadingLayout.UnderEye(1.6f, 0f, 1.5f), 4);

    [Fact]
    public void ProgressRing_ReadsAtThePanelDistance()
    {
        // HEAD drew a 0.12 m ring at ~2.95 m: 2.3 deg, about 12 px in the eye shot. The floor is over three times that.
        Assert.True(LoadingLayout.RingDegrees >= 7f);
        Assert.True(LoadingLayout.RingDegrees <= 10f);
    }
}

public class LoadingRingProfileTests
{
    const float Texel = 2f / 256;

    [Fact]
    public void Band_IsSolidInTheMiddle_AndClearInsideAndAtTheTextureEdge()
    {
        var middle = (LoadingLayout.RingInner + LoadingLayout.RingOuter) * 0.5f;
        Assert.Equal(1f, LoadingLayout.RingAlpha(middle, Texel));
        Assert.Equal(0f, LoadingLayout.RingAlpha(0f, Texel));
        Assert.Equal(0f, LoadingLayout.RingAlpha(1f, Texel));
    }

    // Half alpha at both edges keeps the drawn band as thick as the game's.
    [Theory]
    [InlineData(LoadingLayout.RingInner)]
    [InlineData(LoadingLayout.RingOuter)]
    public void Band_IsHalfClearAtItsEdges(float edge) =>
        Assert.Equal(0.5f, LoadingLayout.RingAlpha(edge, Texel), 3);

    // The game's sprite fades over 0.44 degrees, which read as blurred in the headset (#434).
    [Fact]
    public void OuterEdge_IsSharpFromTheEye()
    {
        const float step = 0.0001f;
        var fading = 0;
        for (var d = LoadingLayout.RingOuter - 0.1f; d < 1f; d += step)
            if (LoadingLayout.RingAlpha(d, Texel) is > 0.1f and < 0.9f)
                fading++;
        Assert.InRange(fading * step * LoadingLayout.RingDegrees * 0.5f, 0.001f, 0.05f);
    }
}
