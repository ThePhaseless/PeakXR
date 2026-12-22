namespace PeakXR.Core.Tests;

public class RootLatchTests
{
    private static RootLatch OnTorsoWithJump(float dt, float jump)
    {
        var l = new RootLatch();
        Assert.True(l.Update(dt, upright: false, control: 1f));
        Assert.True(l.OnTorso);
        l.Latch(jump);
        return l;
    }

    private static void Bleed(RootLatch l, float hz, float seconds, float move, float viewSpeed)
    {
        float dt = 1f / hz;
        int ticks = (int)MathF.Round(seconds * hz);
        for (int i = 0; i < ticks; i++)
            l.Bleed(dt, move, viewSpeed);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void RootSwitch_LatchesTheJump_AndBleedsItUnderAnyViewMotion(float hz)
    {
        float dt = 1f / hz;

        // A still view: nothing bleeds, however long the body hangs there.
        var still = OnTorsoWithJump(dt, 0.12f);
        Assert.Equal(0.12f, still.K);
        Bleed(still, hz, 3f, 0f, 0f);
        Assert.Equal(0.12f, still.K);

        // The stick at full tilt: 1.5/s, the old turn-shift glide rule.
        var stick = OnTorsoWithJump(dt, 0.12f);
        Bleed(stick, hz, 1f, 1f, 0f);
        TestUtil.Near(0.12f * MathF.Exp(-1.5f), stick.K, 1e-3f);

        // An outside force carrying the view at 2 m/s with the stick idle: 0.25 * 2 = 0.5/s.
        var shove = OnTorsoWithJump(dt, -0.12f);
        Bleed(shove, hz, 1f, 0f, 2f);
        TestUtil.Near(-0.12f * MathF.Exp(-0.5f), shove.K, 1e-3f);

        // A fall drifting 6 m/s level: 1.5/s; the larger of the two rates wins over a half stick.
        var fall = OnTorsoWithJump(dt, 0.12f);
        Bleed(fall, hz, 1f, 0.5f, 6f);
        TestUtil.Near(0.12f * MathF.Exp(-1.5f), fall.K, 1e-3f);
        Assert.True(fall.K > 0f);

        // A second switch adds its jump to what is left, so the view stays put across both.
        Assert.False(fall.Update(dt, upright: true, control: 1f));
        fall.Latch(-0.05f);
        TestUtil.Near(0.12f * MathF.Exp(-1.5f) - 0.05f, fall.K, 1e-3f);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void RootSwitch_ClearsAtTheNextBlackFrame(float hz)
    {
        var l = OnTorsoWithJump(1f / hz, 0.2f);
        Bleed(l, hz, 2f, 0f, 0f);
        Assert.Equal(0.2f, l.K);

        l.Clear();

        Assert.Equal(0f, l.K);
        Assert.True(l.OnTorso);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void RootLatch_ControlHoveringAtTheThreshold_DoesNotFlip(float hz)
    {
        float dt = 1f / hz;
        int ticks = (int)(3f * hz);

        // On the mass centre, control hovering just over 0.5 never moves the root to the torso.
        var l = new RootLatch();
        for (int i = 0; i < ticks; i++)
            Assert.False(l.Update(dt, true, 0.5f + (0.045f * (1f + MathF.Sin(i * 1.7f)))));
        Assert.False(l.OnTorso);

        // A climb: the torso at once.
        Assert.True(l.Update(dt, false, 0.6f));
        Assert.True(l.OnTorso);

        // Noise of 0.48-0.55 and one-tick ground drops never bring it back.
        for (int i = 0; i < ticks; i++)
        {
            float control = 0.515f + (0.035f * MathF.Sin(i * 1.7f));
            Assert.False(l.Update(dt, upright: i % 7 != 0, control));
        }
        Assert.True(l.OnTorso);

        // Control at 0.6: a one-tick drop 0.15 s in restarts the 0.2 s hold.
        for (float t = 0f; t < 0.15f; t += dt)
            Assert.False(l.Update(dt, true, 0.6f));
        Assert.False(l.Update(dt, false, 0.6f));

        float held = 0f;
        while (!l.Update(dt, true, 0.6f))
        {
            held += dt;
            Assert.True(held < 1f, "never switched back");
        }
        held += dt;
        Assert.False(l.OnTorso);
        Assert.InRange(held, RootLatch.ReturnSeconds - 1e-4f, RootLatch.ReturnSeconds + dt + 1e-4f);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(144f)]
    public void Tumble_KeepsTheMassCentre(float hz)
    {
        float dt = 1f / hz;
        var l = new RootLatch();
        for (int i = 0; i < (int)(3f * hz); i++)
            Assert.False(l.Update(dt, upright: i % 7 != 0, control: 0f));
        for (float c = 0f; c <= 1f; c += 0.5f * dt)
            Assert.False(l.Update(dt, upright: true, c));
        Assert.False(l.OnTorso);
    }

    [Fact]
    public void KnockedOffAWall_LeavesTheTorsoOnThatFrameAndStaysOff()
    {
        var l = OnTorsoWithJump(0.01f, 0f);
        Assert.True(l.Update(0.01f, upright: false, control: 0f)); // still flagged climbing this frame
        for (int i = 0; i < 300; i++)
            Assert.False(l.Update(0.01f, upright: i > 2, control: 0f));
        for (float c = 0f; c <= 1f; c += 0.005f)
            Assert.False(l.Update(0.01f, upright: true, c));
        Assert.False(l.OnTorso);
    }

    [Fact]
    public void GrabbingTheWallAgain_TakesTheTorsoOnce()
    {
        var l = new RootLatch();
        Assert.False(l.Update(0.01f, true, 0f));
        int switches = 0;
        for (float c = 0f; c <= 1f; c += 0.005f)
            if (l.Update(0.01f, upright: false, c))
                switches++;
        Assert.Equal(1, switches);
        Assert.True(l.OnTorso);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.6f)]
    public void ControlHoveringAtAThreshold_OffTheFeet_SwitchesAtMostOnce(float at)
    {
        // From either root.
        foreach (bool onTorso in new[] { false, true })
        {
            var l = onTorso ? OnTorsoWithJump(0.01f, 0f) : new RootLatch();
            int switches = 0;
            for (int i = 0; i < 300; i++)
                if (l.Update(0.01f, upright: false, at + (0.03f * MathF.Sin(i * 1.7f))))
                    switches++;
            Assert.InRange(switches, 0, 1);
        }
    }
}
