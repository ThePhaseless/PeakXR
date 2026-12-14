using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class WalkRippleTests
{
    static WalkRipple Read(Func<float, Vector2> off, float jitter = 0f)
    {
        var times = new List<float>();
        var track = new List<Vector2>();
        var ahead = Vector2.Normalize(new Vector2(1f, 2f));
        var side = new Vector2(ahead.Y, -ahead.X);
        for (int i = 0; i < 144; i++)
        {
            // Frames are never even: the read goes by time, not by count.
            float t = 5f + i / 72f + jitter * MathF.Sin(i * 2.3f);
            var o = off(t);
            times.Add(t);
            track.Add(new Vector2(16f, -373f) + ahead * (2.6f * t + o.Y) + side * o.X);
        }
        return WalkRipple.Read(times, track, 1f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.004f)]
    public void AStraightSteadyWalk_HasNone(float jitter)
    {
        var r = Read(_ => Vector2.Zero, jitter);
        TestUtil.Near(2.6f, r.Speed, 1e-3f);
        TestUtil.Near(0f, r.Along, 5e-4f);
        TestUtil.Near(0f, r.Across, 5e-4f);
        TestUtil.Near(0f, r.FrameStep, 5e-4f);
    }

    [Fact]
    public void ASwing_ReadsWhole_AndOnItsOwnAxis()
    {
        var along = Read(t => new Vector2(0f, 0.015f * MathF.Sin(2f * MathF.PI * t)));
        // The line takes a little of a sine that starts at zero.
        Assert.InRange(along.SwingAlong, 0.024f, 0.031f);
        Assert.InRange(along.Along, 0.028f, 0.036f);
        TestUtil.Near(0f, along.SwingAcross, 5e-4f);
        // 0.015 m at 1 Hz moves 0.0013 m a frame at 72 Hz.
        Assert.InRange(along.FrameStep, 0.0011f, 0.0016f);
        var across = Read(t => new Vector2(0.015f * MathF.Cos(2f * MathF.PI * t), 0f));
        TestUtil.Near(0.03f, across.SwingAcross, 1e-3f);
        TestUtil.Near(0f, across.SwingAlong, 5e-4f);
    }

    [Fact]
    public void AStride_IsNoSwing()
    {
        var r = Read(t => new Vector2(0f, 0.015f * MathF.Sin(4f * MathF.PI * t)));
        Assert.InRange(r.SwingAlong, 0f, 0.003f);
        Assert.InRange(r.Along, 0.028f, 0.036f);
    }

    [Fact]
    public void ALurch_StandsOutOfTheNoiseBeforeIt()
    {
        var times = new List<float>();
        var track = new List<Vector2>();
        for (int i = 0; i < 200; i++)
        {
            float t = i / 72f;
            times.Add(t);
            var noise = new Vector2(0.002f * MathF.Sin(i * 1.7f), 0f);
            track.Add(new Vector2(3f, 4f) + noise + (t < 1f ? default : new Vector2(0f, 0.05f)));
        }
        var (before, after) = WalkRipple.Lurch(times, track, 1f);
        Assert.InRange(before, 0.0015f, 0.0025f);
        Assert.InRange(after, 0.05f, 0.0505f);
        Assert.True(float.IsNaN(WalkRipple.Lurch(times, track, 9f).After));
        Assert.True(float.IsNaN(WalkRipple.Lurch(times, track, -1f).After));
    }

    [Fact]
    public void TooFewFrames_ReadNothing() =>
        Assert.True(float.IsNaN(WalkRipple.Read([0f], [Vector2.Zero], 1f).Along));
}
