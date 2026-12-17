using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class BodyTurnTests
{
    const float Dt = 0.02f;

    static float Delta(float from, float to) => BodySlotLayout.DeltaAngle(from, to);

    static float Smooth(float k)
    {
        k = Math.Clamp(k, 0f, 1f);
        return k * k * (3f - 2f * k);
    }

    static TorsoHand Hanging(float frame, float side) => TorsoAxisTests.Hanging(frame, side);

    /// <summary>vr.45b's scripted hand: about 0.25 m lateral, 0.40 m ahead and 0.30 m under the eyes, so 0.49 m ahead of
    /// the neck, in the frame of <paramref name="frame"/>. The carry pose is the same hand.</summary>
    static TorsoHand Extended(float frame, float side) =>
        TorsoAxisTests.Hand(frame, 0.25f * side, 0.49f, -0.3f);

    /// <summary>A hand out to its side at 80 degrees off <paramref name="frame"/>: 0.55 m from the neck, 0.25 m under the
    /// eyes.</summary>
    static TorsoHand Side(float frame, float side) =>
        TorsoAxisTests.At(frame + 80f * side, 0.55f, -0.25f);

    static TurnInputs In(
        float look,
        TorsoHand left,
        TorsoHand right,
        bool free = true,
        float rigTurn = 0f,
        bool frozen = false,
        bool lookDown = false
    ) =>
        new()
        {
            Look = look,
            Free = free,
            RigTurn = rigTurn,
            Frozen = frozen,
            LookDown = lookDown,
            Left = left,
            Right = right,
        };

    static TurnInputs Down(float look, bool free = true, float rigTurn = 0f) =>
        In(look, Hanging(0f, -1f), Hanging(0f, 1f), free, rigTurn);

    static BodyTurn Standing(float heading = 0f)
    {
        var turn = new BodyTurn();
        turn.Update(Down(heading), Dt);
        return turn;
    }

    static void Hold(BodyTurn turn, in TurnInputs inputs, float seconds, float dt = Dt)
    {
        for (float t = 0f; t < seconds - 1e-4f; t += dt)
            turn.Update(inputs, dt);
    }

    [Fact]
    public void TheFirstUpdate_StandsBothHeadingsOnTheLook()
    {
        var turn = new BodyTurn();
        Assert.True(float.IsNaN(turn.Heading));
        Assert.True(float.IsNaN(turn.Hips));
        turn.Update(Down(40f), Dt);
        Assert.Equal(40f, turn.Heading);
        Assert.Equal(40f, turn.Hips);
        Assert.Equal(0f, turn.Twist);
    }

    [Theory]
    [InlineData(100f, 25f)]
    [InlineData(-100f, -25f)]
    [InlineData(90f, 15f)]
    public void TheNeck_DragsTheChestByExactlyTheExcess(float look, float chest)
    {
        var turn = Standing();
        turn.Update(Down(look), Dt);
        Assert.Equal(chest, turn.Heading, 3);
        Assert.Equal(0f, turn.Hips);
    }

    [Fact]
    public void InsideTheNeckLimit_TheChestHolds()
    {
        var turn = Standing();
        Hold(turn, Down(70f), 2f);
        Assert.Equal(0f, turn.Heading);
        Assert.Equal(0f, turn.Hips);
    }

    [Fact]
    public void HandsDown_AHeadTurned60_TurnsNothing()
    {
        // No comfort pull: with the hands down the chest holds until the neck limit.
        var turn = Standing();
        for (float t = 0f; t < 2.6f; t += Dt)
        {
            float look = 60f * Smooth(t / 0.6f);
            turn.Update(In(look, Hanging(0f, -1f), Hanging(0f, 1f)), Dt);
        }
        Assert.Equal(0f, turn.Heading, 2);
        Assert.Equal(0f, turn.Hips, 2);
    }

    /// <summary>Both hands from <paramref name="from"/> to <paramref name="to"/> (right hand, the left mirrors it: x
    /// right, y over the eyes, z ahead of the neck) over <paramref name="seconds"/>, then held.</summary>
    static void Raise(BodyTurn turn, Vector3 from, Vector3 to, float seconds, float look)
    {
        for (float t = 0f; t < seconds + 2f; t += Dt)
        {
            var p = Vector3.Lerp(from, to, Smooth(t / seconds));
            turn.Update(
                In(
                    look,
                    TorsoAxisTests.Hand(0f, -p.X, p.Z, p.Y),
                    TorsoAxisTests.Hand(0f, p.X, p.Z, p.Y)
                ),
                Dt
            );
        }
    }

    [Fact]
    public void ArmsRaisedToTheSides_LeaveTheChestInTheMiddle()
    {
        // A T-pose turned the chest about 55 degrees to one side (#387), from hanging hands and from hands held ahead,
        // with the arms a little bent too, and under a head turned aside.
        foreach (var from in new Vector3[] { new(0.2f, -0.7f, 0.03f), new(0.25f, -0.3f, 0.49f) })
        foreach (float x in new[] { 0.5f, 0.55f, 0.6f, 0.7f })
        foreach (float z in new[] { 0.10f, 0.05f, 0f, -0.05f, -0.10f, -0.15f })
        foreach (float look in new[] { 0f, 20f, -40f, 70f })
        foreach (float off in new[] { 1f, -3f, 10f, -10f })
        {
            var turn = Standing(off);
            Raise(turn, from, new Vector3(x, -0.2f, z), 0.5f, look);
            Assert.True(
                MathF.Abs(turn.Heading) < 1f,
                $"out {x}, ahead {z}, look {look}, from {from} at {off}: {turn.Heading}"
            );
        }
    }

    [Fact]
    public void ALookOverTheShoulder_WithTheArmsOut_LetsTheChestComeBack()
    {
        var turn = Standing();
        var l = TorsoAxisTests.Hand(0f, -0.7f, -0.05f, -0.2f);
        var r = TorsoAxisTests.Hand(0f, 0.7f, -0.05f, -0.2f);
        Hold(turn, In(95f, l, r), 1f);
        Assert.InRange(turn.Heading, 15f, 25f);
        Hold(turn, In(60f, l, r), 1f);
        Assert.Equal(0f, turn.Heading, 1f);
    }

    [Theory]
    [InlineData(0.3f, -0.4f, -0.25f, 0.55f)]
    [InlineData(0.45f, -0.35f, -0.3f, 0.5f)]
    public void AThrowsWindUp_FromHandsAhead_HoldsTheChest(float rx, float rz, float lx, float lz)
    {
        var turn = Standing();
        for (float t = 0f; t < 1.4f; t += Dt)
        {
            float k = Smooth(t / 0.4f);
            turn.Update(
                In(
                    0f,
                    TorsoAxisTests.Hand(0f, -0.25f + (lx + 0.25f) * k, 0.4f + (lz - 0.4f) * k),
                    TorsoAxisTests.Hand(0f, 0.25f + (rx - 0.25f) * k, 0.4f + (rz - 0.4f) * k)
                ),
                Dt
            );
        }
        Assert.InRange(MathF.Abs(turn.Heading), 0f, 10f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void OneHandOutToTheSide_TurnsTheChestTo45(float side)
    {
        var turn = Standing();
        var reach = Side(0f, side);
        var hang = Hanging(0f, -side);
        var inputs = side > 0f ? In(0f, hang, reach) : In(0f, reach, hang);
        Hold(turn, inputs, 1f);
        Assert.Equal(45f * side, turn.Heading, 1f);
        Hold(turn, inputs, 1f);
        Assert.InRange(MathF.Abs(turn.Twist), 0f, BodyTurn.TwistLimit + 1f);
        Assert.InRange(turn.AxisWeight, 0.49f, 0.51f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void OneHandAtTheCarryPose_LeavesTheChestAfterAGlance(float side)
    {
        // 27 degrees off the chest, inside the reach's slack: a one-hand carry does not leave the chest resting off.
        var turn = Standing();
        var carry = Extended(0f, side);
        var hang = Hanging(0f, -side);
        for (float t = 0f; t < 2.5f; t += Dt)
        {
            float look =
                30f
                * (
                    t < 0.6f ? Smooth(t / 0.6f)
                    : t < 1.1f ? 1f
                    : 1f - Smooth((t - 1.1f) / 0.6f)
                );
            turn.Update(side > 0f ? In(look, hang, carry) : In(look, carry, hang), Dt);
        }
        Assert.Equal(0f, turn.Heading, 0.5f);
    }

    [Fact]
    public void LookingDown_TheHandsTurnNothing_UntilTheHeadComesUp()
    {
        var turn = Standing();
        var hang = Hanging(0f, -1f);
        var reach = Side(0f, 1f);
        Hold(turn, In(0f, hang, reach, lookDown: true), 1f);
        Assert.Equal(0f, turn.Heading);
        Assert.Equal(0f, turn.AxisWeight);
        Hold(turn, In(0f, hang, reach), 1f);
        Assert.Equal(45f, turn.Heading, 1f);
    }

    [Fact]
    public void LookingDown_TheNeckStillDragsAt75()
    {
        var turn = Standing();
        turn.Update(In(85f, Hanging(0f, -1f), Hanging(0f, 1f), lookDown: true), Dt);
        Assert.Equal(10f, turn.Heading, 3);
    }

    [Fact]
    public void LookingDownWithAHandInASlot_TheNeckWidensTo90()
    {
        var turn = Standing();
        turn.Update(In(85f, Hanging(0f, -1f), Hanging(0f, 1f), frozen: true, lookDown: true), Dt);
        Assert.Equal(0f, turn.Heading);
        turn.Update(In(100f, Hanging(0f, -1f), Hanging(0f, 1f), frozen: true, lookDown: true), Dt);
        Assert.Equal(10f, turn.Heading, 3);
    }

    [Fact]
    public void AHandInASlot_FreezesTheChest_AndTheNeckDrainsBackAfter()
    {
        var turn = Standing();
        var hang = Hanging(0f, -1f);
        // The reaching hand would turn the chest 45 degrees; in a slot it turns nothing, and the neck takes 90.
        Hold(turn, In(90f, hang, Side(0f, 1f), frozen: true), 0.5f);
        Assert.Equal(0f, turn.Heading);
        Assert.True(turn.Frozen);
        // Out of the slot with the hands down, the 15 degrees over the neck limit drain at TorsoRate, not at once.
        turn.Update(In(90f, hang, Hanging(0f, 1f)), Dt);
        Assert.False(turn.Frozen);
        Assert.Equal(BodyTurn.TorsoRate * Dt, turn.Heading, 3);
        Hold(turn, In(90f, hang, Hanging(0f, 1f)), 0.2f);
        Assert.Equal(15f, turn.Heading, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReachToTheOtherElbow_KeepsTheSpotUnderTheHand_OnlyWhenItHoldsTheChest(bool holds)
    {
        // vr.100's red reaches (#350): the left hand rests ahead, the right one goes to a thorn on the left forearm over
        // 0.6 s, following it, then stands still while its grip closes over 0.1 s. Their line runs along the forearm and
        // reads as a chest turned left; the thorn goes round with the chest. SocialHands.UpdateSpot holds the chest once
        // the hand has reached to within 0.1 m.
        var left = TorsoAxisTests.Hand(0f, -0.25f, 0.48f, -0.35f);
        var turn = Standing();
        var intent = new SlotIntent();
        var from = new Vector3(0.25f, -0.35f, 0.48f);
        var hand = from;
        static SlotSample Sample(Vector3 at, Vector3 spot) =>
            new(at, spot, Vector3.Zero, Quaternion.Identity);
        Vector3 Thorn() =>
            Vector3.Transform(
                new Vector3(-0.456f, -0.42f, 0.09f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn.Heading * MathF.PI / 180f)
            );
        var was = Sample(hand, Thorn());
        for (float t = Dt; t <= 0.7f + 1e-4f; t += Dt)
        {
            var thorn = Thorn();
            if (t <= 0.6f + 1e-4f)
                hand = Vector3.Lerp(from, thorn, Smooth(t / 0.6f));
            var now = Sample(hand, thorn);
            intent.Update(
                Vector3.Distance(hand, thorn) < 0.1f,
                SlotIntent.ReachedIn(was, now, Dt),
                MathF.Max(0f, (t - 0.6f) / 0.1f)
            );
            was = now;
            var right = TorsoAxisTests.Hand(0f, hand.X, hand.Z, hand.Y);
            turn.Update(In(0f, left, right, frozen: holds && intent.Holds), Dt);
        }
        float off = Vector3.Distance(hand, Thorn());
        if (holds)
        {
            Assert.True(off < 0.05f, $"{off} m off at {turn.Heading} degrees");
            Assert.InRange(turn.Heading, -15f, 5f);
        }
        else
            Assert.True(off > 0.1f, $"only {off} m off at {turn.Heading} degrees");
    }

    [Fact]
    public void ARigTurn_TurnsBothHeadings()
    {
        var turn = Standing();
        turn.Update(Down(100f), Dt);
        Assert.Equal(25f, turn.Heading, 3);
        turn.Update(Down(145f, rigTurn: 45f), Dt);
        Assert.Equal(70f, turn.Heading, 3);
        Assert.Equal(45f, turn.Hips, 3);
    }

    [Fact]
    public void NotFree_CatchesBothUpFast_AndIgnoresTheLookDown()
    {
        // The stick or a walk moves the body along its look, and the air has no feet to load.
        var turn = Standing();
        var inputs = In(70f, Hanging(0f, -1f), Hanging(0f, 1f), free: false, lookDown: true);
        float t = turn.Heading,
            h = turn.Hips;
        for (int i = 0; i < 6; i++)
        {
            turn.Update(inputs, Dt);
            Assert.InRange(turn.Heading - t, 0f, turn.CatchUpRate * Dt + 1e-3f);
            Assert.InRange(turn.Hips - h, 0f, turn.CatchUpRate * Dt + 1e-3f);
            t = turn.Heading;
            h = turn.Hips;
        }
        Assert.Equal(70f, turn.Heading, 3);
        Assert.Equal(70f, turn.Hips, 3);
    }

    [Fact]
    public void AStepUnderTwoHands_KeepsTheChestOnTheHands()
    {
        // A stance push under a two-hand hold keeps the standing rules; a stick walk still catches up to the look (#269).
        var left = Extended(0f, -1f);
        var right = Extended(0f, 1f);
        var step = new HoldInputs
        {
            Grounded = true,
            Upright = true,
            MoveInput = true,
            WaterBlend = 1f,
            SinceFallSlide = 10f,
            SinceBounce = 10f,
            SlopeDeg = 5f,
            MaxSlopeDeg = 50f,
        };

        var turn = Standing();
        Hold(turn, In(51f, left, right), 1f);
        float heading = turn.Heading,
            hips = turn.Hips;
        Hold(turn, In(51f, left, right, free: HoldGate.TurnFree(step, true)), 0.16f);
        Assert.InRange(MathF.Abs(Delta(heading, turn.Heading)), 0f, 1f);
        Assert.InRange(MathF.Abs(Delta(hips, turn.Hips)), 0f, 1f);

        turn = Standing();
        Hold(turn, In(51f, left, right), 1f);
        Hold(turn, In(51f, left, right, free: HoldGate.TurnFree(step, false)), 0.16f);
        Assert.Equal(51f, turn.Heading, 0.1f);
    }

    [Fact]
    public void AHeadJump_DragsTheHips_AndTheChestStaysWithinTwistMax()
    {
        var turn = Standing();
        float hips = turn.Hips;
        for (int i = 0; i < 100; i++)
        {
            turn.Update(Down(170f), Dt);
            // Past the waist's give the chest drags the hips, at most as fast as it turns itself (#199).
            Assert.InRange(MathF.Abs(Delta(hips, turn.Hips)), 0f, BodyTurn.TorsoRate * Dt + 1e-3f);
            Assert.InRange(MathF.Abs(turn.Twist), 0f, BodyTurn.TwistMax + 1e-3f);
            hips = turn.Hips;
        }
        // The neck limit brought the chest to 95, the clamp held it to 90 until the hips came.
        Assert.Equal(95f, turn.Heading, 3);
        Assert.Equal(95f - BodyTurn.TwistLimit, turn.Hips, 3);
    }

    [Fact]
    public void TheTwistClamp_HoldsTheChestOverTheHips()
    {
        var turn = Standing();
        turn.Update(Down(179f), Dt);
        Assert.Equal(BodyTurn.TwistMax, turn.Twist, 3);
    }

    [Theory]
    [InlineData(60f)]
    [InlineData(100f)]
    public void AGlance_UnderStillHands_LeavesTheHips(float angle)
    {
        // vr.45b's hands fixed ahead while the head glances: the neck may take the chest, the feet stay.
        var turn = Standing();
        var left = Extended(0f, -1f);
        var right = Extended(0f, 1f);
        for (float t = 0f; t < 1.7f + 2f; t += Dt)
        {
            float k =
                t < 0.6f ? Smooth(t / 0.6f)
                : t < 1.1f ? 1f
                : 1f - Smooth((t - 1.1f) / 0.6f);
            turn.Update(In(angle * k, left, right), Dt);
            Assert.InRange(MathF.Abs(turn.Hips), 0f, 0.5f);
        }
    }

    [Fact]
    public void ANaNLook_HoldsBothHeadings_ButTheRigStillTurnsThem()
    {
        var turn = Standing();
        turn.Update(Down(100f), Dt);
        Hold(turn, Down(float.NaN), 0.5f);
        Assert.Equal(25f, turn.Heading, 3);
        Assert.Equal(0f, turn.Hips);
        turn.Update(Down(float.NaN, rigTurn: 30f), Dt);
        Assert.Equal(55f, turn.Heading, 3);
        Assert.Equal(30f, turn.Hips, 3);

        var fresh = new BodyTurn();
        fresh.Update(Down(float.NaN), Dt);
        Assert.True(float.IsNaN(fresh.Heading));
    }

    [Fact]
    public void Reset_StandsOnTheNextLook()
    {
        var turn = Standing();
        turn.Update(Down(100f), Dt);
        turn.Reset();
        Assert.True(float.IsNaN(turn.Heading));
        Assert.True(float.IsNaN(turn.Hips));
        Assert.True(float.IsNaN(turn.Twist));
        turn.Update(Down(90f), Dt);
        Assert.Equal(90f, turn.Heading);
        Assert.Equal(90f, turn.Hips);
    }

    [Fact]
    public void Reset_DropsAWidenedNeck()
    {
        var turn = Standing();
        turn.Update(In(0f, Hanging(0f, -1f), Hanging(0f, 1f), frozen: true), Dt);
        turn.Reset();
        turn.Update(Down(0f), Dt);
        turn.Update(Down(90f), Dt);
        Assert.Equal(15f, turn.Heading, 3);
    }

    [Fact]
    public void AZeroStep_ChangesNothing()
    {
        var turn = Standing();
        turn.Update(Down(179f, free: false), 0f);
        Assert.Equal(0f, turn.Heading);
        Assert.Equal(0f, turn.Hips);
    }

    // vr.45b: the head eased over 0.6 s (SmoothStep) or turned at 20 deg/s, the hands at the logged offsets turned with
    // the head about the neck, each turn held 4 s, then back.

    sealed class Trace
    {
        public float MaxHipsStep;
        public float MaxTwist;
        public float MaxHipsRate;
        public float ChestAtHipsStart = float.NaN;
    }

    static Trace Leg(BodyTurn turn, float from, float to, float seconds, float hold, float dt = Dt)
    {
        var trace = new Trace();
        for (float t = 0f; t < seconds + hold - 1e-4f; t += dt)
        {
            float look = from + (to - from) * Smooth((t + dt) / seconds);
            Step(turn, look, dt, trace);
        }
        return trace;
    }

    static void Step(BodyTurn turn, float look, float dt, Trace trace)
    {
        float hips = turn.Hips;
        turn.Update(In(look, Extended(look, -1f), Extended(look, 1f)), dt);
        float step = MathF.Abs(Delta(hips, turn.Hips));
        trace.MaxHipsStep = MathF.Max(trace.MaxHipsStep, step);
        trace.MaxHipsRate = MathF.Max(trace.MaxHipsRate, step / dt);
        trace.MaxTwist = MathF.Max(trace.MaxTwist, MathF.Abs(turn.Twist));
        if (step > 1e-4f && float.IsNaN(trace.ChestAtHipsStart))
            trace.ChestAtHipsStart = MathF.Abs(Delta(hips, turn.Heading));
    }

    static BodyTurn Rest(float dt = Dt)
    {
        var turn = new BodyTurn();
        var trace = new Trace();
        for (int i = 0; i < 10; i++)
            Step(turn, 0f, dt, trace);
        return turn;
    }

    [Theory]
    [InlineData(24f)]
    [InlineData(-24f)]
    public void Vr45b_ATurnUnderTheTwistLimit_TwistsTheChestAndLeavesTheFeet(float to)
    {
        var turn = Rest();
        Leg(turn, 0f, to, 0.6f, 4f);
        Assert.Equal(0f, turn.Hips, 0.5f);
        Assert.InRange(MathF.Abs(Delta(turn.Heading, to)), 0f, 6f);
        Leg(turn, to, 0f, 0.6f, 4f);
        Assert.Equal(0f, turn.Hips, 0.5f);
        Assert.InRange(MathF.Abs(turn.Heading), 0f, 6f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void A40DegreeTurn_StepsTheHipsTo25UnderTheChest(float side)
    {
        // The scout's shoulders swing 0.17 m off the view at a 40 degree twist; at 25 the lean can still bring them
        // back with about a 10 degree tilt (#183), so the feet step from there.
        var turn = Rest();
        Leg(turn, 0f, side * 40f, 0.6f, 4f);
        Assert.Equal(25f, BodyTurn.TwistLimit);
        Assert.Equal(side * 25f, turn.Twist, 0.5f);
        Assert.Equal(turn.Heading - side * 25f, turn.Hips, 0.5f);
    }

    // How far the chest trails the look and the twist peak at WaistRate 240 (61.3/90, 29.7/90, 17.8/90, 10.9/62.3), with
    // 3 degrees to spare. At 120 the chest trailed 40 in 0.6 s and 53 in 0.45 s.
    [Theory]
    [InlineData(0.3f, 64f, BodyTurn.TwistMax)]
    [InlineData(0.45f, 33f, BodyTurn.TwistMax)]
    [InlineData(0.6f, 21f, BodyTurn.TwistMax)]
    [InlineData(1f, 14f, 65f)]
    public void AFastHalfTurn_LeavesTheChestUnderTheHead(
        float seconds,
        float mostBehind,
        float mostTwist
    )
    {
        // vr.655 (#199): the hips stepped at 120 degrees a second, 131 behind the head, and held the chest, which leads
        // them by 90 at most, 36 behind the hands. The hand then went round the outside of the shoulder, and the forearm
        // reached the head. A waist gives about 60 in a hurry; past that the feet come along, at most WaistRate: at the
        // chest's own 540 a step turned the legs 8.7 degrees and lifted a foot 0.013-0.025 m (vr.45b, #384).
        var turn = Rest();
        var trace = new Trace();
        float behind = 0f;
        for (float t = 0f; t < seconds + 2f; t += Dt)
        {
            float look = 180f * Smooth(t / seconds);
            Step(turn, look, Dt, trace);
            behind = MathF.Max(behind, MathF.Abs(Delta(turn.Heading, look)));
        }
        Assert.InRange(behind, 0f, mostBehind);
        Assert.InRange(trace.MaxHipsStep, 0f, BodyTurn.WaistRate * Dt + 1e-3f);
        Assert.InRange(trace.MaxTwist, 0f, mostTwist + 1e-3f);
        Assert.InRange(MathF.Abs(Delta(turn.Heading, 180f)), 0f, 6f);
        Assert.InRange(MathF.Abs(turn.Twist), 0f, BodyTurn.TwistLimit + 1f);
    }

    /// <summary>A 180 with both hands <paramref name="distance"/> from the neck at <paramref name="aside"/> degrees either
    /// side, eased over <paramref name="seconds"/> and held 4 s, as the game plays it: a frame's physics steps read the pose
    /// of the frame before, the hands come <paramref name="lag"/> frames late and one frame may last
    /// <paramref name="hitch"/> s. The chest's gap to the look on every step, and the first step after the spin.</summary>
    static (List<float> Gaps, int Over) Spin(
        float seconds,
        float fps,
        float hitch,
        int lag,
        float to,
        float distance,
        float aside
    )
    {
        var turn = new BodyTurn();
        var looks = new List<float> { 0f, 0f };
        var gaps = new List<float>();
        void Physics()
        {
            float look = looks[^1];
            float hands = looks[looks.Count - 1 - lag];
            turn.Update(
                In(
                    look,
                    TorsoAxisTests.At(hands - aside, distance),
                    TorsoAxisTests.At(hands + aside, distance)
                ),
                Dt
            );
            gaps.Add(Delta(turn.Heading, look));
        }
        for (int i = 0; i < 25; i++)
            Physics();
        int over = -1;
        float stepped = 0f;
        for (float t = 0f; t < seconds + 4f; )
        {
            bool late = hitch > 0f && t > 0.35f * seconds;
            t += late ? hitch : 1f / fps;
            if (late)
                hitch = 0f;
            for (; stepped + Dt <= t; stepped += Dt)
                Physics();
            looks.Add(to * Smooth(t / seconds));
            // The hands' last pose is in from the frame after.
            if (over < 0 && t > seconds + (1 + lag) / fps)
                over = gaps.Count;
        }
        return (gaps, over);
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.4f)]
    [InlineData(0.6f)]
    [InlineData(1f)]
    public void AFastSpin_WithBothHandsOut_BringsTheChestRound(float seconds)
    {
        // The chest stayed 72-75 degrees behind until a hand or the stick moved (#183): the far hand, behind the shoulder
        // line of a chest that far round, said nothing, and the near one held the chest inside its slack.
        foreach (float fps in new[] { 72f, 25f })
        foreach (float hitch in new[] { 0f, 0.13f })
        foreach (int lag in new[] { 0, 1 })
        foreach (float to in new[] { 180f, -180f })
        foreach (float distance in new[] { 0.40f, 0.45f, 0.5f, 0.6f })
        foreach (float aside in new[] { 25f, 37f, 50f })
        {
            string at =
                $"{to} in {seconds} s at {fps} fps, hitch {hitch}, lag {lag}, hands {distance} m at {aside}";
            var (gaps, over) = Spin(seconds, fps, hitch, lag, to, distance, aside);
            int back = gaps.FindLastIndex(g => MathF.Abs(g) > 6f) + 1 - over;
            // The slowest before the fix that came back at all, hands at 0.40 m and 25 degrees, took 1.5 s.
            Assert.True(back * Dt <= 1.6f, $"{at}: {gaps[^1]} degrees off after 4 s");
            for (int i = over + 1; i < gaps.Count; i++)
            {
                // No snap: at most what an ordinary 180 in 0.6 s does to the chest, 470 degrees a second and 4640 a second
                // squared. No jitter: the gap only closes, and never past the look.
                float step = MathF.Abs(gaps[i - 1]) - MathF.Abs(gaps[i]);
                Assert.True(step is > -0.01f and < 470f * Dt, $"{at}: a step of {step} degrees");
                Assert.True(gaps[i] * gaps[over] > -0.01f, $"{at}: past the look, {gaps[i]}");
                if (i < over + 2)
                    continue;
                float before = MathF.Abs(gaps[i - 2]) - MathF.Abs(gaps[i - 1]);
                Assert.True(
                    MathF.Abs(step - before) < 4640f * Dt * Dt,
                    $"{at}: steps of {before} and {step} degrees"
                );
            }
        }
    }

    [Theory]
    [InlineData(0.4f)]
    [InlineData(4f)]
    public void HandsCloseToTheBody_LeaveTheChestToTheNeck_AtAnySpeed(float seconds)
    {
        // Under TorsoAxis.ExtendZero a hand says nothing about the chest, after a fast spin as after a slow one.
        foreach (float aside in new[] { 25f, 37f, 50f })
            Assert.Equal(
                BodyTurn.NeckLimit,
                Spin(seconds, 72f, 0f, 1, 180f, 0.30f, aside).Gaps[^1],
                0.01f
            );
    }

    [Fact]
    public void ANoisySpin_BringsTheChestRound_WithNoSwinging()
    {
        // A centimetre on each hand and a degree on the look, every step, with the hands also at the rule's edges: their line
        // up to 24 degrees off the look (LookZero 25) and close before the neck. Past the spin the chest goes one way.
        foreach (
            var (left, right, distance) in new[]
            {
                (37f, 37f, 0.40f),
                (50f, 50f, 0.40f),
                (50f, 50f, 0.50f),
                (22f, 52f, 0.45f),
                (13f, 61f, 0.45f),
                (60f, 60f, 0.40f),
            }
        )
            for (int seed = 0; seed < 20; seed++)
            {
                string at = $"hands {distance} m at {left} and {right}, seed {seed}";
                var random = new Random(seed);
                float Noise() => (float)(random.NextDouble() * 2.0 - 1.0);
                TorsoHand Shaken(float heading)
                {
                    var hand = TorsoAxisTests.At(heading, distance);
                    hand.Level += new Vector2(Noise(), Noise()) * 0.01f;
                    return hand;
                }
                var turn = Standing();
                float farthest = float.NegativeInfinity;
                for (float t = -0.5f; t < 6f; t += Dt)
                {
                    float look = 180f * Smooth(t / 0.4f);
                    turn.Update(In(look + Noise(), Shaken(look - left), Shaken(look + right)), Dt);
                    if (t < 0.44f)
                        continue;
                    float way = Delta(0f, turn.Heading);
                    way = way < -90f ? way + 360f : way;
                    farthest = MathF.Max(farthest, way);
                    // vr.45b's own hands waver 2.3 degrees under the same noise.
                    Assert.True(farthest - way < 2.5f, $"{at}: back from {farthest} to {way}");
                }
                Assert.InRange(MathF.Abs(Delta(turn.Heading, 180f)), 0f, 30f);
            }
    }

    public static TheoryData<float, float, float, float> Crossed()
    {
        // One hand crossed to the far side, the other wound back, behind the back or over the shoulder on that same side.
        var cases = new TheoryData<float, float, float, float>();
        foreach (float look in new[] { 75f, 94f, 110f })
        {
            cases.Add(look, 0.3f, -0.4f, -0.3f);
            cases.Add(look, 0.2f, -0.35f, -0.5f);
            cases.Add(look, 0.15f, -0.4f, -0.05f);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Crossed))]
    public void AHandReachingBack_BesideACrossedOne_TurnsTheChestNoFarther(
        float look,
        float x,
        float z,
        float rise
    )
    {
        // Looked at over the shoulder, these hands stand to the look as a fast spin's do, with the chest as far behind.
        // Nothing but how they got there tells them apart, and the chest ran to 94-105 degrees and stayed at 75 after.
        foreach (float side in new[] { 1f, -1f })
        {
            var turn = Standing();
            void Play(float from, float to, float reach)
            {
                for (float t = 0f; t < 2f; t += Dt)
                {
                    float k = reach * Smooth(t / 0.5f) + 1f - reach;
                    var crossed = TorsoAxisTests.Hand(
                        0f,
                        side * (-0.25f + 0.6f * k),
                        0.49f - 0.14f * k
                    );
                    var back = TorsoAxisTests.Hand(
                        0f,
                        side * (0.25f + (x - 0.25f) * k),
                        0.49f + (z - 0.49f) * k,
                        rise
                    );
                    turn.Update(
                        In(side * (from + (to - from) * Smooth(t / 0.6f)), crossed, back),
                        Dt
                    );
                }
            }
            Play(0f, look, 1f);
            Assert.InRange(
                side * turn.Heading,
                0f,
                MathF.Max(10.5f, look - BodyTurn.NeckLimit + 1f)
            );
            Play(look, 0f, 0f);
            Assert.InRange(side * turn.Heading, 0f, 36f);
        }
    }

    [Fact]
    public void OrdinaryTurns_AreNotTouchedByTheFastSpinsRule()
    {
        // On every step the target is the same, to the bit, with the rule and without it, so the whole trace is: hands at
        // the sides, ahead, in a two-hand hold, one hand out, arms out (#387), and the arm sweep's leaning sides.
        static TorsoHand H(float frame, float x, float z, float rise) =>
            TorsoAxisTests.Hand(frame, x, z, rise);
        var hands = new (string Name, Func<float, TorsoHand> Left, Func<float, TorsoHand> Right)[]
        {
            ("at the sides", f => Hanging(f, -1f), f => Hanging(f, 1f)),
            ("ahead", f => Extended(f, -1f), f => Extended(f, 1f)),
            ("two-hand hold", f => H(f, -0.2f, 0.45f, -0.3f), f => H(f, 0.2f, 0.45f, -0.3f)),
            ("one out", f => Hanging(f, -1f), f => Side(f, 1f)),
            ("one ahead", f => Hanging(f, -1f), f => Extended(f, 1f)),
            ("arms out", f => H(f, -0.7f, 0f, -0.2f), f => H(f, 0.7f, 0f, -0.2f)),
            ("sides, leaning", f => H(f, -0.22f, 0f, -0.6f), f => H(f, 0.22f, 0f, -0.6f)),
            ("near the body", f => H(f, -0.18f, 0.24f, -0.3f), f => H(f, 0.18f, 0.24f, -0.3f)),
        };
        foreach (var (name, left, right) in hands)
        foreach (float angle in new[] { 24f, 70f, 90f, 180f, -24f, -70f, -90f, -180f })
        foreach (float rate in new[] { 20f, 90f, 180f, 300f })
        foreach (bool glance in new[] { false, true })
        {
            var turn = Standing();
            float seconds = MathF.Abs(angle) / rate * 1.5f;
            for (float t = 0f; t < seconds + 1f; t += Dt)
            {
                float look = angle * Smooth(t / seconds);
                var inputs = In(look, left(glance ? 0f : look), right(glance ? 0f : look));
                float with = TorsoAxis.Target(
                    inputs.Left,
                    inputs.Right,
                    turn.Heading,
                    look,
                    out float sureWith,
                    asOne: true
                );
                float without = TorsoAxis.Target(
                    inputs.Left,
                    inputs.Right,
                    turn.Heading,
                    look,
                    out float sure
                );
                Assert.True(
                    with.Equals(without) && sureWith.Equals(sure),
                    $"{name}, {(glance ? "glance" : "turn")} {angle} at {rate}: {without} -> {with} at {look}"
                );
                turn.Update(inputs, Dt);
            }
        }
    }

    [Fact]
    public void ATwoHandHold_TurnsTheChestAsItDidBeforeTheFastSpinsRule()
    {
        // Step by step what Target gives without the rule, to the bit: every width and reach of a hold, every speed.
        foreach (float aside in new[] { 0.12f, 0.15f, 0.2f, 0.25f, 0.3f })
        foreach (float ahead in new[] { 0.30f, 0.33f, 0.36f, 0.40f, 0.45f, 0.49f })
        foreach (float angle in new[] { 24f, -45f, 70f, -90f, 90f, 135f, 180f, -180f })
            for (float rate = 20f; rate <= 500f; rate += 20f)
            {
                var turn = Standing();
                float seconds = MathF.Abs(angle) / rate * 1.5f;
                for (float t = 0f; t < seconds + 2f; t += Dt)
                {
                    float look = angle * Smooth(t / seconds);
                    var inputs = In(
                        look,
                        TorsoAxisTests.Hand(look, -aside, ahead),
                        TorsoAxisTests.Hand(look, aside, ahead)
                    );
                    inputs.TwoHand = true;
                    float before = turn.Heading;
                    TorsoAxis.Target(inputs.Left, inputs.Right, before, look, out float sure);
                    turn.Update(inputs, Dt);
                    Assert.True(
                        turn.AxisWeight.Equals(sure),
                        $"{aside}/{ahead} m, {angle} at {rate}: {sure} -> {turn.AxisWeight} at {look}"
                    );
                }
            }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TakingOrLettingGoOfATwoHandHold_MidTurn_ChangesNothingAtOnce(bool taking)
    {
        // At every moment of a fast spin and of the way back: the chest goes on as if the hold had not changed, so
        // neither its target nor its speed jumps.
        for (float at = 0f; at < 2f; at += Dt)
        {
            var turn = Standing();
            var same = Standing();
            for (float t = -0.5f; t < 4f; t += Dt)
            {
                float look = 180f * Smooth(t / 0.4f);
                var inputs = In(
                    look,
                    TorsoAxisTests.At(look - 37f, 0.4f),
                    TorsoAxisTests.At(look + 37f, 0.4f)
                );
                inputs.TwoHand = !taking;
                same.Update(inputs, Dt);
                inputs.TwoHand = taking == t >= at;
                turn.Update(inputs, Dt);
                if (t < at || t >= at + Dt)
                    continue;
                Assert.True(
                    turn.Heading.Equals(same.Heading) && turn.AxisWeight.Equals(same.AxisWeight),
                    $"{(taking ? "taken" : "let go")} at {at}: {same.Heading} -> {turn.Heading}"
                );
            }
        }
    }

    [Theory]
    [InlineData(90f, 0.6f)]
    [InlineData(180f, 1.5f)]
    public void Vr45b_ABigTurn_StepsTheFeetAtRate(float angle, float seconds)
    {
        var turn = Rest();
        foreach (var (from, to) in new[] { (0f, angle), (angle, 0f) })
        {
            var trace = Leg(turn, from, to, seconds, 4f);
            Assert.InRange(trace.MaxHipsStep, 0f, turn.Rate * Dt + 1e-3f);
            Assert.InRange(trace.MaxTwist, 0f, BodyTurn.TwistMax + 1e-3f);
            Assert.InRange(MathF.Abs(Delta(turn.Heading, to)), 0f, 6f);
            Assert.InRange(MathF.Abs(turn.Twist), 0f, BodyTurn.TwistLimit + 1f);
        }
    }

    [Fact]
    public void Vr45b_ASlow70_StartsTheFeetOnlyPastTheTwistLimit()
    {
        var turn = Rest();
        var trace = new Trace();
        for (float look = 20f * Dt; look <= 70f + 1e-3f; look += 20f * Dt)
            Step(turn, look, Dt, trace);
        for (float t = 0f; t < 4f; t += Dt)
            Step(turn, 70f, Dt, trace);
        Assert.InRange(trace.ChestAtHipsStart, BodyTurn.TwistLimit, BodyTurn.TwistLimit + 1f);
        Assert.InRange(trace.MaxHipsRate, 0f, 21f);
        Assert.InRange(MathF.Abs(Delta(turn.Heading, 70f)), 0f, 6f);

        var back = new Trace();
        for (float look = 70f - 20f * Dt; look >= -1e-3f; look -= 20f * Dt)
            Step(turn, look, Dt, back);
        for (float t = 0f; t < 4f; t += Dt)
            Step(turn, 0f, Dt, back);
        Assert.InRange(back.MaxHipsRate, 0f, 21f);
        Assert.InRange(MathF.Abs(turn.Heading), 0f, 6f);
        Assert.InRange(MathF.Abs(turn.Twist), 0f, BodyTurn.TwistLimit + 1f);
    }

    [Fact]
    public void TheModel_ReadsTheSameAtAnyStep()
    {
        var fine = Rest(0.01f);
        var coarse = Rest(0.02f);
        Leg(fine, 0f, 90f, 0.6f, 1f, 0.01f);
        Leg(coarse, 0f, 90f, 0.6f, 1f, 0.02f);
        Assert.InRange(MathF.Abs(Delta(fine.Heading, coarse.Heading)), 0f, 1f);
        Assert.InRange(MathF.Abs(Delta(fine.Hips, coarse.Hips)), 0f, 1f);

        var a = Standing();
        var b = Standing();
        Hold(a, In(0f, Hanging(0f, -1f), Side(0f, 1f)), 0.3f, 0.01f);
        Hold(b, In(0f, Hanging(0f, -1f), Side(0f, 1f)), 0.3f, 0.02f);
        Assert.InRange(MathF.Abs(Delta(a.Heading, b.Heading)), 0f, 1f);
        Assert.InRange(MathF.Abs(Delta(a.Hips, b.Hips)), 0f, 1f);
    }

    [Fact]
    public void RebaseRig_CountsNoTurn_TheHeadingsStay()
    {
        // A recenter, a takeover's restore or a static view writes the rig's yaw: no player turn.
        var turn = new BodyTurn();
        turn.Update(Down(0f, rigTurn: turn.TurnRig(10f)), Dt);
        turn.RebaseRig(10f, 70f);
        Assert.Equal(0f, turn.TurnRig(70f));
        Assert.Equal(0f, turn.Heading);
        Assert.Equal(0f, turn.Hips);
    }

    [Fact]
    public void RebaseRig_KeepsATurnNotYetCounted_OnBothHeadings()
    {
        var turn = new BodyTurn();
        turn.Update(Down(0f, rigTurn: turn.TurnRig(10f)), Dt);
        turn.RebaseRig(40f, 70f);
        Assert.Equal(30f, turn.Heading, 3);
        Assert.Equal(30f, turn.Hips, 3);
        Assert.Equal(0f, turn.TurnRig(70f));
    }

    [Fact]
    public void LookAt_TurnsALookWrittenBeforeARigTurn()
    {
        Assert.Equal(40f, BodyTurn.LookAt(10f, 0f, 30f), 3);
        Assert.Equal(10f, BodyTurn.LookAt(10f, float.NaN, 30f));
        Assert.Equal(0f, BodySlotLayout.DeltaAngle(BodyTurn.LookAt(350f, 0f, 20f), 10f), 3);
    }

    [Fact]
    public void TheRigsYaw_TurnsTheBodyOnce_AndNowBetweenSteps()
    {
        // The heading changes on a physics step and the pose reads it on every frame: read late, a 45 degree snap reads as
        // a 17 degree lean (run U2). Counted twice, the body ends past the look.
        var turn = new BodyTurn();
        turn.Update(Down(0f, rigTurn: turn.TurnRig(10f)), Dt);
        Assert.Equal(40f, turn.HeadingAt(50f));
        turn.Update(Down(40f, rigTurn: turn.TurnRig(50f)), Dt);
        Assert.Equal(40f, turn.Heading);
        Assert.Equal(40f, turn.HeadingAt(50f));
        Assert.Equal(25f, turn.HeadingAt(35f));
        Assert.Equal(50f, turn.RigYaw);
    }

    [Fact]
    public void TheRigsYaw_KeepsCounting_ThroughAReset()
    {
        // Climbing leaves the heading unset while the rig still turns: the first step back must not take that for a turn.
        var turn = new BodyTurn();
        turn.Update(Down(0f, rigTurn: turn.TurnRig(0f)), Dt);
        turn.Reset();
        Assert.True(float.IsNaN(turn.HeadingAt(90f)));
        turn.TurnRig(90f);
        turn.Update(Down(90f, rigTurn: turn.TurnRig(90f)), Dt);
        Assert.Equal(90f, turn.HeadingAt(90f));
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, 6f, 0f)]
    [InlineData(0f, -6f, 0f)]
    [InlineData(0f, 70f, 64f)]
    [InlineData(0f, -70f, -64f)]
    [InlineData(170f, -170f, 14f)]
    public void TheHead_TakesTheLook_PastTheEyeSamplesBand(float heading, float look, float neck)
    {
        Assert.Equal(neck, BodyTurn.HeadOnNeck(heading, look), 3);
    }

    [Fact]
    public void WithoutAHeading_TheHeadStaysOnTheBody()
    {
        Assert.Equal(0f, BodyTurn.HeadOnNeck(float.NaN, 70f));
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(-3f)]
    public void ATwistUnderMoveInput_IsBeingClosed(float twist) =>
        Assert.True(BodyTurn.ClosingTwist(false, twist));

    [Theory]
    [InlineData(0f)]
    [InlineData(0.2f)]
    [InlineData(float.NaN)]
    public void WalkingWithNoTwistLeft_ClosesNone(float twist) =>
        // A real head never holds still, so the hips keep following the look through a whole walk: that is no twist
        // being closed, and the twist's lean must let go there (it stayed bent 12 degrees until the player stopped).
        Assert.False(BodyTurn.ClosingTwist(false, twist));

    [Fact]
    public void ATwistOfHalfADegree_IsTheLeastThatIsStillBeingClosed()
    {
        Assert.Equal(0.5f, BodyTurn.ClosedTwist);
        Assert.True(BodyTurn.ClosingTwist(false, 0.5f));
        Assert.False(BodyTurn.ClosingTwist(false, -0.49f));
    }

    [Fact]
    public void AStandingTwist_IsHeldNotClosed() => Assert.False(BodyTurn.ClosingTwist(true, 25f));
}
