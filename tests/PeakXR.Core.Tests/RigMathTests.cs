namespace PeakXR.Core.Tests;

public class RigMathTests
{
    [Fact]
    public void RotateYaw_MatchesUnityConvention()
    {
        // Unity: Quaternion.Euler(0, 90, 0) * forward = right.
        TestUtil.Near(
            new Vector3(1f, 0f, 0f),
            RigMath.RotateYaw(90f, new Vector3(0f, 0f, 1f)),
            1e-5f
        );
        TestUtil.Near(
            new Vector3(0f, 0f, -1f),
            RigMath.RotateYaw(90f, new Vector3(1f, 0f, 0f)),
            1e-5f
        );
        TestUtil.Near(
            new Vector3(0f, 2f, 0f),
            RigMath.RotateYaw(37f, new Vector3(0f, 2f, 0f)),
            1e-5f
        );
    }

    [Fact]
    public void OriginPosition_PutsCalibratedHeadOnTheAnchor()
    {
        var anchor = new Vector3(10f, 5f, -3f);
        var center = new Vector2(0.4f, -0.2f);
        const float yaw = 63f;
        const float eye = 1.7f;

        Vector3 origin = RigMath.OriginPosition(anchor, yaw, center, eye);

        // Tracking-space head standing on the calibrated spot at the calibrated eye height.
        Vector3 headWorld = origin + RigMath.RotateYaw(yaw, new Vector3(center.X, eye, center.Y));
        TestUtil.Near(anchor, headWorld, 1e-4f);
    }

    [Fact]
    public void RecenterYaw_AlignsHeadsetWithBody()
    {
        float yaw = RigMath.RecenterYaw(bodyYawDeg: 100f, hmdLocalYawDeg: 30f);
        TestUtil.Near(70f, yaw, 1e-4f);
        TestUtil.Near(-170f, RigMath.RecenterYaw(170f, -20f), 1e-4f);
    }

    [Fact]
    public void EyeHeight_FloorTracking_UsesCalibration()
    {
        TestUtil.Near(1.75f, RigMath.EyeHeight(true, HeightMode.Standing, 1.75f), 1e-5f);
        // Not tracked yet (zero height) falls back to the mode default.
        TestUtil.Near(
            HeightCalibration.DefaultStandingEyeHeight,
            RigMath.EyeHeight(true, HeightMode.Standing, 0f),
            1e-5f
        );
        TestUtil.Near(
            HeightCalibration.DefaultSeatedEyeHeight,
            RigMath.EyeHeight(true, HeightMode.Seated, float.NaN),
            1e-5f
        );
    }

    [Fact]
    public void EyeHeight_DeviceTracking_UsesHeadsetHeightAsIs()
    {
        // Device-relative tracking spaces start at the head, so whatever Y the headset reports is the eye.
        TestUtil.Near(0.02f, RigMath.EyeHeight(false, HeightMode.Standing, 0.02f), 1e-6f);
        TestUtil.Near(0f, RigMath.EyeHeight(false, HeightMode.Standing, float.NaN), 1e-6f);
    }

    [Fact]
    public void Follow_ConvergesAndRespectsMaxLag()
    {
        var target = new Vector3(10f, 0f, 0f);
        Vector3 p = RigMath.Follow(Vector3.Zero, target, 0.01f, 5f, 5f, 0.1f);
        // Clamped to within 0.1 m of the target.
        Assert.True(Vector3.Distance(p, target) <= 0.1f + 1e-5f);

        Vector3 q = new Vector3(9.95f, 0f, 0f);
        for (int i = 0; i < 200; i++)
            q = RigMath.Follow(q, target, 0.02f, 5f, 5f, 0.1f);
        TestUtil.Near(target, q, 1e-3f);
    }

