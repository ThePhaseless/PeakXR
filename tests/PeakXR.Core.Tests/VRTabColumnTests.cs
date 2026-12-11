namespace PeakXR.Core.Tests;

public class VRTabColumnTests
{
    [Fact]
    public void Width_30DegreesAt1p5m_IsAbout0p8m()
    {
        // 0.001 m per canvas pixel: 2 * 1.5 * tan(15 deg) = 0.804 m = 804 px.
        Assert.Equal(804f, VRTabColumn.Width(30f, 1.5f, 0.001f), 0);
    }

    [Fact]
    public void Width_ScalesWithDistance() =>
        Assert.True(VRTabColumn.Width(30f, 3f, 0.001f) > VRTabColumn.Width(30f, 1.5f, 0.001f));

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
    public void TextScale_NeverShrinksLargeText() =>
        Assert.Equal(1f, VRTabColumn.TextScale(60f, 1.5f, 0.001f));

    [Fact]
    public void RailYaw_TurnsTheOuterEdgeTowardTheEye()
    {
        // Canvas forward points away from the eye; a left rail hinged on its right edge turns by a negative yaw.
        Assert.Equal(-18f, VRTabColumn.RailYaw(left: true));
        Assert.Equal(18f, VRTabColumn.RailYaw(left: false));
        Assert.InRange(VRTabColumn.RailDegrees, 15f, 20f);
    }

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

public class PreviewCardSideTests
{
    static readonly System.Numerics.Vector3 Eye = System.Numerics.Vector3.Zero;
    static readonly System.Numerics.Vector3 Ahead = new(0f, 0f, 1f);

    static System.Numerics.Vector3 At(float degrees) =>
        new(MathF.Sin(degrees * MathF.PI / 180f), 0f, MathF.Cos(degrees * MathF.PI / 180f));

    [Fact]
    public void Right_WhileItsFarEdgeIsComfortable() =>
        Assert.True(VRTabColumn.CardOnRight(Eye, Ahead, At(30f), At(-10f)));

    [Fact]
    public void Left_WhenTheRightRunsOutOfViewAndTheLeftHasRoom() =>
        Assert.False(VRTabColumn.CardOnRight(Eye, Ahead, At(55f), At(-35f)));

    [Fact]
    public void Right_WhenNeitherSideIsComfortableButItIsNearer() =>
        Assert.True(VRTabColumn.CardOnRight(Eye, Ahead, At(50f), At(-60f)));

    [Fact]
    public void HeightDoesNotCount() =>
        Assert.True(
            VRTabColumn.CardOnRight(
                Eye,
                Ahead,
                At(30f) + new System.Numerics.Vector3(0f, -2f, 0f),
                At(-20f)
            )
        );

    // b52: the menu 1.65 m ahead, the rail and the 30 deg column centred together, so the column's right edge and
    // the card's inner edge 0.04 m past it sit about 0.73 m right of the view's centre line.
    const float D = 1.65f;
    static readonly System.Numerics.Vector3 Right = new(1f, 0f, 0f);
    static readonly System.Numerics.Vector3 Inner = new(0.73f, 0f, D);

    [Fact]
    public void CardRoom_EndsTheCardAtTheComfortAngle()
    {
        float room = VRTabColumn.CardRoom(Eye, Ahead, Inner, Right);
        // tan(40 deg) * 1.65 - 0.73.
        Assert.Equal(0.6545f, room, 3);
        Assert.True(VRTabColumn.CardOnRight(Eye, Ahead, Inner + Right * room, At(-1f)));
    }

    [Fact]
    public void CardRoom_WasLessThanB52sCard() =>
        // 760 units at 0.00173 m: 1.31 m, about 51 deg at its far edge, past the left eye's view.
        Assert.True(760f * 0.00173f > VRTabColumn.CardRoom(Eye, Ahead, Inner, Right));

    [Fact]
    public void CardRoom_GrowsWhenTheHeadTurnsTowardTheCard() =>
        Assert.True(
            VRTabColumn.CardRoom(Eye, At(15f), Inner, Right)
                > VRTabColumn.CardRoom(Eye, Ahead, Inner, Right)
        );

    [Fact]
    public void CardRoom_IsTheSameOnTheLeft() =>
        Assert.Equal(
            VRTabColumn.CardRoom(Eye, Ahead, Inner, Right),
            VRTabColumn.CardRoom(Eye, Ahead, new System.Numerics.Vector3(-0.73f, 0f, D), -Right),
            4
        );

    [Fact]
    public void CardRoom_IsNoneWhenTheInnerEdgeIsAlreadyPastIt() =>
        Assert.Equal(
            0f,
            VRTabColumn.CardRoom(Eye, Ahead, new System.Numerics.Vector3(2f, 0f, D), Right)
        );

    [Fact]
    public void CardRoom_IsUnboundedWhenTheCardNeverReachesTheAngle() =>
        // A plane turned toward the eye: its outward direction stays within 40 deg of the view.
        Assert.True(float.IsPositiveInfinity(VRTabColumn.CardRoom(Eye, Ahead, Inner, At(30f))));
}

public class PreviewCardHeightTests
{
    // b53's settings page in its rows' area units: the rows from y 0 down, the tab names at 10..40, Back at -12..14
    // (level with the first row's top), the title at 20..50.
    const float AreaTop = 0f;
    static readonly (float Bottom, float Top)[] Header = [(10f, 40f), (-12f, 14f), (20f, 50f)];

    [Fact]
    public void Ceiling_IsUnderTheLowestHeaderItem() =>
        Assert.Equal(-20f, VRTabColumn.CardCeiling(AreaTop, Header, 8f));

    [Fact]
    public void Ceiling_SkipsWhatStaysInsideTheRowsArea() =>
        // A scrollbar beside the rows reaches no higher than their top: not header.
        Assert.Equal(2f, VRTabColumn.CardCeiling(AreaTop, [(10f, 40f), (-600f, 0f)], 8f));

    [Fact]
    public void Ceiling_IsUnboundedWithNoHeader() =>
        Assert.True(float.IsPositiveInfinity(VRTabColumn.CardCeiling(AreaTop, [], 8f)));

    [Fact]
    public void FirstRowsCard_DropsUnderTheHeader()
    {
        // The first row centred at -30, a card reaching 160 above its centre: b53 centred it there, over the header.
        float ceiling = VRTabColumn.CardCeiling(AreaTop, Header, 8f);
        float centre = VRTabColumn.CardCentre(-30f, 160f, ceiling);
        Assert.Equal(ceiling, centre + 160f);
        Assert.True(centre < -30f);
    }

    [Fact]
    public void LowerRowsCard_StaysLevelWithItsRow() =>
        Assert.Equal(-400f, VRTabColumn.CardCentre(-400f, 160f, -20f));

    [Fact]
    public void NoHeader_KeepsTheCardLevelWithItsRow() =>
        Assert.Equal(-30f, VRTabColumn.CardCentre(-30f, 160f, float.PositiveInfinity));
}
