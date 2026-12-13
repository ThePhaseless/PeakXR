namespace PeakXR.Core.Tests;

public class BodyLeanTests
{
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Forward = Vector3.UnitZ;
    static readonly Vector3 Pivot = Vector3.Zero;
    static readonly Vector3 Eye = new(0f, 0.8f, 0.05f);

    static Quaternion Swing(Vector3 head) => Swing(Eye, head, Forward);

    static Quaternion Swing(Vector3 eye, Vector3 head, Vector3 forward)
    {
        BodyLean.TrySwing(Pivot, eye, head, forward, Up, out var q);
        return q;
    }

    static Vector3 Moved(Quaternion q) => Vector3.Transform(Eye - Pivot, q) + Pivot;

    [Fact]
    public void HeadOnTheEyes_NoLean()
    {
        TestUtil.SameRotation(Quaternion.Identity, Swing(Eye));
    }

    [Theory]
    [InlineData(-0.023f, 0.006f, true, true)] // the twisted stand of vr.45c-twist-lean, 3 launches (#356)
    [InlineData(-0.023f, 0.006f, false, false)]
    [InlineData(0.015f, 0f, false, true)]
    [InlineData(0.064f, -0.02f, true, false)] // its lean
    public void ATwistedStandRestsOffTheBodyWithoutALean(
        float ahead,
        float right,
        bool twisted,
        bool stands
    )
    {
        Assert.Equal(stands, BodyLean.StandsBent(new Vector2(right, ahead), twisted));
    }

    [Fact]
    public void HeadStraightBelow_NoLean()
    {
        // Ducking is the crouch's job: a head lower on the same line does not bend the spine.
        TestUtil.SameRotation(Quaternion.Identity, Swing(Eye * 0.8f));
    }

    [Fact]
    public void ForwardLean_SwingsTheEyesOntoTheHeadLine()
    {
        var head = Eye + new Vector3(0f, -0.06f, 0.3f);
        var eye = Moved(Swing(head));
        var along = Vector3.Normalize(head - Pivot);
        TestUtil.Near(along, Vector3.Normalize(eye - Pivot), 1e-3f);
        Assert.True(eye.Z > Eye.Z + 0.25f, $"eye only reached z {eye.Z:0.000}");
    }

    [Fact]
    public void SidewaysLean_RollsTowardTheHead()
    {
        var head = Eye + new Vector3(0.2f, -0.03f, 0f);
        var eye = Moved(Swing(head));
        TestUtil.Near(Vector3.Normalize(head - Pivot), Vector3.Normalize(eye - Pivot), 1e-3f);
    }

    [Fact]
    public void FarLean_StopsAtTheLimit()
    {
        var q = Swing(Eye + new Vector3(0f, -0.5f, 1.5f));
        float start = MathF.Atan2(Eye.Z, Eye.Y) * 180f / MathF.PI;
        var eye = Moved(q);
        float end = MathF.Atan2(eye.Z, eye.Y) * 180f / MathF.PI;
        TestUtil.Near(BodyLean.MaxForwardDeg, end - start, 0.05f);

        var back = Moved(Swing(Eye + new Vector3(0f, 0f, -1f)));
        float backEnd = MathF.Atan2(back.Z, back.Y) * 180f / MathF.PI;
        TestUtil.Near(-BodyLean.MaxBackDeg, backEnd - start, 0.05f);

        var side = Moved(Swing(Eye + new Vector3(-1f, 0f, 0f)));
        float roll = MathF.Atan2(side.X, side.Y) * 180f / MathF.PI;
        TestUtil.Near(-BodyLean.MaxSideDeg, roll, 0.05f);
    }

    [Fact]
    public void Swing_FollowsTheBodyHeading()
    {
        // Facing +X: a lean toward +X is forward, not sideways.
        var forward = Vector3.UnitX;
        var eye = new Vector3(0.05f, 0.8f, 0f);
        var head = eye + new Vector3(0.3f, 0f, 0f);
        var q = Swing(eye, head, forward);
        var moved = Vector3.Transform(eye, q);
        Assert.True(MathF.Abs(moved.Z) < 1e-3f, $"rolled sideways to z {moved.Z:0.000}");
        Assert.True(moved.X > 0.25f);
    }