    [Fact]
    public void Follow_SeparateVerticalRate()
    {
        var target = new Vector3(1f, 1f, 0f);
        Vector3 p = RigMath.Follow(Vector3.Zero, target, 0.1f, 1000f, 0f, 100f);
        TestUtil.Near(1f, p.X, 1e-4f);
        TestUtil.Near(0f, p.Y, 1e-6f);
    }

    [Fact]
    public void Follow_NegativeRateSnaps()
    {
        var target = new Vector3(3f, 4f, 5f);
        TestUtil.Near(target, RigMath.Follow(Vector3.Zero, target, 0.016f, -1f, -1f, 10f), 1e-6f);
    }

    [Fact]
    public void HeightOffset_MapsMeasuredEyeToAvatarEye()
    {
        // Standing at 1.80 m with floor tracking: tracking Y 1.80 must land on the avatar's eyes.
        float offset = RigMath.HeightOffset(true, HeightMode.Standing, 1.8f);
        TestUtil.Near(1.8f, RigMath.TrackedEyeHeight(offset), 1e-5f);
        TestUtil.Near(HeightCalibration.DefaultStandingEyeHeight - 1.8f, offset, 1e-5f);

        // Seated at 1.15 m: the seated head height maps to the avatar's standing eyes.
        TestUtil.Near(
            1.15f,
            RigMath.TrackedEyeHeight(RigMath.HeightOffset(true, HeightMode.Seated, 1.15f)),
            1e-5f
        );

        // Device-relative tracking: whatever the head reports at recenter is the eye.
        TestUtil.Near(
            0.03f,
            RigMath.TrackedEyeHeight(RigMath.HeightOffset(false, HeightMode.Standing, 0.03f)),
            1e-5f
        );
    }

    [Fact]
    public void ClearOfBody_LeavesAnEyeOutsideAlone()
    {
        var eye = new Vector3(0f, 2f, -3f);
        TestUtil.Near(
            eye,
            RigMath.ClearOfBody(eye, new Vector3(0f, 1.6f, 0f), new Vector3(0f, 1f, 0f)),
            1e-6f
        );
    }

    [Fact]
    public void ClearOfBody_PushesTheEyeOutOfTheHeadAlongItsOffset()
    {
        var head = new Vector3(0f, 1.6f, 0f);
        var torso = new Vector3(0f, 1f, 0f);
        // Following at the watched player's eyes: 10 cm behind their head centre.
        var p = RigMath.ClearOfBody(new Vector3(0f, 1.6f, -0.1f), head, torso);
        TestUtil.Near(RigMath.HeadClearance, Vector3.Distance(p, head), 1e-4f);
        Assert.True(p.Z < -0.1f);
        TestUtil.Near(1.6f, p.Y, 1e-4f);
    }

    [Fact]
    public void ClearOfBody_EndsOutsideHeadAndTorso()
    {
        var head = new Vector3(0f, 1.6f, 0f);
        var torso = new Vector3(0f, 1f, 0f);
        foreach (
            var eye in new[]
            {
                torso,
                head,
                new Vector3(0.1f, 1.3f, 0.05f),
                new Vector3(-0.2f, 0.9f, -0.3f),
            }
        )
        {
            var p = RigMath.ClearOfBody(eye, head, torso);
            Assert.True(Vector3.Distance(p, head) >= RigMath.HeadClearance - 1e-4f);
            Assert.True(Vector3.Distance(p, torso) >= RigMath.TorsoClearance - 1e-4f);
            Assert.False(float.IsNaN(p.X + p.Y + p.Z));
        }
    }

    [Theory]
    [InlineData(-1f, true)]
    [InlineData(12f, true)]
    [InlineData(3f, false)]
    public void NeedsFloorCue_OnlyOverAVoid(float groundBelow, bool expected) =>
        Assert.Equal(expected, RigMath.NeedsFloorCue(groundBelow));

