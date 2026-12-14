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
        Assert.Equal(0f, BehindBack.Target(behind, viewCos, -0.6f, 0.2f, false));

    [Theory]
    [InlineData(0.18f)] // hands met at the back, the ragdoll's hip 6 cm behind the body (#351)
    [InlineData(0.24f)]
    [InlineData(0.3f)]
    [InlineData(0.6f)]
    public void Target_BehindTheRealBack_IsOne(float behind) =>
        Assert.Equal(1f, BehindBack.Target(behind, -0.3f, -0.6f, 0.2f, false));

    /// <summary>Bent over and looking down at a hand that hangs 0.3 m behind the eye: in plain view, never
    /// moved.</summary>
    [Theory]
    [InlineData(0.3f, 0.6f)]
    [InlineData(0.5f, BehindBack.SeenCos)]
    public void Target_WhereTheEyesSeeIt_IsZero(float behind, float viewCos) =>
        Assert.Equal(0f, BehindBack.Target(behind, viewCos, -0.6f, 0.2f, false));

    /// <summary>Leaning or bowing 0.3 m forward with the view level, hands hanging at the sides: measured from the
    /// head they are 0.3 m behind it and out of view (the old measure gave the whole shift); measured from the body
    /// the head leaned off, they stay put (#199).</summary>
    [Fact]
    public void Depth_LeaningForward_HandsAtTheSides_IsNoShift()
    {
        var body = Vector3.Zero;
        var head = body + new Vector3(0f, -0.06f, 0.3f);
        var hand = new Vector3(0.25f, -0.75f, 0f);
        var toHand = hand - head;
        float viewCos = Vector3.Normalize(toHand).Z;
        Assert.Equal(1f, BehindBack.Target(-toHand.Z, viewCos, -0.6f, 0.2f, false));
        float depth = BehindBack.Depth(toHand, head - body, Vector3.UnitZ, 1f);
        TestUtil.Near(0f, depth, 1e-5f);
        Assert.Equal(0f, BehindBack.Target(depth, viewCos, -0.6f, 0.2f, false));
    }

    /// <summary>Hands behind the real back stay behind it while the player bows; a head leaned back or lagging
    /// behind the body adds no depth, so hands at the sides then stay put too.</summary>
    [Theory]
    [InlineData(0.3f, -0.25f, 0.25f)] // bowed, hands met behind the back
    [InlineData(-0.2f, 0f, -0.2f)] // leaned back, hands at the sides
    [InlineData(-0.2f, -0.25f, 0.05f)] // leaned back, hands behind the back (judged from the head)
    public void Depth_TakesOnlyTheHeadsLeanAhead(float lean, float handZ, float expected)
    {
        var head = new Vector3(0f, 0f, lean);
        var hand = new Vector3(0.2f, -0.6f, handZ);
        TestUtil.Near(expected, BehindBack.Depth(hand - head, head, Vector3.UnitZ, 1f), 1e-5f);
    }

    /// <summary>Real metres: a world twice the player's size halves the depth.</summary>
    [Fact]
    public void Depth_IsInRealMetres() =>
        TestUtil.Near(
            0.1f,
            BehindBack.Depth(new(0f, -1f, -0.2f), Vector3.Zero, Vector3.UnitZ, 2f),
            1e-5f
        );

    /// <summary>Out past the shoulder no hand is on the back: arms held straight out, a little behind the eye, stay on
    /// their controllers (#381), and a hand on the back keeps the whole shift out to the hip's side.</summary>
    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(0.2f, 1f)] // where hands meet, or rest on the hip
    [InlineData(0.35f, 1f)]
    [InlineData(0.55f, 0f)]
    [InlineData(0.75f, 0f)] // arms straight out
    public void Target_FadesOutPastTheShoulder(float aside, float expected) =>
        Assert.Equal(expected, BehindBack.Target(0.2f, -0.3f, -0.6f, aside, false));

    /// <summary>Level and across the body, in real metres, from the eye the head leaned off: neither the height nor the
    /// depth counts, nor the side.</summary>
    [Fact]
    public void Aside_IsLevelAndAcrossTheBody()
    {
        var head = new Vector3(0.1f, 0f, 0f);
        foreach (float side in new[] { -1f, 1f })
            TestUtil.Near(
                0.35f,
                BehindBack.Aside(
                    new Vector3(side * 0.7f, -0.4f, -0.3f) - head,
                    head,
                    Vector3.UnitZ,
                    2f
                ),
                1e-5f
            );
    }

    [Fact]
    public void Target_WhileClimbingOrGripping_IsZero() =>
        Assert.Equal(0f, BehindBack.Target(0.4f, -0.5f, -0.6f, 0.2f, true));

    /// <summary>No pop: the weight is continuous in the controller's place, rising with depth and falling as the view
    /// turns onto the hand.</summary>
    [Fact]
    public void Target_RampsSmoothly()
    {
        float last = BehindBack.Target(0f, -0.2f, -0.6f, 0.2f, false);
        // smoothstep's steepest slope is 1.5 over the ramp's width.
        float maxPerMm = 1.5f * 0.001f / (BehindBack.FullDepth - BehindBack.FromDepth) + 1e-5f;
        for (int mm = 1; mm <= 400; mm++)
        {
            float w = BehindBack.Target(mm * 0.001f, -0.2f, -0.6f, 0.2f, false);
            Assert.True(w >= last, $"{mm} mm: falls");
            Assert.True(w - last <= maxPerMm, $"{mm} mm: steps {w - last}");
            last = w;
        }
        last = BehindBack.Target(0.4f, -0.5f, -0.6f, 0.2f, false);
        for (int i = 1; i <= 100; i++)
        {
            float w = BehindBack.Target(0.4f, -0.5f + i * 0.01f, -0.6f, 0.2f, false);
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
        for (int i = 0; i <= ticks; i++)
            w = BehindBack.Step(w, BehindBack.Target(0.4f, -0.5f, -0.6f, 0.2f, true), Dt);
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

    /// <summary>The scout's shoulders sit 0.45 m under its eyes, a person's about 0.25: a hand behind the back also
    /// moves down by the difference, or it lands at the scout's shoulder blade with the arm folded shut (#199).</summary>
    [Theory]
    [InlineData(0.45f, 1f, 0.20f)]
    [InlineData(0.45f, 1.2f, 0.15f)]
    [InlineData(0.2f, 1f, 0f)]
    public void Drop_IsTheScoutsEyeToShoulderHeightLessAPersons(
        float scout,
        float scale,
        float expected
    ) => TestUtil.Near(expected, BehindBack.Drop(scout, scale), 1e-5f);

    /// <summary>Behind the head is not behind the back: a hand at the head's own height stays on its controller,
    /// however far behind the eye (#199).</summary>
    [Theory]
    [InlineData(0.1f)] // behind the head
    [InlineData(0f)]
    [InlineData(-0.1f)] // chin height
    public void Target_AtTheHeadsHeight_IsZero(float rise) =>
        Assert.Equal(0f, BehindBack.Target(0.4f, -0.5f, rise, 0.2f, false));

    [Theory]
    [InlineData(-0.25f)] // a person's shoulder height
    [InlineData(-0.6f)]
    public void Target_FromTheShouldersDown_IsWhole(float rise) =>
        Assert.Equal(1f, BehindBack.Target(0.4f, -0.5f, rise, 0.2f, false));

    [Fact]
    public void Target_FadesBetweenTheShouldersAndTheChin()
    {
        float last = 1f;
        for (int mm = -250; mm <= -100; mm++)
        {
            float w = BehindBack.Target(0.4f, -0.5f, mm * 0.001f, 0.2f, false);
            Assert.InRange(last - w, 0f, 0.012f);
            last = w;
        }
        Assert.Equal(0f, last);
    }

    /// <summary>Bowed about 45 degrees with the hands on the upper back: the head drops 0.2 m and moves 0.25 m ahead,
    /// so the raw head-to-hand height (-0.1 m, chin height) faded the shift out and drew the hand back toward the
    /// chest. Measured from the scout's unleaned eye, the hands are at a person's shoulder height: the whole shift
    /// (#199).</summary>
    [Fact]
    public void Rise_BowedHead_IsFromTheUnleanedEye()
    {
        var head = new Vector3(0f, -0.2f, 0.25f);
        var hand = new Vector3(0.2f, -0.3f, -0.25f);
        var toHand = hand - head;
        Assert.Equal(0f, BehindBack.Target(0.3f, -0.5f, toHand.Y, 0.2f, false));
        float rise = BehindBack.Rise(toHand, head, 1f);
        TestUtil.Near(-0.3f, rise, 1e-5f);
        Assert.Equal(1f, BehindBack.Target(0.3f, -0.5f, rise, 0.2f, false));
    }

    [Fact]
    public void Rise_IsInRealMetres() =>
        TestUtil.Near(-0.3f, BehindBack.Rise(new(0f, -0.4f, 0f), new(0f, -0.2f, 0f), 2f), 1e-5f);

    /// <summary>The drop is whole down to a person's hands clasped behind the back (behind-back's grip, 0.77 m under
    /// the eye) and gone by knee height, so a hand reaching back to the ground stays on its controller, not in the
    /// terrain (#199).</summary>
    [Theory]
    [InlineData(-0.3f, 1f)]
    [InlineData(-0.77f, 1f)]
    [InlineData(-1.2f, 0f)]
    [InlineData(-1.6f, 0f)]
    public void DropFade_WholeOnTheBack_GoneByTheKnees(float rise, float expected) =>
        TestUtil.Near(expected, BehindBack.DropFade(rise), 1e-5f);

    /// <summary>The drawn hand keeps moving down as the controller does through the fade: the scout's largest measured
    /// drop (0.47 m eye rise less a person's 0.25) never outpaces the controller.</summary>
    [Fact]
    public void DropFade_KeepsTheTargetMovingWithTheController()
    {
        const float drop = 0.22f;
        float last = float.PositiveInfinity;
        for (int mm = -600; mm >= -1400; mm--)
        {
            float rise = mm * 0.001f;
            float y = rise - drop * BehindBack.DropFade(rise);
            Assert.True(y < last, $"{mm} mm: the target rises");
            last = y;
        }
    }
}
