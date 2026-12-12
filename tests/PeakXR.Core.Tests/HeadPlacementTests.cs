namespace PeakXR.Core.Tests;

public class RaisedViewTests
{
    static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f))
        * 180f
        / MathF.PI;

    static (Vector3 Gaze, Vector3 Up) Head(float pitch, float yaw, float roll)
    {
        var q = UnityQuat.Euler(pitch, yaw, roll);
        return (UnityQuat.Rotate(q, Vector3.UnitZ), UnityQuat.Rotate(q, Vector3.UnitY));
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(-60f, 40f, 0f)]
    [InlineData(60f, -120f, 0f)]
    [InlineData(0f, 90f, 30f)]
    [InlineData(-60f, 10f, 30f)]
    [InlineData(89f, 0f, 0f)]
    public void RaisedAboveTheGaze_TowardTheHeadsUp_AndUprightInView(
        float pitch,
        float yaw,
        float roll
    )
    {
        var (gaze, up) = Head(pitch, yaw, roll);
        var (dir, cardUp) = PanelMath.RaisedView(gaze, up, 22f);
        TestUtil.Near(1f, dir.Length(), 1e-4f);
        TestUtil.Near(1f, cardUp.Length(), 1e-4f);
        TestUtil.Near(22f, Degrees(gaze, dir), 0.05f);
        // Raised along the head's own up: no sideways part in the head's frame, whatever the roll.
        var right = Vector3.Cross(up, gaze);
        TestUtil.Near(0f, Vector3.Dot(dir, right), 1e-4f);
        Assert.True(Vector3.Dot(dir, up) > 0f);
        // Its plane faces the eye (up lies in it) and its up is the head's, turned by the raise only.
        TestUtil.Near(0f, Vector3.Dot(dir, cardUp), 1e-4f);
        TestUtil.Near(22f, Degrees(up, cardUp), 0.05f);
        TestUtil.Near(0f, Vector3.Dot(cardUp, right), 1e-4f);
    }

    [Fact]
    public void UpAlongTheGaze_FallsBackToWorldUp_WithoutNaN()
    {
        var (dir, up) = PanelMath.RaisedView(Vector3.UnitZ, Vector3.UnitZ, 10f);
        Assert.False(float.IsNaN(dir.X) || float.IsNaN(up.Y));
        Assert.True(dir.Y > 0f);
        TestUtil.Near(0f, Vector3.Dot(dir, up), 1e-4f);
    }
}

public class EyeFollowTests
{
    [Fact]
    public void InsideTheDeadZone_TheEyePointStays()
    {
        var f = new EyeFollow();
        var eye = Vector3.Zero;
        for (int i = 0; i < 90; i++)
            eye = f.Update(eye, new Vector3(0.3f, 0f, 0.2f), false, 1f / 90f);
        Assert.Equal(Vector3.Zero, eye);
        Assert.False(f.Gliding);
    }

    [Fact]
    public void AViewCarriedAway_IsCaughtUpWithinTheBudget_ThenStops()
    {
        var f = new EyeFollow();
        var eye = Vector3.Zero;
        var head = new Vector3(3f, 0f, 0f);
        float t = 0f;
        while (t < LazyFollow.CatchUpBudget && (f.Gliding || t == 0f))
        {
            eye = f.Update(eye, head, false, 1f / 90f);
            t += 1f / 90f;
        }
        Assert.False(f.Gliding);
        Assert.True(Vector3.Distance(eye, head) <= f.Settle);
        // Settled: a small lean afterwards leaves it where it is.
        var settled = eye;
        eye = f.Update(eye, head + new Vector3(0.2f, 0f, 0f), false, 1f / 90f);
        Assert.Equal(settled, eye);
    }

    [Fact]
    public void Held_NeverMoves()
    {
        var f = new EyeFollow();
        var eye = f.Update(Vector3.Zero, new Vector3(3f, 0f, 0f), true, 0.1f);
        Assert.Equal(Vector3.Zero, eye);
        Assert.False(f.Gliding);
    }

    /// <summary>Runs <paramref name="f"/> with the head at <paramref name="head"/>(seconds since the start).</summary>
    static Vector3 Run(
        EyeFollow f,
        Vector3 eye,
        Func<float, Vector3> head,
        float seconds,
        bool hold = false
    )
    {
        for (float t = 0f; t < seconds; t += 1f / 90f)
            eye = f.Update(eye, head(t), hold, 1f / 90f);
        return eye;
    }

    [Fact]
    public void WithADwell_WaitsForTheHeadToStop()
    {
        var f = new EyeFollow { DeadZone = 0.4f, Dwell = 0.4f };
        // Walking off at 0.6 m/s: past the dead zone for over a second, never still.
        var eye = Run(f, Vector3.Zero, t => new Vector3(0.6f * t, 0f, 0f), 2f);
        Assert.Equal(Vector3.Zero, eye);
        // Stopped at 1.2 m, with a standing head's sway.
        var stop = new Vector3(1.2f, 0f, 0f);
        eye = Run(f, eye, t => stop + new Vector3(0f, 0f, 0.01f * MathF.Sin(6f * t)), 0.3f);
        Assert.Equal(Vector3.Zero, eye);
        eye = Run(f, eye, _ => stop, 1f);
        Assert.Equal(stop, eye);
    }

    [Fact]
    public void WithADwell_ALeanOutAndBackLeavesItStill()
    {
        var f = new EyeFollow { DeadZone = 0.4f, Dwell = 0.4f };
        // 0.6 m out and back in a second, over and over.
        var eye = Run(
            f,
            Vector3.Zero,
            t => new Vector3(0f, 0f, 0.6f * MathF.Sin(MathF.PI * t)),
            6f
        );
        Assert.Equal(Vector3.Zero, eye);
    }

    [Fact]
    public void WithADwell_AHoldStartsItAgain()
    {
        var f = new EyeFollow { DeadZone = 0.4f, Dwell = 0.4f };
        var away = new Vector3(1f, 0f, 0f);
        var eye = Run(f, Vector3.Zero, _ => away, 3f, hold: true);
        Assert.Equal(Vector3.Zero, eye);
        // Let go: still a moment before anything moves under the finger.
        eye = Run(f, eye, _ => away, 0.3f);
        Assert.Equal(Vector3.Zero, eye);
        Assert.Equal(away, Run(f, eye, _ => away, 1.5f));
    }
}
