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

    // The card's side, from the room each side leaves and the card's full width.
    [Fact]
    public void Right_WhenTheFullCardFitsThere() =>
        Assert.True(VRTabColumn.CardSide(0.6f, 0.9f, 0.5f));

    [Fact]
    public void Left_WhenTheRightIsShortAndTheLeftHasMore() =>
        Assert.False(VRTabColumn.CardSide(0.2f, 0.4f, 0.5f));

    [Fact]
    public void Right_WhenNeitherSideFitsButTheRightHasMore() =>
        Assert.True(VRTabColumn.CardSide(0.3f, 0.2f, 0.5f));

    [Fact]
    public void Right_OnATie() => Assert.True(VRTabColumn.CardSide(0.2f, 0.2f, 0.5f));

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
        var far = Inner + Right * room;
        Assert.Equal(
            VRTabColumn.CardComfortDegrees,
            MathF.Atan2(far.X, far.Z) * 180f / MathF.PI,
            2
        );
    }

    [Fact]
    public void CardRoom_FromTwoViews_IsTheLesser()
    {
        // Picked with the head 20 deg toward the card, it must still end inside 40 deg once the head is back on the
        // menu (#316 b54: 0.04 past the right eye).
        float turned = VRTabColumn.CardRoom(Eye, At(20f), Inner, Right);
        float home = VRTabColumn.CardRoom(Eye, Ahead, Inner, Right);
        Assert.True(turned > home);
        Assert.Equal(home, VRTabColumn.CardRoom(Eye, At(20f), Ahead, Inner, Right));
        Assert.Equal(home, VRTabColumn.CardRoom(Eye, Ahead, At(20f), Inner, Right));
    }

    [Fact]
    public void CardRoom_FromTwoViews_TurnedAway_IsTheHeadsRoom() =>
        Assert.Equal(
            VRTabColumn.CardRoom(Eye, At(-20f), Inner, Right),
            VRTabColumn.CardRoom(Eye, At(-20f), Ahead, Inner, Right)
        );

    [Fact]
    public void CardRoom_OnAMenuTiltedBack_EndsItsNearerCornerAtTheComfortAngle()
    {
        // The menu leans back 8 deg (#316 b55): the card's bottom, 0.4 m under its row, is nearer the eye than the
        // row's line, so a card fitted on that line reached 44.4 deg there.
        float tilt = 8f * MathF.PI / 180f;
        var up = new System.Numerics.Vector3(0f, MathF.Cos(tilt), MathF.Sin(tilt));
        float line = VRTabColumn.CardRoom(Eye, Ahead, Inner, Right);
        float room = VRTabColumn.CardRoom(Eye, Ahead, Ahead, Inner, Right, up, -0.4f, 0.1f);
        Assert.True(room < line);
        var bottom = Inner + up * -0.4f + Right * room;
        var top = Inner + up * 0.1f + Right * room;
        Assert.Equal(
            VRTabColumn.CardComfortDegrees,
            MathF.Atan2(bottom.X, bottom.Z) * 180f / MathF.PI,
            2
        );
        Assert.True(MathF.Atan2(top.X, top.Z) * 180f / MathF.PI < VRTabColumn.CardComfortDegrees);
    }

    [Fact]
    public void CardRoom_OnAnUprightMenu_IsTheRowLinesRoom() =>
        Assert.Equal(
            VRTabColumn.CardRoom(Eye, Ahead, Inner, Right),
            VRTabColumn.CardRoom(
                Eye,
                Ahead,
                Ahead,
                Inner,
                Right,
                System.Numerics.Vector3.UnitY,
                -0.4f,
                0.1f
            ),
            4
        );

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
    // b54's pause menu settings page in its rows' area units (area top 458): the tab buttons and names across
    // x -681..681 at y 475..525, the title at x -1010..-746 y 466..531, Back at x -1013..-863 y 391..468.
    const float AreaTop = 458f;
    static readonly (float Left, float Right, float Bottom, float Top)[] Header =
    [
        (-681f, 681f, 475f, 525f),
        (-1010f, -746f, 466f, 531f),
        (-1013f, -863f, 391f, 468f),
    ];

    [Fact]
    public void RightCard_ClearsOnlyTheTabs() =>
        // b54's right card spanned x 420..957: only the tab row is above it, so Back does not lower it.
        Assert.Equal(467f, VRTabColumn.CardCeiling(AreaTop, Header, 420f, 957f, 8f));

    [Fact]
    public void LeftCard_ClearsBackAndTheTitle() =>
        Assert.Equal(383f, VRTabColumn.CardCeiling(AreaTop, Header, -1440f, -705f, 8f));

    [Fact]
    public void Ceiling_SkipsWhatStaysInsideTheRowsArea() =>
        // A scrollbar beside the rows reaches no higher than their top: not header.
        Assert.Equal(
            467f,
            VRTabColumn.CardCeiling(
                AreaTop,
                [(-681f, 681f, 475f, 525f), (690f, 720f, -458f, 458f)],
                420f,
                957f,
                8f
            )
        );

    [Fact]
    public void Ceiling_IsUnboundedWithNothingAboveTheCard()
    {
        Assert.True(float.IsPositiveInfinity(VRTabColumn.CardCeiling(AreaTop, [], 420f, 957f, 8f)));
        Assert.True(
            float.IsPositiveInfinity(VRTabColumn.CardCeiling(AreaTop, Header, 700f, 957f, 8f))
        );
    }

    [Fact]
    public void FirstRowsCard_DropsUnderTheHeader()
    {
        // The first row centred at 428, a card reaching 160 above its centre: b53 centred it there, over the header.
        float ceiling = VRTabColumn.CardCeiling(AreaTop, Header, 420f, 957f, 8f);
        float centre = VRTabColumn.CardCentre(428f, 160f, ceiling);
        Assert.Equal(ceiling, centre + 160f);
        Assert.True(centre < 428f);
    }

    [Fact]
    public void LowerRowsCard_StaysLevelWithItsRow() =>
        Assert.Equal(-400f, VRTabColumn.CardCentre(-400f, 160f, 467f));

    [Fact]
    public void NoHeader_KeepsTheCardLevelWithItsRow() =>
        Assert.Equal(428f, VRTabColumn.CardCentre(428f, 160f, float.PositiveInfinity));
}
