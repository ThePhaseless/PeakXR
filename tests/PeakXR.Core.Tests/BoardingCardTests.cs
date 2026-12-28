namespace PeakXR.Core.Tests;

/// <summary>#275: the boarding pass held as a card, pushed into the kiosk's card pad to board.</summary>
public class BoardingCardTests
{
    const float Eps = 1e-4f;

    static void Near(Vector3 expected, Vector3 actual, float tolerance = Eps) =>
        Assert.True(
            Vector3.Distance(expected, actual) <= tolerance,
            $"expected {expected}, got {actual}"
        );

    [Fact]
    public void MeshMatches_TheMeasuredKiosk()
    {
        Assert.True(BoardingCard.MeshMatches(BoardingCard.MeshMin, BoardingCard.MeshMax));
        Assert.True(
            BoardingCard.MeshMatches(
                BoardingCard.MeshMin + new Vector3(0.015f, 0f, 0f),
                BoardingCard.MeshMax
            )
        );
    }

    [Fact]
    public void MeshMatches_FailsWhenOneAxisMoved()
    {
        Assert.False(
            BoardingCard.MeshMatches(
                BoardingCard.MeshMin,
                BoardingCard.MeshMax + new Vector3(0f, 0f, 0.03f)
            )
        );
        Assert.False(
            BoardingCard.MeshMatches(
                BoardingCard.MeshMin - new Vector3(0f, 0.03f, 0f),
                BoardingCard.MeshMax
            )
        );
    }

    /// <summary>Sanity check of the measurement, not of a product function: with the kiosk's scene rotation and scale
    /// (level3 AirportGateKiosk) mesh +Z is world up, so the slot opens upward and sits on the counter pad.</summary>
    [Fact]
    public void MeasuredKioskRotation_PutsMeshUpAtWorldUp()
    {
        var kiosk = new Quaternion(-0.70710677f, 0f, 0f, 0.70710677f);
        const float scale = 1.096f;
        Near(new Vector3(0f, 1f, 0f), UnityQuat.Rotate(kiosk, BoardingCard.SlotOutLocal));
        var slot = UnityQuat.Rotate(kiosk, BoardingCard.SlotLocal * scale);
        Near(new Vector3(0.1096f, 0.0274f, 0f), slot, 1e-3f);
    }

    static readonly Vector2 Half = new(0.17f, 0.065f);

    [Fact]
    public void NearestOnCard_InsideIsTheProjection()
    {
        var centre = new Vector3(1f, 2f, 3f);
        var p = centre + new Vector3(0.05f, -0.02f, 0.3f);
        Near(
            centre + new Vector3(0.05f, -0.02f, 0f),
            BoardingCard.NearestOnCard(p, centre, Quaternion.Identity, Half)
        );
    }

    [Fact]
    public void NearestOnCard_OutsideClampsToEdgeAndCorner()
    {
        var c = Vector3.Zero;
        Near(
            new Vector3(0.17f, 0.01f, 0f),
            BoardingCard.NearestOnCard(
                new Vector3(0.5f, 0.01f, -0.2f),
                c,
                Quaternion.Identity,
                Half
            )
        );
        Near(
            new Vector3(-0.17f, 0.065f, 0f),
            BoardingCard.NearestOnCard(new Vector3(-0.4f, 0.3f, 0.1f), c, Quaternion.Identity, Half)
        );
    }

    [Fact]
    public void NearestOnCard_FollowsTheCardRotation()
    {
        // Turned 90 degrees about Y: card +X is world -Z.
        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var nearest = BoardingCard.NearestOnCard(new Vector3(0f, 0f, -1f), Vector3.Zero, rot, Half);
        Near(UnityQuat.Rotate(rot, new Vector3(0.17f, 0f, 0f)), nearest);
    }

    static readonly Vector3 Up = new(0f, 1f, 0f);

    static Vector3 At(float degreesFromUp) =>
        new(
            MathF.Sin(degreesFromUp * MathF.PI / 180f),
            MathF.Cos(degreesFromUp * MathF.PI / 180f),
            0f
        );

