namespace PeakXR.Core.Tests;

public class ArmTwistTests
{
    static readonly Vector3 Axis = Vector3.UnitY;
    const float Deg = MathF.PI / 180f;

    static Quaternion About(Vector3 axis, float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * Deg);

    static float Degrees(float radians) => radians / Deg;

    /// <summary>The same rotation within 1e-3 on two rotated basis vectors (about 0.06 degrees); an angle from
    /// acos cannot resolve that in single precision.</summary>
    static void SameHand(Quaternion expected, Quaternion actual)
    {
        TestUtil.Near(
            Vector3.Transform(Vector3.UnitX, expected),
            Vector3.Transform(Vector3.UnitX, actual),
            1e-3f
        );
        TestUtil.Near(Vector3.Transform(Axis, expected), Vector3.Transform(Axis, actual), 1e-3f);
    }

    [Fact]
    public void TwistAngle_PureTwist_IsTheAngle()
    {
        TestUtil.Near(60f, Degrees(ArmTwist.TwistAngle(About(Axis, 60f), Axis)), 0.01f);
        TestUtil.Near(-135f, Degrees(ArmTwist.TwistAngle(About(Axis, -135f), Axis)), 0.01f);
    }

    [Fact]
    public void TwistAngle_NegatedQuaternion_TakesTheShortWay()
    {
        var q = About(Axis, 100f);
        var negated = Quaternion.Negate(q);
        TestUtil.Near(100f, Degrees(ArmTwist.TwistAngle(negated, Axis)), 0.01f);
        // 250 degrees one way is 110 the other.
        TestUtil.Near(-110f, Degrees(ArmTwist.TwistAngle(About(Axis, 250f), Axis)), 0.01f);
    }

    [Fact]
    public void Decompose_SwingThenTwist_RecomposesWithASwingOffTheAxis()
    {
        var q = Quaternion.Multiply(About(Vector3.UnitX, 30f), About(Axis, 70f));
        ArmTwist.Decompose(q, Axis, out var swing, out var twist);
        TestUtil.SameRotation(q, Quaternion.Multiply(swing, twist), 0.05f);
        TestUtil.Near(70f, Degrees(ArmTwist.TwistAngle(twist, Axis)), 0.05f);
        TestUtil.Near(0f, Vector3.Dot(new Vector3(swing.X, swing.Y, swing.Z), Axis), 1e-4f);
    }

    [Fact]
    public void Decompose_HalfTurnSwing_GivesNoTwist()
    {
        ArmTwist.Decompose(About(Vector3.UnitX, 180f), Axis, out var swing, out var twist);
        TestUtil.SameRotation(Quaternion.Identity, twist);
        TestUtil.SameRotation(About(Vector3.UnitX, 180f), swing);
    }

