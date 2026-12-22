namespace PeakXR.Core.Tests;

public class RadialSelectorTests
{
    // Four slices: up, right, down, left.
    private static readonly Vector2[] Dirs =
    {
        new(0f, 1f),
        new(1f, 0f),
        new(0f, -1f),
        new(-1f, 0f),
    };
    private static readonly bool[] AllOn = { true, true, true, true };

    [Fact]
    public void Nearest_PicksSmallestAngle()
    {
        Assert.Equal(1, RadialSelector.Nearest(new Vector2(0.9f, 0.2f), Dirs, AllOn, 4));
        Assert.Equal(3, RadialSelector.Nearest(new Vector2(-0.5f, -0.4f), Dirs, AllOn, 4));
    }

    [Fact]
    public void Nearest_SkipsDisabledSlices()
    {
        var enabled = new[] { true, false, true, true };
        Assert.Equal(0, RadialSelector.Nearest(new Vector2(0.9f, 0.5f), Dirs, enabled, 4));
    }

    [Fact]
    public void Nearest_NoneEnabled_ReturnsMinusOne()
    {
        Assert.Equal(-1, RadialSelector.Nearest(new Vector2(1f, 0f), Dirs, new bool[4], 4));
    }

    [Fact]
    public void HandInsideFlickDistance_GivesNoDirection()
    {
        var s = new RadialSelector { FlickDistance = 0.05f };
        Assert.False(s.Update(new Vector2(0.03f, 0f), out var dir));
        Assert.Equal(Vector2.Zero, dir);
    }

    [Fact]
    public void HandFlick_GivesUnitDirectionThatPicksThatSlice()
    {
        var s = new RadialSelector { FlickDistance = 0.05f };
        Assert.True(s.Update(new Vector2(0.01f, -0.07f), out var dir));
        TestUtil.Near(1f, dir.Length());
        Assert.True(dir.LengthSquared() >= RadialSelector.StickThresholdSq);
        Assert.Equal(2, RadialSelector.Nearest(dir, Dirs, AllOn, 4));
    }

    [Fact]
    public void Selection_IsKeptWhileHandDriftsSlightlyBack()
    {
        var s = new RadialSelector { FlickDistance = 0.05f };
        s.Update(new Vector2(0.06f, 0f), out _);
        Assert.True(s.Update(new Vector2(0.04f, 0f), out _));
        Assert.False(s.Update(new Vector2(0.01f, 0f), out _));
        Assert.False(s.Active);
    }

    [Fact]
    public void HandPastOuterEdge_SelectsNothing()
    {
        var s = new RadialSelector { FlickDistance = 0.05f, MaxDistance = 0.15f };
        // Straight past the drawn ring: empty space, no slice.
        Assert.False(s.Update(new Vector2(0f, 0.2f), out var dir));
        Assert.Equal(Vector2.Zero, dir);
        Assert.True(s.Update(new Vector2(0f, 0.1f), out _));
        // A small overshoot keeps the choice (tremor), a clear one drops it.
        Assert.True(s.Update(new Vector2(0f, 0.155f), out _));
        Assert.False(s.Update(new Vector2(0f, 0.2f), out _));
    }

    /// <summary>The emote wheel at its default size: page 2 is a second ring (#439).</summary>
    private static RadialSelector TwoRings() =>
        new()
        {
            FlickDistance = 0.08f,
            MaxDistance = 0.15f,
            Rings = 2,
            RingStep = WheelSegment.RingStep(0.15f),
        };

    private static bool Move(RadialSelector s, float travel) =>
        s.Update(new Vector2(0f, travel), out _);

    [Fact]
    public void HandTravel_PicksTheRingItIsOver()
    {
        var s = TwoRings();
        Assert.True(Move(s, 0.11f));
        Assert.Equal(0, s.Ring);
        // One quick frame lands on the outer ring.
        Assert.True(Move(s, 0.207f));
        Assert.Equal(1, s.Ring);
        Assert.True(Move(s, 0.255f));
        Assert.False(Move(s, 0.262f));

        // A first pick takes no overshoot, and back in the centre nothing is held.
        Assert.False(Move(TwoRings(), 0.247f));
        Assert.True(Move(s, 0.207f));
        Assert.False(Move(s, 0.02f));
        Assert.True(Move(s, 0.11f));
        Assert.Equal(0, s.Ring);
    }

    [Fact]
    public void BetweenTheRings_TheHeldRingStays()
    {
        var s = TwoRings();
        Move(s, 0.11f);
        Assert.True(Move(s, 0.155f));
        Assert.Equal(0, s.Ring);
        Move(s, 0.207f);
        Assert.True(Move(s, 0.155f));
        Assert.Equal(1, s.Ring);
    }

    [Fact]
    public void SlowPassWithTremor_ChangesRingOnceEachWay()
    {
        var s = TwoRings();
        Move(s, 0.14f);
        const int Frames = 180;
        for (int way = 0; way < 2; way++)
        {
            int changes = 0;
            for (int i = 0; i <= Frames; i++)
            {
                float t = i / (float)Frames;
                float travel = float.Lerp(0.14f, 0.18f, way == 0 ? t : 1f - t);
                int before = s.Ring;
                Assert.True(Move(s, travel + 0.002f * MathF.Sin(i * 0.9f)));
                if (s.Ring != before)
                    changes++;
            }
            Assert.Equal(1, changes);
            Assert.Equal(1 - way, s.Ring);
        }
    }

    [Fact]
    public void NoRings_ActsLikeOne()
    {
        // A wheel without slices after a game update.
        var s = TwoRings();
        s.Rings = 0;
        Assert.True(Move(s, 0.11f));
        Assert.Equal(0, s.Ring);
        Assert.False(Move(s, 0.207f));
        Assert.Equal(0, s.Ring);
    }

    [Fact]
    public void Reset_ClearsActive()
    {
        var s = new RadialSelector();
        s.Update(new Vector2(0f, 0.2f), out _);
        s.Reset();
        Assert.False(s.Active);
    }
}