    [Fact]
    public void FromFront_AboveAndWithinTheCone()
    {
        Assert.True(BoardingCard.FromFront(At(0f) * 0.2f, Vector3.Zero, Up));
        Assert.True(BoardingCard.FromFront(At(60f) * 0.2f, Vector3.Zero, Up));
    }

    [Fact]
    public void FromFront_NotFromTheSideOrBelow()
    {
        Assert.False(BoardingCard.FromFront(At(80f) * 0.2f, Vector3.Zero, Up));
        Assert.False(BoardingCard.FromFront(new Vector3(0f, -0.2f, 0f), Vector3.Zero, Up));
    }

    const float R = BoardingCard.Radius;
    const float Arm = BoardingCard.ArmDistance;

    [Fact]
    public void Insert_NeverFiresBeforeArming()
    {
        var latch = new CardInsert();
        Assert.False(latch.Armed);
        for (int i = 0; i < 10; i++)
            Assert.False(latch.Update(0f, true, R, Arm));
    }

    [Fact]
    public void Insert_FiresOncePerEntry()
    {
        var latch = new CardInsert();
        Assert.False(latch.Update(0.3f, true, R, Arm));
        Assert.True(latch.Armed);
        Assert.False(latch.Update(0.15f, true, R, Arm));
        Assert.True(latch.Update(0.05f, true, R, Arm));
        Assert.False(latch.Armed);
        Assert.False(latch.Update(0.02f, true, R, Arm));
        Assert.False(latch.Update(0.2f, true, R, Arm));
        Assert.False(latch.Update(0.05f, true, R, Arm));
    }

    // The refusal path: no Spend, so the card re-arms once it leaves.
    [Fact]
    public void Insert_RearmsAfterLeaving()
    {
        var latch = new CardInsert();
        latch.Update(0.3f, true, R, Arm);
        Assert.True(latch.Update(0.05f, true, R, Arm));
        latch.Update(0.3f, true, R, Arm);
        Assert.True(latch.Armed);
        Assert.True(latch.Update(0.08f, true, R, Arm));
    }

    [Fact]
    public void Insert_SpentStaysDisarmedUntilReset()
    {
        var latch = new CardInsert();
        latch.Update(0.3f, true, R, Arm);
        Assert.True(latch.Update(0.05f, true, R, Arm));
        Assert.False(latch.Spent);
        latch.Spend();
        Assert.True(latch.Spent);
        for (int i = 0; i < 2; i++)
        {
            Assert.False(latch.Update(0.3f, true, R, Arm));
            Assert.False(latch.Armed);
            Assert.False(latch.Update(0.05f, true, R, Arm));
        }
        latch.Reset();
        Assert.False(latch.Spent);
        latch.Update(0.3f, true, R, Arm);
        Assert.True(latch.Armed);
        Assert.True(latch.Update(0.05f, true, R, Arm));
    }

    [Fact]
    public void Insert_NotFromBehindTheCone()
    {
        var latch = new CardInsert();
        latch.Update(0.3f, true, R, Arm);
        Assert.False(latch.Update(0.05f, false, R, Arm));
        Assert.True(latch.Armed);
    }

    [Fact]
    public void Insert_ResetDisarms()
    {
        var latch = new CardInsert();
        latch.Update(0.3f, true, R, Arm);
        latch.Reset();
        Assert.False(latch.Armed);
        Assert.False(latch.Update(0.05f, true, R, Arm));
    }

    /// <summary>The hint at the pad came up from across the room, long before the card was on its way there. It shows
    /// while the card is near, and before the push can count.</summary>
    [Fact]
    public void Mark_ShowsOnlyNearTheSlot() =>
        Assert.InRange(BoardingCard.MarkDistance, BoardingCard.ArmDistance, 0.6f);

