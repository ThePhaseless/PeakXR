namespace PeakXR.Core.Tests;

public class RoomScaleTests
{
    [Fact]
    public void RotateYaw_MatchesUnityConvention()
    {
        // Unity: +90 deg yaw turns forward (+Z) into right (+X).
        var v = YawMath.Rotate(new Vector2(0f, 1f), 90f);
        TestUtil.Near(1f, v.X);
        TestUtil.Near(0f, v.Y);
        TestUtil.Near(90f, YawMath.Yaw(new Vector2(1f, 0f)));
    }

    [Fact]
    public void WorldToInput_FacingEastMakesEastForward()
    {
        var input = YawMath.Rotate(new Vector2(1f, 0f), -90f);
        TestUtil.Near(0f, input.X);
        TestUtil.Near(1f, input.Y);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void Absorb_TravelOverTheCap_StaysInTheView(float hz)
    {
        // A warp or a knock moves the body farther in one frame than a walk can: the view goes with it, and the anchor
        // keeps what it had. Travel just under the cap is a walk's and is taken whole.
        float dt = 1f / hz;
        var f = new RoomAnchorMath();
        float cap = MathF.Max(f.MaxFollowStep, f.MaxFollowSpeed * dt);
        var walk = new Vector2(cap - 0.001f, 0f);
        Assert.True(f.Absorb(walk, dt));
        Assert.Equal(walk, f.Anchor);
        Assert.False(f.Absorb(new Vector2(0f, cap + 0.001f), dt));
        Assert.Equal(walk, f.Anchor);
    }

    [Fact]
    public void Absorb_AFrameHitchInAWalk_StaysOutOfTheView()
    {
        // Run 20, vr.45 t166.94: a 0.17 s frame at about 1.4 m/s moved the body 0.22 m in one update, past a limit
        // sized for 20 updates a second, and the view took it all.
        var f = new RoomAnchorMath();
        Assert.True(f.Absorb(new Vector2(0f, 0.22f), 0.17f));
        Assert.Equal(new Vector2(0f, 0.22f), f.Anchor);
    }

    [Fact]
    public void Absorb_AJumpInAHitch_IsStillTheViews()
    {
        // The limit is a walk's top speed over the frame, so a warp stays a warp at any frame rate.
        var f = new RoomAnchorMath();
        Assert.False(f.Absorb(new Vector2(0f, f.MaxFollowSpeed * 0.17f + 0.05f), 0.17f));
        Assert.Equal(Vector2.Zero, f.Anchor);
    }

    [Fact]
    public void Recenter_PutsTheAnchorOnTheHead()
    {
        var f = new RoomAnchorMath { Anchor = new Vector2(0.3f, -0.2f) };
        f.Recenter(new Vector2(1f, 2f));
        Assert.Equal(new Vector2(1f, 2f), f.Anchor);
    }

    [Theory]
    [InlineData(30f)]
    [InlineData(-45f)]
    [InlineData(90f)]
    public void AnchorAfterYaw_KeepsHeadWorldPosition(float degrees)
    {
        // World = body + R * (p - anchor): the camera feature keeps the anchor over the body.
        float rigYaw = 20f;
        var head = new Vector2(0.4f, -0.3f);
        var anchor = new Vector2(-0.1f, 0.2f);
        var before = YawMath.Rotate(head - anchor, rigYaw);

        var newAnchor = RoomAnchorMath.AnchorAfterYaw(anchor, head, degrees);
        var after = YawMath.Rotate(head - newAnchor, rigYaw + degrees);
        TestUtil.Near(before.X, after.X);
        TestUtil.Near(before.Y, after.Y);
    }

    [Fact]
    public void RecenterFade_SnapsOnlyAfterTheFadeOut()
    {
        var f = new RecenterFade { FadeTime = 0.2f };
        Assert.False(f.Update(false, 0.1f));
        Assert.Equal(0f, f.Target);

        Assert.False(f.Update(true, 0.1f));
        Assert.Equal(1f, f.Target);
        Assert.False(f.Update(true, 0.1f));
        Assert.True(f.Update(true, 0.11f));
        Assert.Equal(0f, f.Target);
    }

    [Fact]
    public void RecenterFade_KeepsGoingWhenNoLongerNeeded()
    {
        // Once the screen is going dark the snap happens, so the fade never ends without a recenter.
        var f = new RecenterFade { FadeTime = 0.2f };
        f.Update(true, 0.01f);
        Assert.False(f.Update(false, 0.1f));
        Assert.True(f.Update(false, 0.15f));
        Assert.False(f.Update(false, 0.1f));
        Assert.Equal(0f, f.Target);
    }

    [Fact]
    public void RecenterFade_ResetClearsAPendingFade()
    {
        var f = new RecenterFade();
        f.Update(true, 0.01f);
        f.Reset();
        Assert.Equal(0f, f.Target);
        Assert.False(f.Update(false, 1f));
    }
}