    [Fact]
    public void ThirdPersonPoint_BehindAndAboveAlongRigYaw()
    {
        var target = new Vector3(5f, 1f, 5f);
        TestUtil.Near(new Vector3(5f, 2f, 3f), RigMath.ThirdPersonPoint(target, 0f, 2f, 1f), 1e-5f);
        // Facing +X (yaw 90): behind is -X.
        TestUtil.Near(
            new Vector3(3f, 2f, 5f),
            RigMath.ThirdPersonPoint(target, 90f, 2f, 1f),
            1e-5f
        );
    }

    [Fact]
    public void ReplaceStillView_CutsAtOnce_DriftOnlyAfterTheDwell()
    {
        // A cut: the camera jumped this frame.
        Assert.True(RigMath.ReplaceStillView(frameJump: 5f, drift: 5f, sinceSwitch: 0.1f));
        // A moving shot that left the spot: not again within the dwell, so it cannot strobe.
        Assert.False(RigMath.ReplaceStillView(frameJump: 0.1f, drift: 5f, sinceSwitch: 0.6f));
        Assert.True(RigMath.ReplaceStillView(frameJump: 0.1f, drift: 5f, sinceSwitch: 3.5f));
        // Still near the spot: never.
        Assert.False(RigMath.ReplaceStillView(frameJump: 0.1f, drift: 1f, sinceSwitch: 10f));
    }

    [Fact]
    public void EyeOffset_IsForwardAndUpInTheFacingFrame_IgnoringSideways()
    {
        var center = new Vector3(2f, 1f, -1f);
        // Facing +X (yaw 90): an eye 0.15 m toward +X, 0.3 m up and 0.04 m to the side.
        var eye = center + new Vector3(0.15f, 0.3f, -0.04f);

        var offset = RigMath.EyeOffset(eye, center, 90f);
        TestUtil.Near(0.15f, offset.X, 1e-5f);
        TestUtil.Near(0.3f, offset.Y, 1e-5f);
    }

    [Fact]
    public void EyeAnchor_PutsTheLearnedEyeInFrontOfTheTorsoAlongTheRigHeading()
    {
        var center = new Vector3(2f, 1f, -1f);
        var offset = new Vector2(0.12f, 0.35f);

        // Heading +Z: straight ahead, above the torso.
        TestUtil.Near(new Vector3(2f, 1.35f, -0.88f), RigMath.EyeAnchor(center, 0f, offset), 1e-5f);
        // Learned at one heading, applied at another: same point relative to the body.
        var eye = center + RigMath.RotateYaw(-40f, new Vector3(0f, 0.35f, 0.12f));
        TestUtil.Near(
            eye,
            RigMath.EyeAnchor(center, -40f, RigMath.EyeOffset(eye, center, -40f)),
            1e-5f
        );
    }

    [Fact]
    public void TurnSettleRate_IsZeroStandingStill_AndScalesWithMoveInput()
    {
        // No input: the view never drifts on its own.
        Assert.Equal(0f, RigMath.TurnSettleRate(0f, 1.5f));
        Assert.Equal(0f, RigMath.TurnSettleRate(0.05f, 1.5f));
        TestUtil.Near(0.75f, RigMath.TurnSettleRate(0.5f, 1.5f), 1e-6f);
        TestUtil.Near(1.5f, RigMath.TurnSettleRate(3f, 1.5f), 1e-6f);
    }

    const float EyeHeight = 1.6f;
    static readonly Vector3 Neck = new(0f, -0.10f, -0.09f);

    /// <summary>Where a tracking-space point lands in the world for an origin placed by <see cref="RigMath.OriginPosition"/>.</summary>
    static Vector3 World(Vector3 goal, float yaw, Vector2 room, float scale, Vector3 tracked) =>
        RigMath.OriginPosition(goal, yaw, room, EyeHeight, scale)
        + scale * RigMath.RotateYaw(yaw, tracked);

