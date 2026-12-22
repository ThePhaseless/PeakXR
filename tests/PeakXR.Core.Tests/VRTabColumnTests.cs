namespace PeakXR.Core.Tests;

public class VRTabColumnTests
{
    [Fact]
    public void TextScale_GrowsSmallTextToTheFloor()
    {
        // 24 px at 0.001 m/px is 0.92 deg at 1.5 m: scaled up to 1.3 deg.
        float s = VRTabColumn.TextScale(24f, 1.5f, 0.001f);
        Assert.True(s > 1.3f);
        Assert.Equal(ReadableText.MinDegrees, ReadableText.Degrees(24f * 0.001f * s, 1.5f), 2);
    }

    [Fact]
    public void FarDistance_IsThePanelCornerFromTheEye()
    {
        // A 0.6 x 0.8 m panel 1 m away: its corner is sqrt(1 + 0.09 + 0.16) m from the eye.
        Assert.Equal(1.118f, VRTabColumn.FarDistance(1f, 0.6f, 0.8f), 3);
        Assert.Equal(1f, VRTabColumn.FarDistance(1f, 0f, 0f));
    }

    [Fact]
    public void TextScaledAtTheFarCorner_MeetsTheFloorEverywhereOnThePanel()
    {
        // VR run 56: the rail's last chip, far below the centre, read 1.09 deg.
        float near = 0.9f,
            far = VRTabColumn.FarDistance(near, 0.5f, 0.45f);
        float s = VRTabColumn.TextScale(24f, far, 0.001f);
        Assert.True(ReadableText.Degrees(24f * 0.001f * s, far) >= ReadableText.MinDegrees - 0.01f);
        Assert.True(ReadableText.Degrees(24f * 0.001f * s, near) > ReadableText.MinDegrees);
    }

    [Fact]
    public void TextScale_OnTheDefaultMenu_MeetsTheFloorAtTheFarCorner()
    {
        // The settings page, 1693x990 px, as wide as UI.MenuWidth makes it.
        float d = PanelMath.DefaultMenuDistance;
        float mpp = PanelMath.MenuMetersPerPixel(1693f, 990f, PanelMath.DefaultMenuWidth, d);
        float far = VRTabColumn.FarDistance(d, 1693f * mpp, 990f * mpp);
        float s = VRTabColumn.TextScale(24f, far, mpp);
        Assert.InRange(s, 1.5f, 1.7f);
        Assert.Equal(ReadableText.MinDegrees, ReadableText.Degrees(24f * mpp * s, far), 2);
    }

    [Fact]
    public void TextScale_NeverShrinksLargeText() =>
        Assert.Equal(1f, VRTabColumn.TextScale(60f, 1.5f, 0.001f));

    [Theory]
    [InlineData(-50f, 1000f, 400f, 0f)]
    [InlineData(300f, 1000f, 400f, 300f)]
    [InlineData(900f, 1000f, 400f, 600f)]
    [InlineData(100f, 300f, 400f, 0f)] // all rows fit: no scroll
    public void ClampScroll(float offset, float content, float viewport, float expected) =>
        Assert.Equal(expected, VRTabColumn.ClampScroll(offset, content, viewport));

    [Fact]
    public void LastRowShows_AtTheEndOfTheScroll()
    {
        float content = 1000f,
            viewport = 400f;
        float end = VRTabColumn.ClampScroll(float.MaxValue, content, viewport);
        // The last row spans 940..1000 from the top of the rows.
        Assert.True(VRTabColumn.Shows(940f, 1000f, end, viewport));
        Assert.False(VRTabColumn.Shows(940f, 1000f, 0f, viewport));
    }
}