    [Theory]
    [InlineData(0f, 50f, 50f)]
    [InlineData(170f, -175f, 185f)]
    [InlineData(-170f, 175f, -185f)]
    [InlineData(220f, -130f, -130f)]
    [InlineData(-220f, 130f, 130f)]
    public void Unwrap_StaysContinuousUntilPastTheHysteresis(float previous, float raw, float want)
    {
        TestUtil.Near(want, Degrees(ArmTwist.Unwrap(raw * Deg, previous * Deg)), 0.01f);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, 0f)]
    [InlineData(100f, 0f, 100f, 0f)]
    [InlineData(-80f, 0f, -80f, 0f)]
    [InlineData(150f, 0f, 110f, 40f)]
    [InlineData(-225f, 0f, -110f, -115f)]
    // The scout's left elbow rests 31 degrees off its bind pose: the forearm has that much more room one way.
    [InlineData(150f, -31f, 141f, 9f)]
    [InlineData(-150f, -31f, -79f, -71f)]
    // An elbow read past half the cap (a folded elbow has no steady roll) counts as half the cap.
    [InlineData(40f, 170f, 40f, 0f)]
    [InlineData(-40f, -170f, -40f, 0f)]
    public void Split_GivesTheForearmTheTwistUntilTheElbowIsFull(
        float total,
        float elbow,
        float forearm,
        float wrist
    )
    {
        ArmTwist.Split(total * Deg, elbow * Deg, out var f, out var w);
        TestUtil.Near(forearm, Degrees(f), 0.01f);
        TestUtil.Near(wrist, Degrees(w), 0.01f);
    }

    const float Tick = 1f / 50f;

    [Fact]
    public void Spread_WristRolled100_KeepsTheHandAndLeavesTheWristUntwisted()
    {
        var swing = About(new Vector3(1f, 0f, 0.4f), 35f);
        var relative = Quaternion.Multiply(swing, About(Axis, 100f));
        var state = default(ArmTwist.TwistState);
        var wrist = ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var roll);
        TestUtil.SameRotation(relative, Quaternion.Multiply(roll, wrist), 0.05f);
        TestUtil.Near(100f, Degrees(ArmTwist.TwistAngle(roll, Axis)), 0.05f);
        TestUtil.Near(0f, Degrees(ArmTwist.TwistAngle(wrist, Axis)), 0.05f);
        TestUtil.Near(100f, Degrees(state.Total), 0.05f);
    }

    [Fact]
    public void Spread_ElbowAlreadyRolled_GivesTheForearmTheRoomLeft()
    {
        // The hands hanging at the sides: 150 degrees off the forearm's animated roll, the elbow 31 the other way.
        var relative = Quaternion.Multiply(About(Vector3.UnitX, 60f), About(Axis, 150f));
        var state = default(ArmTwist.TwistState);
        var wrist = ArmTwist.Spread(relative, Axis, -31f * Deg, ref state, 1f, out var roll);
        SameHand(relative, Quaternion.Multiply(roll, wrist));
        TestUtil.Near(141f, Degrees(state.Forearm), 0.05f);
        TestUtil.Near(9f, Degrees(ArmTwist.TwistAngle(wrist, Axis)), 0.05f);
    }

    [Fact]
    public void Spread_PastTheRange_CapsTheForearmAndKeepsTheHand()
    {
        var swing = About(Vector3.UnitZ, 40f);
        var relative = Quaternion.Multiply(swing, About(Axis, 200f));
        var state = new ArmTwist.TwistState { Total = 170f * Deg };
        var wrist = ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var roll);
        var hand = Quaternion.Multiply(roll, wrist);
        TestUtil.Near(Vector3.Transform(Axis, relative), Vector3.Transform(Axis, hand), 1e-3f);
        TestUtil.Near(110f, Degrees(ArmTwist.TwistAngle(roll, Axis)), 0.05f);
        TestUtil.Near(90f, Degrees(ArmTwist.TwistAngle(wrist, Axis)), 0.05f);
        SameHand(relative, hand);
    }

    [Fact]
    public void Spread_RollSweptAcrossTheHalfTurn_NeverFlipsTheForearm()
    {
        var swing = About(Vector3.UnitX, 20f);
        var state = default(ArmTwist.TwistState);
        float lastRoll = 0f;
        // 2 degrees a step: the forearm follows all of it, never more.
        for (float a = 0f; a <= 220f; a += 2f)
        {
            var relative = Quaternion.Multiply(swing, About(Axis, a));
            ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var roll);
            float r = Degrees(ArmTwist.TwistAngle(roll, Axis));
            Assert.True(
                MathF.Abs(r - lastRoll) <= 2.5f,
                $"forearm roll jumped {lastRoll} -> {r} at {a}"
            );
            lastRoll = r;
        }
        // And back again without jumping the other way.
        for (float a = 220f; a >= -40f; a -= 2f)
        {
            var relative = Quaternion.Multiply(swing, About(Axis, a));
            ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var roll);
            float r = Degrees(ArmTwist.TwistAngle(roll, Axis));
            Assert.True(
                MathF.Abs(r - lastRoll) <= 2.5f,
                $"forearm roll jumped {lastRoll} -> {r} at {a}"
            );
            lastRoll = r;
        }
    }

    [Fact]
    public void Spread_HeldStillAtTheHalfTurn_DoesNotAlternate()
    {
        // Jitter of a degree around 180: the old path flipped between +180 and -180 every tick.
        var state = default(ArmTwist.TwistState);
        var relative = About(Axis, 170f);
        ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var first);
        float start = ArmTwist.TwistAngle(first, Axis);
        for (int i = 0; i < 40; i++)
        {
            relative = About(Axis, i % 2 == 0 ? 179.5f : 180.5f);
            ArmTwist.Spread(relative, Axis, 0f, ref state, 1f, out var roll);
            Assert.True(
                MathF.Abs(ArmTwist.TwistAngle(roll, Axis) - start) < 10f * Deg,
                $"forearm roll flipped at tick {i}"
            );
        }
    }

    [Fact]
    public void Spread_NoTwist_IsIdentityRoll()
    {
        var state = default(ArmTwist.TwistState);
        var swing = About(Vector3.UnitX, 45f);
        var wrist = ArmTwist.Spread(swing, Axis, 0f, ref state, 1f, out var roll);
        TestUtil.SameRotation(Quaternion.Identity, roll);
        TestUtil.SameRotation(swing, wrist);
    }

    /// <summary>The controller rolled from +180 to +270 (= -90) through the 225 degree wrap at 50 Hz: a 1.5 s
    /// smoothstep under a 20 degree swing, then held for 1 s. Yields the relative rotation per tick.</summary>
    static Quaternion WrapSweep(int tick)
    {
        const int SweepTicks = 75;
        float t = MathF.Min(tick, SweepTicks) / SweepTicks;
        float roll = 180f + 90f * t * t * (3f - 2f * t);
        return Quaternion.Multiply(About(Vector3.UnitX, 20f), About(Axis, roll));
    }

    const int WrapTicks = 75 + 50;

    /// <summary>Starts the sweep on the + side of the half turn, so it crosses the wrap at 225.</summary>
    static ArmTwist.TwistState WrapStart => new() { Total = MathF.PI };

    [Fact]
    public void Spread_WrapSweep_KeepsTheHandExactAndRateLimitsTheForearm()
    {
        var state = WrapStart;
        float step = ArmTwist.MaxRollRate * Tick + 1e-4f;
        float last = 0f;
        Quaternion wrist = Quaternion.Identity;
        Quaternion roll = Quaternion.Identity;
        for (int i = 0; i <= WrapTicks; i++)
        {
            var relative = WrapSweep(i);
            wrist = ArmTwist.Spread(relative, Axis, 0f, ref state, Tick, out roll);
            SameHand(relative, Quaternion.Multiply(roll, wrist));
            if (i == 0)
                TestUtil.Near(110f, Degrees(state.Forearm), 0.05f);
            else
                Assert.True(
                    MathF.Abs(state.Forearm - last) <= step,
                    $"forearm roll stepped {Degrees(state.Forearm - last)} at tick {i}"
                );
            last = state.Forearm;
        }
        ArmTwist.Split(-90f * Deg, 0f, out float f, out float w);
        TestUtil.Near(Degrees(f), Degrees(ArmTwist.TwistAngle(roll, Axis)), 0.05f);
        TestUtil.Near(Degrees(w), Degrees(ArmTwist.TwistAngle(wrist, Axis)), 0.05f);
    }

    [Fact]
    public void Spread_WrapSweepAt13Fps_StepsEachJointUnder45Degrees()
    {
        // The self-test judge reads the pose every 4th tick (13 fps) and compares the wrist roll with
        // Mathf.DeltaAngle. Worst seen: forearm 28.8 (the slew cap), wrist 35.9 (slew plus the controller's own roll).
        var state = WrapStart;
        float lastRoll = 0f,
            lastWrist = 0f,
            worstRoll = 0f,
            worstWrist = 0f;
        for (int i = 0; i <= WrapTicks; i++)
        {
            var wrist = ArmTwist.Spread(WrapSweep(i), Axis, 0f, ref state, Tick, out var roll);
            if (i % 4 != 0)
                continue;
            float r = Degrees(ArmTwist.TwistAngle(roll, Axis));
            float w = Degrees(ArmTwist.TwistAngle(wrist, Axis));
            if (i > 0)
            {
                worstRoll = MathF.Max(worstRoll, MathF.Abs(r - lastRoll));
                worstWrist = MathF.Max(worstWrist, MathF.Abs(DeltaAngle(lastWrist, w)));
            }
            lastRoll = r;
            lastWrist = w;
        }
        Assert.True(worstRoll <= 45f, $"forearm roll stepped {worstRoll} in a frame");
        Assert.True(worstWrist <= 45f, $"wrist twist stepped {worstWrist} in a frame");
    }

    [Fact]
    public void Spread_WrapSweep_PassesTheWristThroughAHalfTurnOnlyBriefly()
    {
        // With the hand pinned, forearm + wrist is the total twist (mod a turn), so taking the forearm from +110 to
        // the far side's roll must carry one joint through a half turn: the wrist, for as short a time as the
        // forearm's rate allows. Within 0.2 rad (11.5 degrees) of the half turn the wrist's drive cannot tell which
        // way to go; at 7.2 degrees a tick the 23 degrees of forearm travel that keep it there take 3-4 ticks.
        var state = WrapStart;
        int near = 0,
            first = -1,
            last = -1;
        float limit = Degrees(MathF.PI - 0.2f);
        for (int i = 0; i <= WrapTicks; i++)
        {
            var wrist = ArmTwist.Spread(WrapSweep(i), Axis, 0f, ref state, Tick, out _);
            if (MathF.Abs(Degrees(ArmTwist.TwistAngle(wrist, Axis))) <= limit)
                continue;
            near++;
            first = first < 0 ? i : first;
            last = i;
        }
        Assert.True(near > 0, "the sweep never wrapped");
        Assert.True(near <= 4, $"wrist within 11.5 degrees of a half turn for {near} ticks");
        Assert.Equal(near, last - first + 1);
    }

    /// <summary>Unity's Mathf.DeltaAngle: the shortest signed difference, degrees.</summary>
    static float DeltaAngle(float from, float to)
    {
        float d = (to - from) % 360f;
        if (d > 180f)
            d -= 360f;
        else if (d < -180f)
            d += 360f;
        return d;
    }

    [Fact]
    public void Spread_HalfTurnSwingJumpsTheTwist_MovesTheForearmOneStep()
    {
        // Near a half-turn swing the twist is ill-defined and the raw value jumps; only the forearm is slowed.
        var swing = About(Vector3.UnitX, 178f);
        var state = default(ArmTwist.TwistState);
        ArmTwist.Spread(
            Quaternion.Multiply(swing, About(Axis, 30f)),
            Axis,
            0f,
            ref state,
            Tick,
            out _
        );
        float before = state.Forearm;
        var relative = Quaternion.Multiply(swing, About(Axis, 170f));
        var wrist = ArmTwist.Spread(relative, Axis, 0f, ref state, Tick, out var roll);
        Assert.True(
            MathF.Abs(state.Forearm - before) <= ArmTwist.MaxRollRate * Tick + 1e-4f,
            $"forearm roll jumped {Degrees(state.Forearm - before)}"
        );
        SameHand(relative, Quaternion.Multiply(roll, wrist));
    }

    [Fact]
    public void Spread_AfterReset_SnapsTheForearm()
    {
        var state = default(ArmTwist.TwistState);
        for (int i = 0; i < 10; i++)
            ArmTwist.Spread(About(Axis, -100f), Axis, 0f, ref state, Tick, out _);
        state = default;
        ArmTwist.Spread(About(Axis, 120f), Axis, 0f, ref state, Tick, out var roll);
        TestUtil.Near(110f, Degrees(ArmTwist.TwistAngle(roll, Axis)), 0.05f);
        Assert.True(state.Ready);
    }

    /// <summary>A clip that swaps the arm's bend axis 122 degrees in one tick, as vr.628's free arm read when the room
    /// step's walk began (#289): the roll the arm shows goes there at the capped rate, the short way, and arrives.</summary>
    [Theory]
    [InlineData(20f, 142f)]
    [InlineData(94f, -38f)]
    [InlineData(170f, -100f)] // across the half turn
    public void FollowRoll_AClipsSwap_IsFollowedAtTheCappedRate(float from, float to)
    {
        const float dt = 1f / 60f;
        const float deg = MathF.PI / 180f;
        var state = default(ArmTwist.RollState);
        Assert.Equal(0f, ArmTwist.FollowRoll(ref state, from * deg, dt));
        float shown = from * deg,
            way = MathF.Abs(MathF.IEEERemainder(to - from, 360f)) * deg,
            travel = 0f;
        for (int i = 0; i < 90; i++)
        {
            float next = to * deg + ArmTwist.FollowRoll(ref state, to * deg, dt);
            float step = MathF.Abs(MathF.IEEERemainder(next - shown, 2f * MathF.PI));
            Assert.True(
                step <= ArmTwist.MaxClipRollRate * dt + 1e-4f,
                $"tick {i}: {step / deg} deg"
            );
            travel += step;
            shown = next;
        }
        TestUtil.Near(0f, MathF.IEEERemainder(shown - to * deg, 2f * MathF.PI), 1e-3f);
        TestUtil.Near(way, travel, 1e-2f);
    }

    /// <summary>The game runs the ragdoll's step again by hand at an equip (CharacterItems.cs:606, :619): the same
    /// tick moves nothing on, and the arm keeps the roll it showed.</summary>
    [Fact]
    public void FollowRoll_TheSameTickAgain_HoldsTheRollShown()
    {
        var state = default(ArmTwist.RollState);
        _ = ArmTwist.FollowRoll(ref state, 0.2f, 1f / 60f);
        TestUtil.Near(-1.5f, ArmTwist.FollowRoll(ref state, 1.7f, 0f), 1e-5f);
        TestUtil.Near(-1.5f, ArmTwist.FollowRoll(ref state, 1.7f, 0f), 1e-5f);
    }

    /// <summary>The elbow rolls read in the poses hands rest in (#388): what is left on the drawn elbow is the limit,
    /// and an elbow under it is drawn as it is.</summary>
    [Theory]
    [InlineData(110f, 36f, 65f)] // palm down
    [InlineData(-111f, 112f, -66f)] // hands at the sides
    [InlineData(-92f, 43f, -47f)] // rolled a quarter turn
    [InlineData(31f, 54f, 0f)] // the game's idle
    [InlineData(-45f, 30f, 0f)]
    [InlineData(0f, 0f, 0f)]
    public void UpperRoll_TakesWhatTheDrawnElbowCannotShow(float elbow, float bend, float upper) =>
        TestUtil.Near(upper, Degrees(ArmTwist.UpperRoll(elbow * Deg, bend * Deg)), 0.01f);

    /// <summary>All the way round and through the elbow's own wrap at a half turn, the upper arm never turns faster
    /// than the elbow's reading, at any bend.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(112f)]
    [InlineData(145f)]
    [InlineData(180f)]
    public void UpperRoll_OverAWholeTurn_NeverOutrunsTheElbow(float bend)
    {
        float last = ArmTwist.UpperRoll(-MathF.PI, bend * Deg);
        for (int d = -179; d <= 540; d++)
        {
            float elbow = MathF.IEEERemainder(d * Deg, 2f * MathF.PI);
            float roll = ArmTwist.UpperRoll(elbow, bend * Deg);
            Assert.True(MathF.Abs(roll - last) <= Deg + 1e-4f, $"{d} deg: {Degrees(roll - last)}");
            last = roll;
        }
    }

    /// <summary>A folded elbow's roll is noise multiplied by the bend, so the upper arm lets go of it on the way there,
    /// with no step.</summary>
    [Fact]
    public void UpperRoll_FoldingElbow_LetsGoSmoothly()
    {
        float last = ArmTwist.UpperRoll(110f * Deg, 0f);
        for (int bend = 1; bend <= 180; bend++)
        {
            float roll = ArmTwist.UpperRoll(110f * Deg, bend * Deg);
            Assert.InRange(last - roll, -1e-4f, 2.5f * Deg);
            last = roll;
        }
        TestUtil.Near(0f, last, 1e-5f);
    }

    /// <summary>An arm folded shut within a frame, and opened again: the drawn roll goes there and back at the capped
    /// rate and arrives.</summary>
    [Fact]
    public void FollowUpper_AnArmFoldedInAFrame_IsFollowedAtTheCappedRate()
    {
        const float dt = 1f / 72f;
        float elbow = 110f * Deg,
            shown = ArmTwist.UpperRoll(elbow, 0f);
        foreach (float bend in new[] { MathF.PI, 0f })
        {
            for (int i = 0; i < 20; i++)
            {
                float next = ArmTwist.FollowUpper(shown, elbow, bend, dt);
                Assert.InRange(MathF.Abs(next - shown), 0f, ArmTwist.MaxRollRate * dt + 1e-5f);
                shown = next;
            }
            TestUtil.Near(ArmTwist.UpperRoll(elbow, bend), shown, 1e-5f);
        }
    }

    /// <summary>A hand rolled a half turn and back at twice the forearm's rate: the drawn elbow and the drawn upper arm
    /// each move no faster than <see cref="ArmTwist.MaxRollRate"/>, and the elbow stays under its drawn limit.</summary>
    [Fact]
    public void UpperRoll_BehindSpread_KeepsTheRollRate()
    {
        const float start = -31f; // the scout's idle
        var state = default(ArmTwist.TwistState);
        ArmTwist.Spread(Quaternion.Identity, Axis, start * Deg, ref state, Tick, out _);
        float lastUpper = 0f,
            lastDrawn = start * Deg,
            step = ArmTwist.MaxRollRate * Tick + 1e-4f;
        for (int i = 0; i < 200; i++)
        {
            float hand = 180f * MathF.Sin(i * 0.08f);
            ArmTwist.Spread(About(Axis, hand), Axis, start * Deg, ref state, Tick, out _);
            float elbow = start * Deg + state.Forearm;
            float upper = ArmTwist.UpperRoll(elbow, 40f * Deg);
            Assert.InRange(MathF.Abs(upper - lastUpper), 0f, step);
            Assert.InRange(MathF.Abs(elbow - upper - lastDrawn), 0f, step);
            Assert.InRange(MathF.Abs(elbow - upper), 0f, ArmTwist.MaxDrawnElbow + 1e-4f);
            lastUpper = upper;
            lastDrawn = elbow - upper;
        }
    }
}
