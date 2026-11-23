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
    public void Rotate_NaNAnglePassesNaNThrough()
    {
        var r = YawMath.Rotate(new Vector2(1f, 0.5f), float.NaN);
        Assert.True(float.IsNaN(r.X) && float.IsNaN(r.Y));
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

    /// <summary>A stick walk at 1.4 m/s, <paramref name="hz"/> frames a second, along <paramref name="walk"/> into <paramref name="debt"/> (D, world),
    /// with a wind <paramref name="wind"/> (m/s) on top. Each frame the absorb takes the share along the walk's heading
    /// of T, the travel less w·dt; the view moves by the rest of the travel and D loses what was taken.</summary>
    static (Vector2 Debt, Vector2 View, Vector2 Body, Vector2 Wind, bool Against) StickWalk(
        Vector2 debt,
        Vector2 walk,
        float metres,
        float hz,
        Vector2 wind = default
    )
    {
        float dt = 1f / hz;
        Vector2 view = Vector2.Zero,
            body = Vector2.Zero,
            blown = Vector2.Zero;
        bool against = false;
        var step = walk * (1.4f * dt);
        for (float walked = 0f; walked < metres; walked += step.Length())
        {
            var travel = step + wind * dt;
            var own = travel - wind * dt;
            var taken = RoomAnchorMath.StickShareAlong(debt, own, walk);
            Assert.InRange(taken.Length(), 0f, own.Length() + 1e-6f);
            var viewStep = travel - taken;
            against |= Vector2.Dot(viewStep - wind * dt, own) < -1e-6f;
            debt -= taken;
            view += viewStep;
            body += travel;
            blown += wind * dt;
        }
        return (debt, view, body, blown, against);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void StickShare_TakesOnlyTheTravelTowardTheHead(float hz)
    {
        // A forward walk into a 0.3 m forward debt closes it within 0.05 m once 0.3 m is walked, the view moving
        // (1 - α)·T, along the travel and never against it.
        var forward = new Vector2(0f, 1f);
        var into = StickWalk(new Vector2(0f, 0.3f), forward, 0.3f, hz);
        Assert.True(into.Debt.Length() <= 0.05f, $"debt {into.Debt.Length():0.000} m");
        Assert.False(into.Against);
        Assert.True(into.View.Y >= 0f && into.View.Y < into.Body.Y);
        // A debt across the walk: nothing absorbed, the view takes the whole walk.
        var across = StickWalk(new Vector2(0.3f, 0f), forward, 0.3f, hz);
        TestUtil.Near(0.3f, across.Debt.X);
        TestUtil.Near(across.Body.Y, across.View.Y);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void StickShare_UnderWind_LeavesTheWindInTheView(float hz)
    {
        // T is the travel less w·dt, so the wind's travel is never kept out of the view, whichever way it blows.
        var wind = new Vector2(0.8f, 0.4f);
        var r = StickWalk(new Vector2(0f, 0.3f), new Vector2(0f, 1f), 0.3f, hz, wind);
        Assert.True(r.Debt.Length() <= 0.05f, $"debt {r.Debt.Length():0.000} m");
        Assert.False(r.Against);
        // Everything kept out lies along the walk, and no more than the walk: the wind's travel stays in the view.
        var keptOut = r.Body - r.View;
        TestUtil.Near(0f, keptOut.X);
        TestUtil.Near(r.Wind.X, r.View.X);
        Assert.True(
            r.View.Y >= r.Wind.Y - 1e-4f,
            $"view {r.View.Y:0.000} m, wind {r.Wind.Y:0.000} m"
        );
    }

    static void Near(Vector2 expected, Vector2 actual)
    {
        TestUtil.Near(expected.X, actual.X);
        TestUtil.Near(expected.Y, actual.Y);
    }

    [Fact]
    public void StickShareAlong_DebtAcrossASwayingWalk_TakesNothing()
    {
        // vr.309 right: α on each frame's travel took 0.145 m with D across the walk, as every
        // stride frame swaying toward D absorbed and those swaying away were clamped at 0.
        var heading = new Vector2(0f, 1f);
        var debt = new Vector2(0.3f, 0f);
        float taken = 0f;
        for (int i = 0; i < 40; i++)
        {
            var t = YawMath.Rotate(heading, 30f * MathF.Sin(i * 0.5f)) * 0.02f;
            var own = RoomAnchorMath.StickShareAlong(debt, t, heading);
            debt -= own;
            taken += own.Length();
        }
        Assert.True(taken < 0.002f, $"took {taken:0.000} m");
    }

    [Fact]
    public void StickShareAlong_DebtAlongTheHeading_TakesTheSmallerAlongPart()
    {
        var heading = new Vector2(0f, 2f);
        var u = new Vector2(0f, 1f);
        // Travel swaying 20 deg off the heading: only its along part counts, never more than T.
        var t = YawMath.Rotate(u, 20f) * 0.02f;
        var all = RoomAnchorMath.StickShareAlong(new Vector2(0f, 0.3f), t, heading);
        Near(Vector2.Dot(t, u) * u, all);
        Assert.True(all.Length() <= t.Length());
        // A debt shorter than the travel's along part: only the debt.
        Near(0.005f * u, RoomAnchorMath.StickShareAlong(new Vector2(0.1f, 0.005f), t, heading));
        // Nothing once D·û ≤ 0.
        Assert.Equal(
            Vector2.Zero,
            RoomAnchorMath.StickShareAlong(new Vector2(0.3f, 0f), t, heading)
        );
        Assert.Equal(
            Vector2.Zero,
            RoomAnchorMath.StickShareAlong(new Vector2(0f, -0.3f), t, heading)
        );
    }

    [Fact]
    public void StickShareAlong_NoHeadingOrTravelAgainstIt_TakesNothing()
    {
        var debt = new Vector2(0f, 0.3f);
        var t = new Vector2(0f, 0.02f);
        Assert.Equal(Vector2.Zero, RoomAnchorMath.StickShareAlong(debt, t, Vector2.Zero));
        Assert.Equal(Vector2.Zero, RoomAnchorMath.StickShareAlong(debt, t, new Vector2(0f, 1e-8f)));
        Assert.Equal(
            Vector2.Zero,
            RoomAnchorMath.StickShareAlong(debt, t, new Vector2(float.NaN, 1f))
        );
        Assert.Equal(Vector2.Zero, RoomAnchorMath.StickShareAlong(debt, -t, new Vector2(0f, 1f)));
        Assert.Equal(
            Vector2.Zero,
            RoomAnchorMath.StickShareAlong(debt, new Vector2(0.02f, 0f), new Vector2(0f, 1f))
        );
    }
}
