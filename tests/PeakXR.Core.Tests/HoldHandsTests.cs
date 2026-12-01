namespace PeakXR.Core.Tests;

public class HoldHandsTests
{
    [Theory]
    [InlineData(true, true, true, true)]
    // The other hand only brushed it, or let go too: no handoff, the release drops or throws as usual.
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void PrimaryOpens_HandsOffOnlyToASecondHandStillGripping(
        bool twoHand,
        bool otherGripClosed,
        bool otherIsSecondHand,
        bool expected
    ) => Assert.Equal(expected, HoldHands.HandOff(twoHand, otherGripClosed, otherIsSecondHand));

    [Fact]
    public void Ease_StartsAtTheOldPoseAndSettles()
    {
        Assert.Equal(0f, HoldHands.Ease(0f, 0.25f));
        Assert.Equal(0.5f, HoldHands.Ease(0.125f, 0.25f), 4);
        Assert.Equal(1f, HoldHands.Ease(0.25f, 0.25f));
        Assert.Equal(1f, HoldHands.Ease(3f, 0.25f));
        Assert.Equal(1f, HoldHands.Ease(-1f, 0.25f));
        Assert.True(HoldHands.Ease(0.05f, 0.25f) < 0.2f);
    }

    /// <summary>Whether any frame of an item eased <paramref name="distance"/> back onto its grip over
    /// <see cref="HoldHands.EaseSeconds"/>, at <paramref name="frame"/> seconds a frame, reads as a jump. Frame
    /// <paramref name="hitchAt"/> lasts <paramref name="hitch"/> seconds instead, and <paramref name="snap"/> metres more
    /// land at once in frame <paramref name="snapAt"/>.</summary>
    static bool AnyJump(
        float distance,
        float frame,
        int hitchAt = -1,
        float hitch = 0f,
        int snapAt = -1,
        float snap = 0f
    )
    {
        float net = distance + snap;
        float t = 0f;
        float last = 0f;
        bool jumped = false;
        for (int i = 0; t < HoldHands.EaseSeconds + 0.1f; i++)
        {
            float dt = i == hitchAt ? hitch : frame;
            t += dt;
            float now =
                distance * HoldHands.Ease(t, HoldHands.EaseSeconds)
                + (i >= snapAt && snapAt >= 0 ? snap : 0f);
            jumped |= HoldHands.ReleaseJumped(now - last, dt, net);
            last = now;
        }
        return jumped;
    }

