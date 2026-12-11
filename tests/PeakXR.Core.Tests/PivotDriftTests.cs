namespace PeakXR.Core.Tests;

public class PivotDriftTests
{
    const float Dt = 1f / 36f;

    // b54 vr.45b: beach sand rising about 20 degrees along +z.
    static float Ground(Vector2 p) => 0.36f * p.Y;

    /// <summary>The rig's loop: the drift from last frame's hold, the ground under the feet less it, then the view.</summary>
    sealed class Rig
    {
        readonly PivotDrift drift = new();
        readonly ViewHeight height = new();
        public Vector2 Offset => drift.Offset;

        public float Step(Vector2 feet, Vector2 pivotDrawn, bool walking)
        {
            var at = feet - drift.Update(pivotDrawn, feet, height.Holding, walking);
            // The body stands 1.6 m over the ground its feet are on.
            return height.Update(Ground(feet) + 1.6f, Ground(at), true, Dt);
        }

        public float Stand(Vector2 feet, Vector2 pivotDrawn, float seconds)
        {
            float view = 0f;
            for (float t = 0f; t < seconds; t += Dt)
                view = Step(feet, pivotDrawn, false);
            return view;
        }
    }

    /// <summary>The body orbits the view 0.153 m out while the head turns in place, as b54's vr.45b root did.</summary>
    static Vector2 Orbit(float deg)
    {
        float a = deg * MathF.PI / 180f;
        return new Vector2(0.153f * MathF.Sin(a), -0.153f * MathF.Cos(a));
    }

    [Fact]
    public void HeadTurnOnASlope_KeepsTheViewHeight()
    {
        // vr.45b: a 180 degree turn and back swung the feet 0.3 m up the sand; the view rose 0.112 m with them.
        var rig = new Rig();
        var start = Orbit(0f);
        float before = rig.Stand(start, Vector2.Zero, 1f);
        float min = before,
            max = before;
        for (float deg = 0f; deg <= 180f; deg += 2f)
        {
            float v = rig.Step(Orbit(deg), Orbit(deg) - start, false);
            min = MathF.Min(min, v);
            max = MathF.Max(max, v);
        }
        for (float deg = 180f; deg >= 0f; deg -= 2f)
        {
            float v = rig.Step(Orbit(deg), Orbit(deg) - start, false);
            min = MathF.Min(min, v);
            max = MathF.Max(max, v);
        }
        Assert.True(max - min < 0.002f, $"view moved {max - min:0.000} m");
        TestUtil.Near(0f, rig.Offset.Length(), 1e-4f);
    }

    [Fact]
    public void StanceWalkUpTheSlope_LiftsTheView()
    {
        // A step the walk takes is the player's: the view goes up with the ground the feet reach.
        var rig = new Rig();
        float before = rig.Stand(Vector2.Zero, Vector2.Zero, 1f);
        var feet = Vector2.Zero;
        for (int i = 0; i < 10; i++)
        {
            feet += new Vector2(0f, 0.03f);
            rig.Step(feet, Vector2.Zero, true);
        }
        float after = rig.Stand(feet, Vector2.Zero, 1f);
        TestUtil.Near(0.3f * 0.36f, after - before, 1e-3f);
    }

    [Fact]
    public void WalkAfterATurn_PaysTheDriftBack()
    {
        // After a 180 the feet stand 0.306 m uphill of where the view reads the ground; a 0.5 m walk brings the view
        // onto the ground the body stands on.
        var rig = new Rig();
        var start = Orbit(0f);
        rig.Stand(start, Vector2.Zero, 1f);
        for (float deg = 0f; deg <= 180f; deg += 2f)
            rig.Step(Orbit(deg), Orbit(deg) - start, false);
        var pivot = Orbit(180f) - start;
        TestUtil.Near(0.306f, rig.Offset.Length(), 1e-3f);
        var feet = Orbit(180f);
        for (int i = 0; i < 25; i++)
        {
            feet += new Vector2(0.02f, 0f);
            rig.Step(feet, pivot, true);
        }
        TestUtil.Near(0f, rig.Offset.Length(), 1e-4f);
        float view = rig.Stand(feet, pivot, 1f);
        TestUtil.Near(Ground(feet) + 1.6f, view, 0.005f);
    }

    [Fact]
    public void NoHold_ForgetsTheDrift()
    {
        // Released (a jump, a crouch, stick walking), the view rides the body and the next hold starts on the feet.
        var d = new PivotDrift();
        d.Update(Vector2.Zero, Vector2.Zero, true, false);
        d.Update(new Vector2(0.1f, 0f), new Vector2(0.1f, 0f), true, false);
        TestUtil.Near(0.1f, d.Offset.X, 1e-5f);
        d.Update(new Vector2(0.2f, 0f), new Vector2(0.2f, 0f), false, false);
        Assert.Equal(Vector2.Zero, d.Offset);
    }
}
