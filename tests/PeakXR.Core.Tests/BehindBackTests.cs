namespace PeakXR.Core.Tests;

public class BehindBackTests
{
    const float Dt = 1f / 50f;

    /// <summary>A hand the player could see, or that is in front of their real body, is never moved: hanging at the
    /// side (0.05 behind the eye), on the hips, held out in front, and the side a turned head leaves (depth is along
    /// the body, so a head turned 90 degrees does not move hands at the sides).</summary>
    [Theory]
    [InlineData(-0.6f, -0.5f)] // held out in front
    [InlineData(0f, -0.2f)] // under the chin
    [InlineData(0.05f, -0.1f)] // hanging at the side
    [InlineData(0.12f, -0.1f)] // just behind the shoulder line
    public void Target_InFrontOfTheRealBody_IsZero(float behind, float viewCos) =>
        Assert.Equal(0f, BehindBack.Target(behind, viewCos, false));

    [Theory]
    [InlineData(0.24f)]
    [InlineData(0.3f)]
    [InlineData(0.6f)]
    public void Target_BehindTheRealBack_IsOne(float behind) =>
        Assert.Equal(1f, BehindBack.Target(behind, -0.3f, false));

    /// <summary>Bent over and looking down at a hand that hangs 0.3 m behind the eye: in plain view, never moved.</summary>
    [Theory]
    [InlineData(0.3f, 0.6f)]
    [InlineData(0.5f, BehindBack.SeenCos)]
    public void Target_WhereTheEyesSeeIt_IsZero(float behind, float viewCos) =>
        Assert.Equal(0f, BehindBack.Target(behind, viewCos, false));

    [Fact]
    public void Target_WhileClimbingOrGripping_IsZero() =>
        Assert.Equal(0f, BehindBack.Target(0.4f, -0.5f, true));

    /// <summary>No pop: the weight is continuous in the controller's place, rising with depth and falling as the view
    /// turns onto the hand.</summary>
    [Fact]
    public void Target_RampsSmoothly()
    {
        float last = BehindBack.Target(0f, -0.2f, false);
        // smoothstep's steepest slope is 1.5 over the ramp's width.
        float maxPerMm = 1.5f * 0.001f / (BehindBack.FullDepth - BehindBack.FromDepth) + 1e-5f;
        for (int mm = 1; mm <= 400; mm++)
        {
            float w = BehindBack.Target(mm * 0.001f, -0.2f, false);
            Assert.True(w >= last, $"{mm} mm: falls");
            Assert.True(w - last <= maxPerMm, $"{mm} mm: steps {w - last}");
            last = w;
        }
        last = BehindBack.Target(0.4f, -0.5f, false);
        for (int i = 1; i <= 100; i++)
        {
            float w = BehindBack.Target(0.4f, -0.5f + i * 0.01f, false);
            Assert.True(w <= last, $"view cos {-0.5f + i * 0.01f}: rises");
            last = w;
        }
        Assert.Equal(0f, last);
    }

    /// <summary>A flick from the front to behind the back still moves the hand at a bounded rate, and the weight
    /// lands on its target within <see cref="BehindBack.RampSeconds"/>.</summary>
    [Fact]
    public void Step_IsBoundedAndArrives()
    {
        float w = 0f;
        int ticks = 0;
        while (w < 1f)
        {
            float next = BehindBack.Step(w, 1f, Dt);
            Assert.True(next - w <= Dt / BehindBack.RampSeconds + 1e-6f);
            w = next;
            ticks++;
        }
        Assert.True(ticks * Dt <= BehindBack.RampSeconds + Dt);
        // Climbing starts: the shift eases out the same way, and stays out.
        for (int i = 0; i < 20; i++)
            w = BehindBack.Step(w, BehindBack.Target(0.4f, -0.5f, true), Dt);
        Assert.Equal(0f, w);
    }

    /// <summary>The scout's eyes sit 0.37 m ahead of its shoulders, a person's about 0.10: the hand moves back by the
    /// difference, the person's part in world units, and never forward.</summary>
    [Theory]
    [InlineData(0.37f, 1f, 0.27f)]
    [InlineData(0.37f, 1.2f, 0.25f)]
    [InlineData(0.05f, 1f, 0f)]
    public void Amount_IsTheScoutsEyeToShoulderDepthLessAPersons(
        float scout,
        float scale,
        float expected
    ) => TestUtil.Near(expected, BehindBack.Amount(scout, scale), 1e-5f);
}