    [Theory]
    // vr.14b's rig: 0.15 m back onto the grip at 30-40 ms frames reads 0.027-0.036 m a frame, yet it is an ease.
    [InlineData(0.15f, 0.011f)]
    [InlineData(0.15f, 0.03f)]
    [InlineData(0.15f, 0.04f)]
    [InlineData(0.15f, 0.06f)]
    [InlineData(0.3f, 0.06f)]
    public void ReleaseJumped_AnEaseAtAnyFrameTimeIsNoJump(float distance, float frame) =>
        Assert.False(AnyJump(distance, frame));

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(18)]
    public void ReleaseJumped_OneLongFrameIsNoJump(int hitchAt) =>
        Assert.False(AnyJump(0.15f, 0.011f, hitchAt, 0.1f));

    [Theory]
    [InlineData(0.011f, 0)]
    [InlineData(0.011f, 10)]
    [InlineData(0.04f, 0)]
    [InlineData(0.04f, 3)]
    public void ReleaseJumped_ASnapInsideTheEaseIsAJump(float frame, int snapAt) =>
        // 0.06 m of a 0.15 m release lands in one frame, the rest eases.
        Assert.True(AnyJump(0.09f, frame, snapAt: snapAt, snap: 0.06f));

    [Fact]
    public void ReleaseJumped_ATighterMarginCatchesASmallSnap()
    {
        // vr.598's book release: a 0.006 m weld write in one 90 Hz frame, the item's own 0.03 m release easing.
        const float dt = 1f / 90f;
        float ease = 0.03f * 1.5f * dt / HoldHands.EaseSeconds;
        Assert.False(HoldHands.ReleaseJumped(ease + 0.006f, dt, 0.03f));
        Assert.True(HoldHands.ReleaseJumped(ease + 0.006f, dt, 0.03f, 0.005f));
        Assert.False(HoldHands.ReleaseJumped(ease + 0.004f, dt, 0.03f, 0.005f));
    }

    [Fact]
    public void ReleaseJumped_TheShiftSnapIsAJump()
    {
        // 5f489a9: the weld's shift snapped 0.095 m in one tick while the rest of the hold eased 0.05 m.
        Assert.True(AnyJump(0.05f, 0.03f, snapAt: 2, snap: 0.095f));
        // Out and back by the same snap: no net travel, two jumps.
        Assert.True(HoldHands.ReleaseJumped(0.095f, 0.03f, 0f));
        // A small move is never a jump, however sudden.
        Assert.False(HoldHands.ReleaseJumped(0.01f, 0.011f, 0f));
    }

    /// <summary>Physics step the item moves on (Unity's default 50 Hz).</summary>
    const float Tick = 0.02f;

    /// <summary>Whether the release eased <paramref name="distance"/> metres on physics ticks, with
    /// <paramref name="snap"/> metres more in tick <paramref name="snapTick"/>, reads as a jump when rendered at
    /// <paramref name="frame"/> seconds a frame: the held item and the hands are interpolated rigidbodies (decomp
    /// Item.cs:771, RigCreator.cs:100), drawn between their last two ticks, so a tick's move is spread over the render
    /// frames inside it. Each frame is judged with <paramref name="judgeDt"/> (its own time when null).</summary>
    static bool InterpolatedJump(
        float distance,
        float frame,
        int snapTick = -1,
        float snap = 0f,
        float? judgeDt = null
    )
    {
        float net = distance + snap;
        float At(int tick) =>
            distance * HoldHands.Ease(tick * Tick, HoldHands.EaseSeconds)
            + (snapTick >= 0 && tick >= snapTick ? snap : 0f);
        float last = 0f;
        bool jumped = false;
        for (float t = frame; t < HoldHands.EaseSeconds + 0.1f; t += frame)
        {
            int n = (int)(t / Tick);
            float now = At(n) + (At(n + 1) - At(n)) * (t / Tick - n);
            jumped |= HoldHands.ReleaseJumped(now - last, judgeDt ?? frame, net);
            last = now;
        }
        return jumped;
    }

    [Theory]
    [InlineData(0.15f, 1f / 90f)]
    [InlineData(0.15f, 1f / 144f)]
    [InlineData(0.3f, 1f / 144f)]
    public void ReleaseJumped_AnInterpolatedEaseIsNoJump(float distance, float frame) =>
        Assert.False(InterpolatedJump(distance, frame));

    [Theory]
    [InlineData(1f / 90f, 2)]
    [InlineData(1f / 144f, 2)]
    [InlineData(1f / 144f, 7)]
    public void ReleaseJumped_AnInterpolatedSnapIsAJump(float frame, int snapTick)
    {
        // 5f489a9's 0.095 m shift snap in one tick, drawn over the render frames of that tick.
        Assert.True(InterpolatedJump(0.05f, frame, snapTick, 0.095f));
        // 0.06 m of a 0.15 m release in one tick.
        Assert.True(InterpolatedJump(0.09f, frame, snapTick, 0.06f));
    }

    [Fact]
    public void ReleaseJumped_APhysicsStepPerFrameHidesAnInterpolatedSnapAt144Hz() =>
        // vr.14b judged each frame as at least a physics step long: the spread snap fit that bound.
        Assert.False(InterpolatedJump(0.09f, 1f / 144f, 2, 0.06f, judgeDt: Tick));
}

public class HoldHandsIkTests
{
    [Fact]
    public void ArmIk_RightPrimary_KeepsTheGamesWeights()
    {
        // The dagger in the right hand: the game's own right 1, left 0 (CharacterAnimations.cs:352-353).
        HoldHands.ArmIk(0f, 1f, itemInLeft: false, out float l, out float r);
        Assert.Equal((0f, 1f), (l, r));
    }

    [Fact]
    public void ArmIk_LeftPrimary_TheHoldingArmGetsTheHoldingWeight()
    {
        // The dagger in the left hand (#254): the left arm holds it as the game's right arm does, the right arm is
        // the free one the game leaves off.
        HoldHands.ArmIk(0f, 1f, itemInLeft: true, out float l, out float r);
        Assert.Equal((1f, 0f), (l, r));
    }
}