    [Theory]
    [InlineData(0f, 0.75f)]
    [InlineData(0f, 1f)]
    [InlineData(90f, 1f)]
    [InlineData(90f, 1.25f)]
    [InlineData(180f, 0.75f)]
    [InlineData(180f, 1f)]
    [InlineData(-135f, 1f)]
    [InlineData(-135f, 1.25f)]
    public void ZeroDebtAnchor_PutsTheNeckOnTheBodysNeck_AtAnyHeadsetYaw(
        float headsetYaw,
        float scale
    )
    {
        // The goal carries no yaw term: the body's mass centre at eye height. The headset faces anywhere in the room,
        // the rig turned any way, the head pitched and rolled a little: D0 is zero at the body's own heading.
        var root = new Vector3(5f, 2f, -3f);
        var goal = root + new Vector3(0f, 0.8f, 0f);
        float rigYaw = 37f;
        float bodyYaw = 120f;
        var bodyForward = RigMath.RotateYaw(bodyYaw, Vector3.UnitZ);
        var bodyEye = RigMath.EyeAnchor(root, bodyYaw, new Vector2(0.24f, 0.8f));
        var bodyNeck = BodyStance.BodyNeck(bodyEye, bodyForward, Neck, scale);
        var head = new Vector3(0.4f, 1.6f, -0.7f);
        var headRot = UnityQuat.Euler(-10f, headsetYaw, 5f);

        var room = RigMath.ZeroDebtAnchor(head, headRot, rigYaw, goal, bodyNeck, Neck, scale);

        var view = World(goal, rigYaw, room, scale, head);
        var viewRot = UnityQuat.Mul(UnityQuat.Euler(0f, rigYaw, 0f), headRot);
        TestUtil.Near(
            Vector3.Zero,
            BodyStance.NeckDebt(view, viewRot, bodyEye, bodyForward, Neck, scale),
            1e-4f
        );
    }

    [Theory]
    [InlineData(30f, 1f)]
    [InlineData(-45f, 0.75f)]
    [InlineData(90f, 1.25f)]
    [InlineData(180f, 1f)]
    public void ARigTurnAboutTheHead_LeavesTheView_WithNoTurnTerm(float turn, float scale)
    {
        // VRRig.RotateYaw turns the origin about the head and moves the room anchor with AnchorAfterYaw; the goal has no
        // yaw term, so nothing else moves and the view stays exactly where it was.
        var goal = new Vector3(5f, 2.8f, -3f);
        var room = new Vector2(0.3f, -0.1f);
        var head = new Vector3(0.5f, 1.55f, -0.2f);
        float yaw = 20f;
        var before = World(goal, yaw, room, scale, head);

        var turned = RoomAnchorMath.AnchorAfterYaw(room, new Vector2(head.X, head.Z), turn);

        TestUtil.Near(before, World(goal, yaw + turn, turned, scale, head), 1e-4f);
    }

    [Theory]
    [InlineData(0f, 1f, 25f)]
    [InlineData(37f, 0.75f, 72f)]
    [InlineData(-120f, 1.25f, 90f)]
    [InlineData(180f, 1f, 144f)]
    public void ARigidShift_OfAnchorHoldAndRoomAnchor_LeavesTheViewExactly(
        float yaw,
        float scale,
        float hz
    )
    {
        // Two copies of the view chain on one swaying body: one gets a rigid shift of the eye anchor, the hold's held
        // point and the room anchor by one level vector, as the body moves by it. The view is the other copy's.
        float dt = 1f / hz;
        var shifted = new ViewHold();
        var plain = new ViewHold();
        static Vector3 Body(float t) =>
            new Vector3(5f + 0.01f * MathF.Sin(6f * t), 2.8f, -3f + 0.01f * MathF.Cos(6f * t));
        float t = 0f;
        for (; t < 1f; t += dt)
        {
            shifted.Update(Body(t), true, dt);
            plain.Update(Body(t), true, dt);
        }
        var room = new Vector2(0.3f, -0.1f);
        var head = new Vector3(0.5f, 1.55f, -0.2f);
        var shift = new Vector3(0.04f, 0f, -0.03f);
        shifted.Shift(shift);
        var movedRoom = room + RigMath.RoomDelta(shift, yaw, scale);
        for (float end = t + 1f; t < end; t += dt)
        {
            var a = shifted.Update(Body(t) + shift, true, dt);
            var b = plain.Update(Body(t), true, dt);
            TestUtil.Near(
                World(b, yaw, room, scale, head),
                World(a, yaw, movedRoom, scale, head),
                1e-4f
            );
        }
        Assert.True(shifted.Holding && plain.Holding);
    }