    [Theory]
    [InlineData(0f, 0f, 0.1f)]
    [InlineData(75f, 0.08f, -0.03f)]
    [InlineData(-140f, -0.1f, 0.2f)]
    public void ABend_SurvivesTheWire_OnABodyFacingElsewhere(float yaw, float right, float ahead)
    {
        // The player bends over their own chest; the copy stands at another heading and must bend the same way over its own.
        var sender = Vector3.Transform(
            Forward,
            Quaternion.CreateFromAxisAngle(Up, yaw * UnityQuat.Deg2Rad)
        );
        var head = Eye + sender * ahead + Vector3.Cross(Up, sender) * right;
        var swing = Swing(Eye, head, sender);
        var bend = BodyLean.ToBend(swing, sender);
        TestUtil.SameRotation(swing, BodyLean.FromBend(bend, sender), 1.5f);

        var copy = BodyLean.FromBend(bend, Forward);
        var turned = Vector3.Transform(Up, copy);
        var own = Vector3.Transform(Up, BodyLean.FromBend(bend, sender));
        TestUtil.Near(Vector3.Dot(own, sender), Vector3.Dot(turned, Forward), 1e-3f);
    }

    [Fact]
    public void ABendForward_IsPositiveX_AndGarbageBendsNothing()
    {
        var bend = BodyLean.ToBend(Swing(Eye + new Vector3(0f, 0f, 0.2f)), Forward);
        Assert.True(bend.X > 5f && MathF.Abs(bend.Y) < 1e-3f, $"got {bend}");
        Assert.True(Vector3.Transform(Up, BodyLean.FromBend(bend, Forward)).Z > 0.05f);
        TestUtil.SameRotation(
            Quaternion.Identity,
            BodyLean.FromBend(new Vector2(float.NaN, 3f), Forward)
        );
        Assert.Equal(Vector2.Zero, BodyLean.ToBend(Swing(Eye + new Vector3(0f, 0f, 0.2f)), Up));
    }
}

public class BodyLeanTryTests
{
    [Fact]
    public void HeadBelowThePivot_CannotLean()
    {
        // Lying or a deep duck: no defined lean, so the driver fades the last one out instead of snapping it.
        Assert.False(
            BodyLean.TrySwing(
                Vector3.Zero,
                new Vector3(0f, 0.8f, 0f),
                new Vector3(0f, -0.1f, 0.4f),
                Vector3.UnitZ,
                Vector3.UnitY,
                out var q
            )
        );
        TestUtil.SameRotation(Quaternion.Identity, q);
        Assert.True(
            BodyLean.TrySwing(
                Vector3.Zero,
                new Vector3(0f, 0.8f, 0f),
                new Vector3(0f, 0.7f, 0.3f),
                Vector3.UnitZ,
                Vector3.UnitY,
                out _
            )
        );
    }
}

public class BodyLeanLegShiftTests
{
    [Fact]
    public void NoBend_NoShift()
    {
        TestUtil.Near(Vector3.Zero, BodyLean.LegShift(Vector3.Zero, 60f, 20f));
    }

    // A ragdoll at rest: every part at hip + its animated offset (Bodypart.cs:193-207). Masses in kg, offsets in m.
    static readonly (float Mass, Vector3 Offset, bool Upper, bool Leg)[] Parts =
    {
        (15f, Vector3.Zero, false, false), // hip
        (8f, new(0f, 0.2f, 0f), true, false), // mid (the bend's pivot)
        (12f, new(0f, 0.45f, -0.02f), true, false), // torso
        (10f, new(0f, 0.85f, 0.05f), true, false), // head
        (3f, new(-0.2f, 0.6f, 0f), true, false), // upper arms
        (3f, new(0.2f, 0.6f, 0f), true, false),
        (5f, new(-0.1f, -0.25f, 0f), false, true), // thighs, shins, feet
        (5f, new(0.1f, -0.25f, 0f), false, true),
        (3f, new(-0.1f, -0.6f, 0f), false, true),
        (3f, new(0.1f, -0.6f, 0f), false, true),
        (2f, new(-0.1f, -0.9f, 0.05f), false, true),
        (2f, new(0.1f, -0.9f, 0.05f), false, true),
    };