    // PickHand(opener, last, offHand, laserFixed, leftBusy, rightBusy); 0 is left, 1 right, -1 none.
    [Fact]
    public void PickHand_TheOpenerWhenFree() =>
        Assert.Equal(1, BoardingCard.PickHand(1, 0, 0, -1, false, false));

    [Fact]
    public void PickHand_TheOtherHandWhenTheOpenerIsBusy() =>
        Assert.Equal(0, BoardingCard.PickHand(1, -1, 0, -1, false, true));

    [Fact]
    public void PickHand_NoneWhenBothBusy() =>
        Assert.Equal(-1, BoardingCard.PickHand(0, 1, 0, -1, true, true));

    [Fact]
    public void PickHand_NoOpener_LastThenOffHand()
    {
        Assert.Equal(1, BoardingCard.PickHand(-1, 1, 0, -1, false, false));
        Assert.Equal(0, BoardingCard.PickHand(-1, -1, 0, -1, false, false));
        Assert.Equal(1, BoardingCard.PickHand(-1, -1, 1, -1, false, false));
    }

    [Fact]
    public void PickHand_LastBusy_TheFreeOne() =>
        Assert.Equal(0, BoardingCard.PickHand(-1, 1, 1, -1, false, true));

    [Fact]
    public void PickHand_FixedLaserHandNeverTakesTheCard()
    {
        Assert.Equal(0, BoardingCard.PickHand(1, -1, 0, 1, false, false));
        Assert.Equal(-1, BoardingCard.PickHand(1, -1, 0, 1, true, false));
        Assert.Equal(1, BoardingCard.PickHand(-1, -1, 0, 0, false, false));
    }

    [Fact]
    public void PickHand_LastUsedLaserLeavesTheRuleAlone()
    {
        Assert.Equal(1, BoardingCard.PickHand(1, -1, 0, -1, false, false));
        Assert.Equal(0, BoardingCard.PickHand(0, -1, 1, -1, false, false));
    }

    [Fact]
    public void HalfSize_KeepsThePassAspect()
    {
        var half = BoardingCard.HalfSize(0.34f, 1300f, 500f);
        Assert.Equal(0.17f, half.X, 5);
        Assert.Equal(0.17f * 500f / 1300f, half.Y, 5);
    }

