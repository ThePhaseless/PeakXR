namespace PeakXR.Core.Tests;

public class ReticleDepthTests
{
    // vr.265b's scene: a wall 4.04 m along the ray, the reticle's 40 m range, the eye 0.25 m behind the hand, and
    // rule b's two bounds (under 10 m, 39 m or more).
    const float Wall = 4.04f;
    const float Range = 40f;
    const float Hand = 0.25f;
    const float Near = 10f;
    const float Far = 39f;
    const float Frame = 1f / 90f;

    /// vr.265b's sweep: 1 s on the wall, 14 frames and 1 s on a miss, 1 s back on the wall. Returns rule b's broken
    /// frames, the frames at 39 m or more from the eye, and the seconds from the first miss to the first such frame.
    static (int Broken, int Sky, float ToSky) Sweep(ReticleDepth d, float step)
    {
        int broken = 0,
            sky = 0;
        float prev = -1f,
            toSky = -1f,
            sinceMiss = 0f;
        void One(bool hit)
        {
            float at = d.Update(hit, hit ? Wall : Range, step) + Hand;
            if (prev >= 0f && ((prev < Near && at >= Far) || (prev >= Far && at < Near)))
                broken++;
            if (at >= Far)
            {
                sky++;
                if (toSky < 0f)
                    toSky = sinceMiss;
            }
            prev = at;
        }
        for (float t = 0f; t < 1f; t += step)
            One(true);
        for (int i = 0; i < 14; i++)
        {
            sinceMiss += step;
            One(false);
        }
        for (float t = 0f; t < 1f; t += step)
        {
            sinceMiss += step;
            One(false);
        }
        for (float t = 0f; t < 1f; t += step)
            One(true);
        return (broken, sky, toSky);
    }

    /// A ray trembling on an edge: `burst` frames on the wall, `burst` off it, for 2 s at 90 Hz.
    static (float Min, float Max, float Last) Flicker(ReticleDepth d, int burst, bool fromSky)
    {
        for (int i = 0; i < 90; i++)
            d.Update(!fromSky, fromSky ? Range : Wall, Frame);
        float min = float.MaxValue,
            max = 0f,
            last = 0f;
        for (int i = 0; i < 180; i++)
        {
            bool hit = (i / burst) % 2 == (fromSky ? 0 : 1);
            last = d.Update(hit, hit ? Wall : Range, Frame);
            min = MathF.Min(min, last);
            max = MathF.Max(max, last);
        }
        return (min, max, last);
    }

    /// A depth eased out to the range from a 4 m hit: <paramref name="missFrames"/> frames of miss at 90 Hz.
    static ReticleDepth AfterMisses(int missFrames)
    {
        var d = new ReticleDepth();
        d.Update(true, 4f, Frame);
        for (int i = 0; i < missFrames; i++)
            d.Update(false, Range, Frame);
        return d;
    }

    /// Frames until a hit that starts at <paramref name="from"/> metres and moves by <paramref name="rate"/> (share
    /// of its depth per second) is returned as it is, within 1 s; -1 when it never is.
    static int FramesToLand(ReticleDepth d, float from, float rate)
    {
        float target = from;
        int landed = -1;
        for (int i = 0; i < 90; i++)
        {
            target *= MathF.Exp(rate * Frame);
            float got = d.Update(true, target, Frame);
            if (landed < 0 && got == target)
                landed = i;
        }
        return landed;
    }

    [Theory, InlineData(1f / 144f), InlineData(1f / 90f), InlineData(1f / 20f), InlineData(0.2f)]
    public void ASweepOverAnEdge_NeverCrossesInOneFrame_AndReachesTheRange(float step)
    {
        var (broken, sky, toSky) = Sweep(new ReticleDepth(), step);
        Assert.Equal(0, broken);
        Assert.True(sky > 0);
        if (step <= 1f / 20f)
            Assert.InRange(toSky, 0f, 1f);
    }

    [Theory, InlineData(1), InlineData(3), InlineData(5), InlineData(9)]
    public void AFlickeringEdge_KeepsTheWallDepth(int burst)
    {
        var (min, max, _) = Flicker(new ReticleDepth(), burst, fromSky: false);
        Assert.InRange(min, Wall * 0.99f, Wall * 1.01f);
        Assert.InRange(max, Wall * 0.99f, Wall * 1.01f);
    }

    [Theory, InlineData(1), InlineData(3), InlineData(5), InlineData(9)]
    public void AFlickeringEdge_FromTheSky_ComesInToTheWall_AndStays(int burst)
    {
        var (_, _, last) = Flicker(new ReticleDepth(), burst, fromSky: true);
        Assert.Equal(Wall, last);
    }

    [Fact]
    public void AHitAfterAHit_LandsInOneFrame_HoweverFar()
    {
        var d = new ReticleDepth();
        d.Update(true, 3f, Frame);
        Assert.Equal(30f, d.Update(true, 30f, Frame));
        Assert.Equal(3f, d.Update(true, 3f, Frame));
    }