    /// <summary>Horizontal mass centre with the feet (the last part) planted at <paramref name="feet"/>.</summary>
    static Vector3 Centre(Vector3[] offsets, Vector3 feet)
    {
        var hip = feet - offsets[^1];
        var sum = Vector3.Zero;
        float mass = 0f;
        for (int i = 0; i < Parts.Length; i++)
        {
            sum += (hip + offsets[i]) * Parts[i].Mass;
            mass += Parts[i].Mass;
        }
        var c = sum / mass;
        return new Vector3(c.X, 0f, c.Z);
    }

    [Theory]
    [InlineData(20f, 0f)]
    [InlineData(35f, 0f)]
    [InlineData(0f, 20f)]
    [InlineData(25f, -15f)]
    public void PlantedFeet_KeepTheMassCentre(float pitchDeg, float rollDeg)
    {
        var feet = new Vector3(3f, 0f, -2f);
        var rest = Array.ConvertAll(Parts, p => p.Offset);
        var before = Centre(rest, feet);

        var pivot = Parts[1].Offset;
        var bend = Quaternion.CreateFromYawPitchRoll(
            0f,
            pitchDeg * MathF.PI / 180f,
            rollDeg * MathF.PI / 180f
        );
        var bent = (Vector3[])rest.Clone();
        var moment = Vector3.Zero;
        float total = 0f;
        float legs = 0f;
        for (int i = 0; i < Parts.Length; i++)
        {
            total += Parts[i].Mass;
            if (Parts[i].Leg)
                legs += Parts[i].Mass;
            if (!Parts[i].Upper)
                continue;
            bent[i] = pivot + Vector3.Transform(rest[i] - pivot, bend);
            moment += Parts[i].Mass * (bent[i] - rest[i]);
        }
        // Without the shift the bend alone moves the planted body's mass centre: the creep run 28 saw.
        Assert.True(Vector3.Distance(before, Centre(bent, feet)) > 0.02f);

        var shift = BodyLean.LegShift(moment, total, legs);
        Assert.Equal(0f, shift.Y);
        for (int i = 0; i < Parts.Length; i++)
            if (Parts[i].Leg)
                bent[i] += shift;
        TestUtil.Near(before, Centre(bent, feet), 1e-5f);
    }

    [Fact]
    public void AllMassInTheLegs_NoShift()
    {
        TestUtil.Near(Vector3.Zero, BodyLean.LegShift(new Vector3(0f, 0f, 1f), 20f, 20f));
    }
}

public class BodyLeanStepEyeTests
{
    [Theory]
    [InlineData(0f)]
    [InlineData(15f)]
    [InlineData(45f)]
    [InlineData(-45f)]
    [InlineData(-90f)]
    public void StepEye_TurnsTheStepsEyeByTheHeadingChange(float turned)
    {
        // The unbent eye read on a physics step, relative to its animated hip, carried onto the rendered frame's hip: a
        // body walking at 5 m/s moved 0.1 m in between and adds nothing. The next step stands the pose on the heading
        // since (CharacterRagdoll.RotateCharacter), so the eye turns by that change: left on the old heading, vr.300's
        // 45 degree snap read as a lean by its chord, 0.197-0.232 m, 16-22 degrees under a still head (#123).
        var eyeFromHip = new Vector3(0f, 1f, 0.26f);
        var hipStep = new Vector3(4f, 1f, 7f);
        var hipFrame = hipStep + new Vector3(0f, 0f, 5f) * 0.02f;
        float rad = turned * MathF.PI / 180f;
        TestUtil.Near(
            hipFrame + new Vector3(0.26f * MathF.Sin(rad), 1f, 0.26f * MathF.Cos(rad)),
            BodyLean.StepEye(eyeFromHip, hipFrame, turned),
            1e-5f
        );
        // An eye off the hip's axis keeps its height and turns about the hip.
        var off = new Vector3(-0.26f, 0.9f, 0f);
        TestUtil.Near(
            hipFrame + new Vector3(-0.26f * MathF.Cos(rad), 0.9f, 0.26f * MathF.Sin(rad)),
            BodyLean.StepEye(off, hipFrame, turned),
            1e-5f
        );
    }