    /// <summary>The pass's body text, posed through the real edge hold, in degrees from the eye.</summary>
    static float BodyDegrees(float width, bool left = false)
    {
        var eye = Vector3.Zero;
        var hand = new Vector3(0f, -0.35f, 0.35f);
        var half = BoardingCard.HalfSize(
            width,
            BoardingCard.PassUnitsWide,
            BoardingCard.PassUnitsHigh
        );
        BookPose.ComputeHeld(
            hand,
            eye,
            new Vector3(0f, 0f, 1f),
            left,
            BookHold.Edge,
            half,
            0f,
            out var pos,
            out _,
            out float scale,
            edgeGap: BoardingCard.EdgeGap,
            wrist: 0f,
            edgeDrop: BoardingCard.EdgeDrop
        );
        float em = BoardingCard.BodyEmUnits * width * scale / BoardingCard.PassUnitsWide;
        return ReadableText.Degrees(em, Vector3.Distance(pos, eye));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultWidth_BodyTextMeetsTheMenuFloorAtArmsLength(bool left) =>
        Assert.True(BodyDegrees(BoardingCard.DefaultWidth, left) >= ReadableText.MinMenuDegrees);

    /// <summary>Why the card is not ticket-sized: at 0.25 m the body text drops under the menu floor.</summary>
    [Fact]
    public void TicketWidth_BodyTextFallsUnderTheMenuFloor() =>
        Assert.True(BodyDegrees(0.25f) < ReadableText.MinMenuDegrees);

    /// <summary>The drawn wrist and forearm are a tube 0.2 units across (<see cref="BoardingCard.EdgeGap"/>). With the
    /// hand on its controller, held out to read as in vr.623, the tube hides none of the card from the eye, in either
    /// hand, at the world scales Auto gives. At the books' gap it hid the end with START on it (#360).</summary>
    [Theory]
    [InlineData(false, 0.97f)]
    [InlineData(true, 0.97f)]
    [InlineData(false, 1.10f)]
    [InlineData(true, 1.10f)]
    public void AtTheReadPoseTheDrawnForearmHidesNoneOfTheCard(bool left, float worldScale)
    {
        float rig = WorldScale.RigScale(worldScale);
        Assert.Equal(0, HiddenByForearm(left, rig, BoardingCard.EdgeGap / rig));
        Assert.True(HiddenByForearm(left, rig, BookPose.OpenEdgeGap) > 10);
    }

    /// <summary>The drawn wrist's cuff hangs under the hand, and as the forearm swings in under the card (the body turned
    /// toward the card hand) it hid the lower end of the held edge: 1 to 7 of 525 samples at world scale 1.10, all under
    /// the hand's height (#360). Held by its bottom corner, the whole card stands above the hand.</summary>
    [Theory]
    [InlineData(false, 0.97f)]
    [InlineData(true, 0.97f)]
    [InlineData(false, 1.10f)]
    [InlineData(true, 1.10f)]
    public void AtTheReadPoseTheCardStandsAboveTheHand(bool left, float worldScale)
    {
        float rig = WorldScale.RigScale(worldScale);
        var hold = ReadHold(
            left,
            rig,
            BoardingCard.EdgeGap / rig,
            out var centre,
            out var turn,
            out var half,
            out float scale
        );
        var up = UnityQuat.Rotate(turn, Vector3.UnitY);
        float bottom = Vector3.Dot(centre - hold, up) - half.Y * scale;
        Assert.True(bottom >= -1e-4f, $"the card's bottom edge is {-bottom:0.000} below the hand");
    }

    /// <summary>The hold point and the card posed from it as vr.623 holds it out to read.</summary>
    static Vector3 ReadHold(
        bool left,
        float rig,
        float edgeGap,
        out Vector3 centre,
        out Quaternion turn,
        out Vector2 half,
        out float scale
    )
    {
        float side = left ? -1f : 1f;
        var away = new Vector3(side * 0.1f, -0.35f, 0.35f) * rig;
        var fingers = Vector3.Normalize(away);
        var hold = BookPose.HoldPoint(away, away - fingers * 0.07f, rig);
        half = BoardingCard.HalfSize(
            BoardingCard.DefaultWidth,
            BoardingCard.PassUnitsWide,
            BoardingCard.PassUnitsHigh
        );
        BookPose.ComputeHeld(
            hold,
            Vector3.Zero,
            Vector3.UnitZ,
            left,
            BookHold.Edge,
            half,
            0f,
            out centre,
            out turn,
            out scale,
            rig,
            edgeGap,
            wrist: 0f,
            edgeDrop: BoardingCard.EdgeDrop
        );
        return hold;
    }

    static int HiddenByForearm(bool left, float rig, float edgeGap)
    {
        float side = left ? -1f : 1f;
        ReadHold(left, rig, edgeGap, out var centre, out var turn, out var half, out float scale);
        var away = new Vector3(side * 0.1f, -0.35f, 0.35f) * rig;
        var bone = away - Vector3.Normalize(away) * 0.07f;
        Vector3 Corner(float x, float y) =>
            centre + UnityQuat.Rotate(turn, new Vector3(x * half.X, y * half.Y, 0f) * scale);
        // The forearm runs back to an elbow out at the side, below and behind the wrist.
        var elbow = bone + new Vector3(side * 0.2f, -0.13f, -0.21f);
        var tube = new PageCapsule(bone, elbow, 0.1f, Rim: false);
        return PageCover
            .Measure(
                Vector3.Zero,
                Corner(-1f, -1f),
                Corner(-1f, 1f),
                Corner(1f, 1f),
                Corner(1f, -1f),
                left,
                [tube],
                1,
                [],
                0
            )
            .Covered;
    }
}