    [Fact]
    public void AMiss_KeepsTheDepthForTheHold_ThenEasesOut_AndTheHitAfterIt_EasesBackIn()
    {
        var d = new ReticleDepth();
        d.Update(true, 4f, Frame);
        // 10 frames are 0.111 s, under the hold: the depth is kept.
        for (int i = 0; i < 10; i++)
            Assert.Equal(4f, d.Update(false, Range, Frame));
        // A hit inside the hold lands at once, wherever it is.
        Assert.Equal(7f, d.Update(true, 7f, Frame));
        Assert.Equal(4f, d.Update(true, 4f, Frame));
        for (int i = 0; i < 10; i++)
            d.Update(false, Range, Frame);
        Assert.InRange(d.Update(false, Range, Frame), 4.01f, 6f);
        for (int i = 0; i < 90; i++)
            d.Update(false, Range, Frame);
        Assert.Equal(Range, d.Depth);
        Assert.InRange(d.Update(true, 4f, Frame), 25f, 39.9f);
        for (int i = 0; i < 90; i++)
            d.Update(true, 4f, Frame);
        Assert.Equal(4f, d.Depth);
        Assert.Equal(20f, d.Update(true, 20f, Frame));
    }

    [Fact]
    public void NoTimePassed_HoldsAnEase()
    {
        var d = AfterMisses(20);
        float at = d.Depth;
        Assert.InRange(at, 4.01f, 39f);
        Assert.Equal(at, d.Update(false, Range, 0f));
        Assert.Equal(at, d.Update(true, 4f, 0f));
    }

    [Fact]
    public void NoTimePassed_DoesNotRunTheHold()
    {
        var d = new ReticleDepth();
        d.Update(true, 4f, Frame);
        // The reticle is posed twice a frame, the second time with no time passed: 40 such calls are still 10 frames.
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(4f, d.Update(false, Range, Frame));
            for (int k = 0; k < 3; k++)
                Assert.Equal(4f, d.Update(false, Range, 0f));
        }
        Assert.InRange(d.Update(false, Range, Frame), 4.01f, 6f);
    }

    [Fact]
    public void AReset_StartsAtTheTarget_AndAHitAfterAStartOnAMissEasesIn()
    {
        var d = new ReticleDepth();
        d.Update(true, 4f, Frame);
        d.Reset();
        Assert.Equal(Range, d.Update(false, Range, Frame));
        Assert.InRange(d.Update(true, 4f, Frame), 25f, 39.9f);
        d.Reset();
        Assert.Equal(4f, d.Update(true, 4f, Frame));
    }

    // Shares of the depth per second: 0.5 is a surface 20 m away receding at 10 m/s; -2.7 comes in at 54 m/s.
    [
        Theory,
        InlineData(-0.2f),
        InlineData(-0.5f),
        InlineData(-1f),
        InlineData(-2.7f),
        InlineData(0.5f)
    ]
    public void AfterAnEaseOut_AMovingHit_LandsInBoundedTime_AndTheNextFarHitIsDirect(float rate)
    {
        var d = AfterMisses(90);
        // 54 frames are 0.6 s.
        Assert.InRange(FramesToLand(d, 20f, rate), 1, 54);
        Assert.Equal(30f, d.Update(true, 30f, Frame));
    }

    [Theory, InlineData(0.5f), InlineData(1f), InlineData(-0.5f)]
    public void AnEaseOutCutShortByAMovingHit_Lands(float rate)
    {
        var d = AfterMisses(20);
        Assert.InRange(d.Depth, 4.01f, 39f);
        Assert.InRange(FramesToLand(d, 15f, rate), 1, 54);
        Assert.Equal(2f, d.Update(true, 2f, Frame));
    }

    [Fact]
    public void AFlickToAFarSurfaceDuringTheEaseIn_GoesTowardIt_NeverPast()
    {
        var d = AfterMisses(90);
        float before = Range;
        for (int i = 0; i < 90 && before > 8f; i++)
            before = d.Update(true, 4f, Frame);
        Assert.InRange(before, 4.01f, 8f);
        // Kept as a ratio to the target, the depth would read 51 m here, past the range.
        float at = d.Update(true, 30f, Frame);
        Assert.InRange(at, before, 30f);
        int landed = -1;
        for (int i = 1; i < 90; i++)
        {
            float got = d.Update(true, 30f, Frame);
            Assert.InRange(got, at, 30f);
            if (landed < 0 && got == 30f)
                landed = i;
        }
        Assert.InRange(landed, 1, 54);
    }

    [Fact]
    public void TheDepthNeverLeavesTheSpanBetweenItselfAndTheTarget()
    {
        var rng = new Random(7);
        var d = new ReticleDepth();
        float depth = d.Update(true, 4f, Frame);
        for (int i = 0; i < 20000; i++)
        {
            bool hit = rng.Next(10) != 0 && (i / 40) % 3 != 0;
            float target = hit ? 0.3f + (39f * (float)rng.NextDouble()) : Range;
            float step = rng.Next(4) == 0 ? 0f : Frame * (1 + rng.Next(8));
            float got = d.Update(hit, target, step);
            Assert.InRange(
                got,
                MathF.Min(depth, target) * 0.9999f,
                MathF.Max(depth, target) * 1.0001f
            );
            depth = got;
        }
    }

    [Fact]
    public void AHitAtNoDistanceDuringAnEase_StartsOver()
    {
        var d = AfterMisses(20);
        Assert.InRange(d.Depth, 4.01f, 39f);
        Assert.Equal(0f, d.Update(true, 0f, Frame));
        Assert.Equal(6f, d.Update(true, 6f, Frame));
        Assert.Equal(9f, d.Update(true, 9f, Frame));
    }
}