    [Theory]
    [InlineData(8f, 2)]
    [InlineData(5f, 5)]
    public void TheRate_ReadsThrough_ATickThatCarriesAFrame(float step, int nthEmpty)
    {
        // 200 deg/s at 25 and at 40 fps: one physics step carries a whole frame, read raw 2x and 1.25x the rate, and the
        // step with no frame in it reads 0.
        const float Tick = 0.02f;
        float swing = 0f;
        for (int i = 0; i < 100; i++)
        {
            swing = BodyLean.SwingRate(swing, (i + 1) % nthEmpty == 0 ? 0f : step, Tick);
            if (i > 20)
                Assert.True(swing is > 150f and < 250f, $"step {i}: read {swing:0}");
        }
    }

    [Theory]
    [InlineData(0f, 45f)]
    [InlineData(0f, 15f)]
    [InlineData(200f, 52f)]
    public void ASnap_LeavesNoRateToTrail(float rate, float step)
    {
        // A smoothed 45 degree step reads 740 deg/s, so the eye would trail by the 8 degree limit for 0.1 s after a snap
        // that has already landed: a bend under a still head, which the snap fix removed (vr.300, #123).
        Assert.Equal(0f, BodyLean.SwingRate(rate, step, 0.02f));
        Assert.True(BodyLean.IsSnap(step, rate));
    }

    [Theory]
    [InlineData(320f, 16f)]
    [InlineData(200f, 14f)]
    [InlineData(0f, 14.9f)]
    public void AFastSwingsStep_IsNoSnap(float rate, float step)
    {
        Assert.False(BodyLean.IsSnap(step, rate));
        Assert.True(BodyLean.SwingRate(rate, step, 0.02f) > 0f);
    }
}

public class BodyLeanHeldHeadTests
{
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Forward = Vector3.UnitZ;

    // The scout's head joint sits at the neck and its eyes high in a big head. The head keeps its world rotation
    // through the bend (AvatarPoseDriver.ApplyLean), so the eyes move only as far as the joint does.
    static readonly Vector3 Joint = new(0f, 0.55f, 0.08f);
    static readonly Vector3 Eye = new(0f, 0.8f, 0.29f);

    static Vector3 EyeAfter(Quaternion q) => Vector3.Transform(Joint, q) + (Eye - Joint);

    static Vector3 Level(Vector3 v) => new(v.X, 0f, v.Z);

    static Quaternion Swing(Vector3 head)
    {
        Assert.True(BodyLean.TrySwingHeld(Vector3.Zero, Joint, Eye, head, Forward, Up, out var q));
        return q;
    }

    [Theory]
    [InlineData(0f, 0.15f)]
    [InlineData(0f, 0.3f)]
    [InlineData(0f, -0.1f)]
    [InlineData(0.15f, 0f)]
    [InlineData(-0.12f, 0.08f)]
    public void Lean_LandsTheEyesOnTheHead(float right, float forward)
    {
        // Run 14: the swing aimed at the eye itself moved it 0.47-0.52 of the want (vr.45: 0.161 of 0.311 m).
        var head = Eye + new Vector3(right, -0.04f, forward);
        TestUtil.Near(Level(head), Level(EyeAfter(Swing(head))), 2e-3f);
    }