    static Vector3 Tracked(Vector3 origin, float yaw, float scale, Vector3 head) =>
        origin + scale * RigMath.RotateYaw(yaw, head);

    [Theory]
    [InlineData(30f, 1f)]
    [InlineData(-90f, 0.75f)]
    [InlineData(180f, 1.25f)]
    public void ArtificialStep_ARotationAboutTheHead_IsZero(float turn, float scale)
    {
        var origin = new Vector3(4f, 1f, -2f);
        float yaw = 15f;
        var head = new Vector3(0.6f, 1.6f, -0.3f);
        var pivot = Tracked(origin, yaw, scale, head);
        var turned = pivot + RigMath.RotateYaw(turn, origin - pivot);

        TestUtil.Near(
            Vector3.Zero,
            RigMath.ArtificialStep(head, turned, yaw + turn, scale, origin, yaw, scale),
            1e-4f
        );
    }

    [Fact]
    public void ArtificialStep_AnOriginMove_IsItsLength()
    {
        var origin = new Vector3(4f, 1f, -2f);
        var move = new Vector3(0.03f, -0.01f, 0.02f);
        var head = new Vector3(0.6f, 1.6f, -0.3f);
        TestUtil.Near(
            move,
            RigMath.ArtificialStep(head, origin + move, 40f, 1.1f, origin, 40f, 1.1f),
            1e-5f
        );
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ArtificialStep_AnAbsorbedWalk_IsZero(float hz)
    {
        // The body walks 0.6 m/s under a still head; the room anchor takes each frame's travel, so the origin moves with
        // the goal and the view not at all.
        float dt = 1f / hz,
            yaw = -30f,
            scale = 0.9f;
        var goal = new Vector3(4f, 1.8f, -2f);
        var room = new Vector2(0.2f, 0.1f);
        var head = new Vector3(0.6f, 1.6f, -0.3f);
        var velocity = new Vector3(0.5f, 0f, -0.33f);
        var last = RigMath.OriginPosition(goal, yaw, room, EyeHeight, scale);
        for (float t = 0f; t < 1f; t += dt)
        {
            var travel = velocity * dt;
            goal += travel;
            room += RigMath.RoomDelta(travel, yaw, scale);
            var origin = RigMath.OriginPosition(goal, yaw, room, EyeHeight, scale);
            TestUtil.Near(
                Vector3.Zero,
                RigMath.ArtificialStep(head, origin, yaw, scale, last, yaw, scale),
                1e-5f
            );
            last = origin;
        }
    }

    [Fact]
    public void PullIn_NoHit_KeepsTheGoal()
    {
        var goal = new Vector3(0f, 1f, -3f);
        TestUtil.Near(goal, RigMath.PullIn(Vector3.Zero, goal, float.PositiveInfinity, 0.2f));
    }

    [Fact]
    public void PullIn_StopsMarginBeforeTheHit()
    {
        var goal = new Vector3(0f, 0f, -3f);
        TestUtil.Near(new Vector3(0f, 0f, -1.8f), RigMath.PullIn(Vector3.Zero, goal, 2f, 0.2f));
    }

    [Fact]
    public void PullIn_HitInsideTheMargin_StaysAtTheStart()
    {
        var from = new Vector3(1f, 2f, 3f);
        TestUtil.Near(from, RigMath.PullIn(from, from + new Vector3(0f, 0f, 3f), 0.1f, 0.2f));
    }
}