    /// <summary>
    /// A held lean of <paramref name="want"/> along <paramref name="dir"/>, tick after tick, with the leg shift taking
    /// the hip back by 0.30 of the eyes' move (0.302 in the traces) and the next tick aiming past it
    /// (<see cref="BodyLean.Aim"/>). Its own geometry: the class's joint sits pitched forward, which needs more bend.
    /// </summary>
    static (Vector3 E, Vector3 Leg, float Angle) LeanWithLegShift(Vector3 dir, float want)
    {
        var pivot = Vector3.Zero;
        var joint = new Vector3(0f, 0.56f, 0f);
        var eye = joint + new Vector3(0f, 0.08f, 0.10f);
        var leg = Vector3.Zero;
        var e = Vector3.Zero;
        var q = Quaternion.Identity;
        for (int i = 0; i < 30; i++)
        {
            var target = eye + BodyLean.Aim(dir * want, leg, Up);
            Assert.True(BodyLean.TrySwingHeld(pivot, joint, eye, target, Forward, Up, out q));
            // The head keeps its world rotation, so the eye moves as the head joint does about the pivot.
            e = Level(Vector3.Transform(joint - pivot, q) + pivot - joint);
            leg = 0.30f * e;
        }
        float angle = 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(q.W))) * 180f / MathF.PI;
        return (e, leg, angle);
    }

    [Theory]
    [InlineData(0.062f)] // the inside-band lean
    [InlineData(0.228f)] // vr.45's forward lean
    public void HeldLean_WithItsLegShift_LandsTheEyesOnTheWant(float want)
    {
        // #293: the leg shift took the hip back by 0.30 of the eyes' move, so they landed 0.145 of 0.228 m.
        var (e, leg, angle) = LeanWithLegShift(Forward, want);
        TestUtil.Near(want, Vector3.Dot(e - leg, Forward), 0.002f);
        Assert.True(angle < BodyLean.MaxForwardDeg, $"bent {angle:0.0}");
    }

    [Fact]
    public void WalkLeanLimit_BendsWhatTheHardBandDid()
    {
        // #293 lands the whole want and aims past the leg shift, so the room walk's cap must bend what 0.08 m less the
        // old 0.02 m band did (0.06 m), or the walking torso leans further (vr.396 b45: 0.072 against master's 0.038 m).
        var (e, _, _) = LeanWithLegShift(Forward, BodyStance.WalkLeanLimit);
        Assert.InRange(Vector3.Dot(e, Forward), 0.055f, 0.066f);
    }

    [Fact]
    public void HeldLean_PastTheSideLimit_StaysShort()
    {
        var (e, leg, angle) = LeanWithLegShift(Vector3.UnitX, 0.228f);
        TestUtil.Near(BodyLean.MaxSideDeg, angle, 0.5f);
        Assert.InRange(Vector3.Dot(e - leg, Vector3.UnitX), 0.150f, 0.180f);
    }

    [Fact]
    public void FarLean_StopsAtTheLimit()
    {
        var joint = Vector3.Transform(Joint, Swing(Eye + new Vector3(0f, 0f, 0.6f)));
        float turned = MathF.Atan2(joint.Z, joint.Y) - MathF.Atan2(Joint.Z, Joint.Y);
        TestUtil.Near(BodyLean.MaxForwardDeg, turned * 180f / MathF.PI, 0.05f);
    }

    [Fact]
    public void HeadOnTheEyes_NoLean() => TestUtil.SameRotation(Quaternion.Identity, Swing(Eye));

    [Theory]
    [InlineData(0.6f, -0.12f)]
    [InlineData(-0.6f, -0.12f)]
    [InlineData(0.6f, 0f)]
    [InlineData(0.5f, 0.3f)]
    public void SidewaysPart_BendsNoFurtherThanTheSideLimit(float right, float forward)
    {
        // vr.45 (run 15): the sideways lean, with the body's eyes 0.1 m ahead of the head, bent 26.7 degrees: 25
        // sideways and 9 back at once. Each direction's limit bounds the whole bend toward it (an elliptic cone).
        var q = Swing(Eye + new Vector3(right, -0.03f, forward));
        float angle = 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(q.W))) * 180f / MathF.PI;
        var joint = Vector3.Transform(Joint, q);
        float side = MathF.Atan2(joint.X, joint.Y) * 180f / MathF.PI;
        float fwd =
            (MathF.Atan2(joint.Z, joint.Y) - MathF.Atan2(Joint.Z, Joint.Y)) * 180f / MathF.PI;
        float along = fwd >= 0f ? BodyLean.MaxForwardDeg : BodyLean.MaxBackDeg;
        float e =
            fwd / along * (fwd / along) + side / BodyLean.MaxSideDeg * (side / BodyLean.MaxSideDeg);
        Assert.True(e <= 1.02f, $"side {side:0.0}, forward {fwd:0.0}: {e:0.00} of the cone");
        Assert.True(
            MathF.Abs(side) <= BodyLean.MaxSideDeg + 0.5f,
            $"bent {angle:0.0}, side {side:0.0}"
        );
        if (forward <= 0f)
            Assert.True(angle <= BodyLean.MaxSideDeg + 0.5f, $"bent {angle:0.0}");
    }

    // The scout's neck point stands 0.243 m ahead of its spine joint (vr.303); the head joint 0.56 m over it.
    static readonly Vector2 NeckAhead = new(0f, 0.243f);

    [Theory]
    [InlineData(25f)]
    [InlineData(-25f)]
    [InlineData(10f)]
    public void TwistBack_OpposesTheNeckPointsSwing_Whole(float twist)
    {
        var spine = new Vector2(3f, -2f);
        var swing = BodyPivot.TurnAbout(spine + NeckAhead, spine, twist);
        var back = BodyLean.TwistBack(spine + NeckAhead, spine, twist);
        TestUtil.Near(-swing.X, back.X, 1e-5f);
        TestUtil.Near(-swing.Y, back.Y, 1e-5f);
    }

    [Fact]
    public void TwistBack_AtTheTwistLimit_TiltsAtMostTheCap_AndLeavesUnderFourCentimetres()
    {
        float back = BodyLean.TwistBack(NeckAhead, Vector2.Zero, BodyTurn.TwistLimit).Length();
        float swing = BodyPivot.TurnAbout(NeckAhead, Vector2.Zero, BodyTurn.TwistLimit).Length();
        // The lean aims past its leg shift, which takes the hip back by 0.30 of the eyes' move (0.302 in the traces),
        // so the eyes move the want over 0.70, up to the cap.
        float eyes = MathF.Min(back / 0.70f, BodyLean.TwistTiltReach(0.56f));
        float tilt = MathF.Asin(eyes / 0.56f) * 180f / MathF.PI;
        Assert.InRange(tilt, 8f, 12.01f);
        Assert.InRange(swing - 0.70f * eyes, -0.04f, 0.04f);
    }

    [Theory]
    [InlineData(60f)]
    [InlineData(-90f)]
    public void TwistBack_PastTheTwistLimit_StaysAtTheLimits(float twist)
    {
        // The chest leads the hips by up to TwistMax while the feet trail a fast turn: bending for all of it threw the
        // torso to the lean's 25 degree end and back, and the held item with it (vr.311-walk-turn).
        Assert.Equal(
            BodyLean.TwistBack(NeckAhead, Vector2.Zero, MathF.Sign(twist) * BodyTurn.TwistLimit),
            BodyLean.TwistBack(NeckAhead, Vector2.Zero, twist)
        );
    }

    [Fact]
    public void TwistWithin_UnderTheCap_KeepsTheWholeTwist()
    {
        var twist = new Vector2(-0.10f, -0.02f);
        Assert.Equal(twist, BodyLean.TwistWithin(new Vector2(0f, 0.01f), twist, 0.136f));
    }

    [Theory]
    [InlineData(0f, 0f)] // a held item's stoop: the swing alone is past the cap
    [InlineData(0.01f, 0.04f)] // the stance leans too
    [InlineData(-0.03f, -0.02f)]
    public void TwistWithin_PastTheCap_KeepsTheTotalOnIt(float sx, float sy)
    {
        var stance = new Vector2(sx, sy);
        var twist = new Vector2(-0.20f, -0.06f);
        var kept = BodyLean.TwistWithin(stance, twist, 0.136f);
        Assert.Equal(0.136f, (stance + kept).Length(), 4);
        // Shortened, never turned.
        Assert.Equal(0f, kept.X * twist.Y - kept.Y * twist.X, 5);
        Assert.InRange(Vector2.Dot(kept, twist), 0f, twist.LengthSquared());
    }

    [Fact]
    public void TwistWithin_UnderAStanceLeanPastTheCap_AddsNoTilt()
    {
        // The player leans 0.25 m: that lean stays whole, and the twist may only take tilt off it.
        var stance = new Vector2(0f, 0.25f);
        Assert.Equal(
            Vector2.Zero,
            BodyLean.TwistWithin(stance, new Vector2(-0.10f, 0.02f), 0.136f)
        );
        var against = BodyLean.TwistWithin(stance, new Vector2(-0.10f, -0.05f), 0.136f);
        Assert.True((stance + against).Length() <= 0.25f + 1e-5f);
        Assert.Equal(new Vector2(-0.10f, -0.05f), against);
    }

    [Fact]
    public void TwistWithin_OfNoTwist_IsZero() =>
        Assert.Equal(
            Vector2.Zero,
            BodyLean.TwistWithin(new Vector2(0.1f, 0f), Vector2.Zero, 0.136f)
        );

    [Fact]
    public void TheTwistTiltCap_IsTwelveDegreesOfSpine() =>
        TestUtil.Near(
            0.56f * MathF.Sin(12f * MathF.PI / 180f),
            BodyLean.TwistTiltReach(0.56f),
            1e-5f
        );

    [Fact]
    public void TwistHeld_WhileTheHipsCatchUp_KeepsTheLean()
    {
        // A stick push turns the hips under the chest in a few physics steps: letting the lean go with them moved
        // the shoulders under a held item, whose gap wobbled 0.05 m (vr.311-walk-turn).
        var held = new Vector2(-0.12f, -0.04f);
        Assert.Equal(held, BodyLean.TwistHeld(held, Vector2.Zero, true, 0.02f));
    }

    [Fact]
    public void TwistHeld_OnceTheCatchUpEnds_LetsTheLeanGoSlowly()
    {
        var held = new Vector2(-0.12f, 0f);
        var next = BodyLean.TwistHeld(held, Vector2.Zero, false, 0.02f);
        TestUtil.Near(-0.12f + BodyLean.TwistReleaseRate * 0.02f, next.X, 1e-6f);
        // Slower than it is taken up: the shoulders ease back under a hand that holds an item.
        Assert.True(BodyLean.TwistReleaseRate < BodyLean.TwistBackRate);
        for (int i = 0; i < 40; i++)
            next = BodyLean.TwistHeld(next, Vector2.Zero, false, 0.02f);
        Assert.Equal(Vector2.Zero, next);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwistHeld_TakesAGrowingLeanUpAtTheTwistsRate(bool catchingUp)
    {
        // Only the release waits and eases: a twist that grows is the chest's, and is followed.
        var next = BodyLean.TwistHeld(
            new Vector2(-0.02f, 0f),
            new Vector2(-0.10f, 0f),
            catchingUp,
            0.02f
        );
        TestUtil.Near(-0.02f - BodyLean.TwistBackRate * 0.02f, next.X, 1e-6f);
    }

    [Fact]
    public void TwistHeld_TowardATwistTheOtherWay_GoesAtTheTwistsRate()
    {
        // The chest swinging from one side to the other is a twist being made, not let go: at the release rate the
        // lean was 5.6 of its 12 degrees when the turn ended, and the eyes 0.131 m off (vr.311-twist-item).
        var held = new Vector2(-0.13f, 0f);
        var next = BodyLean.TwistHeld(held, new Vector2(0.05f, 0f), false, 0.02f);
        TestUtil.Near(-0.13f + BodyLean.TwistBackRate * 0.02f, next.X, 1e-6f);
        // Not held back by a catch-up either.
        Assert.Equal(next, BodyLean.TwistHeld(held, new Vector2(0.05f, 0f), true, 0.02f));
    }

    [Fact]
    public void TheTwistsLean_HasTheDecidedRates()
    {
        // #183: taken up at 0.6 m/s, let go at 0.25 m/s. 1.2 m/s was tried and did not help.
        Assert.Equal(0.6f, BodyLean.TwistBackRate);
        Assert.Equal(0.25f, BodyLean.TwistReleaseRate);
        Assert.Equal(12f, BodyLean.TwistTiltMost);
    }

    [Fact]
    public void TwistWithin_AgainstAStanceLeanPastTheCap_IsShortenedToAddNoTilt()
    {
        // A twist long enough to carry the bend through the middle and out the far side stops where the tilt is back
        // at the stance's own.
        var stance = new Vector2(0f, 0.20f);
        var twist = new Vector2(0f, -0.60f);
        var kept = BodyLean.TwistWithin(stance, twist, 0.136f);
        TestUtil.Near(-0.40f, kept.Y, 1e-5f);
        TestUtil.Near(0.20f, (stance + kept).Length(), 1e-5f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(float.NaN)]
    public void TwistBack_OfNoTwist_IsZero(float twist) =>
        Assert.Equal(Vector2.Zero, BodyLean.TwistBack(NeckAhead, Vector2.Zero, twist));
}
