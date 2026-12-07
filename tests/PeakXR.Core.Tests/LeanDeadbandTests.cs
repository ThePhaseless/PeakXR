using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class LeanDeadbandTests
{
    static readonly Vector3 Up = Vector3.UnitY;

    [Fact]
    public void SmallOffset_NoLean()
    {
        // MP run 9: a still head read as a want of +-0.009 m from the hip's own sway.
        TestUtil.Near(Vector3.Zero, BodyLean.Deadband(new Vector3(0.009f, 0f, -0.005f), Up));
    }

    [Fact]
    public void RealLean_KeepsItsDirectionAndAllOfItsWant()
    {
        // #293: taking the band off every lean left the eyes 0.02 m short of the head.
        var want = new Vector3(0f, -0.05f, 0.3f);
        var d = BodyLean.Deadband(want, Up);
        TestUtil.Near(-0.05f, d.Y, 1e-6f);
        TestUtil.Near(0.3f, d.Z, 1e-5f);
    }

    [Fact]
    public void Continuous_AtTheBandEdge()
    {
        float e = BodyLean.WantDeadband;
        Assert.True(BodyLean.Deadband(new Vector3(e + 1e-4f, 0f, 0f), Up).X < 3e-4f);
    }

    [Theory]
    [InlineData(0f, 0f, 0.04f)]
    [InlineData(0.1f, -0.03f, 0.153f)] // level 0.183 m, the vr.45 forward lean's want
    public void Ramp_IsWholeFromTwiceTheBand(float x, float y, float z)
    {
        var input = new Vector3(x, y, z);
        TestUtil.Near(input, BodyLean.Deadband(input, Up), 1e-6f);
    }

    [Fact]
    public void Ramp_SlopeAtMostTwo()
    {
        const float step = 0.0005f;
        for (float len = 0.019f; len < 0.045f; len += step)
        {
            float slope =
                (
                    BodyLean.Deadband(new Vector3(len + step, 0f, 0f), Up).X
                    - BodyLean.Deadband(new Vector3(len, 0f, 0f), Up).X
                ) / step;
            Assert.True(slope <= 2f + 1e-3f, $"slope {slope:0.0000} at {len:0.0000} m");
        }
    }

    /// <summary>
    /// MP run 9's sway, modelled: the hip on its stance spring (1 Hz) with light damping, and the lean pushing it
    /// through the feet in proportion to a want that reads the hip's own velocity (the physics step and the rendered
    /// frame see it 0.06 s apart), the loop that kept a still body swaying at 0.04-0.15 m/s. The lean also aims past
    /// the last tick's leg shift, 0.3 of what it bent (#293). Returns hip speeds.
    /// </summary>
    static List<float> Sway(float band, float seconds, float v0 = 0.1f)
    {
        const float dt = 1f / 50f;
        float x = 0.006f,
            v = v0;
        var last = Vector3.Zero;
        var speeds = new List<float>();
        for (float t = 0f; t < seconds; t += dt)
        {
            var want = new Vector3(0.06f * v, 0f, 0f);
            var used = band > 0f ? BodyLean.Aim(want, 0.3f * last, Up) : want + 0.3f * last;
            last = used;
            float a = -40f * x - 2f * v + 50f * used.X;
            v += a * dt;
            x += v * dt;
            speeds.Add(MathF.Abs(v));
        }
        return speeds;
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.4f)]
    [InlineData(0.5f)]
    public void StaticHead_TheSwayDies(float v0)
    {
        // Without the band the model keeps swaying (the bug); with it a still head gives a still body. The ramp and
        // the aim past the leg shift (#293) shrank the model's basin from about 1.15 m/s (the flat band) to 0.51:
        // 0.5 pins that floor. MP run 9 swayed at 0.04-0.15 m/s.
        Assert.True(
            Sway(0f, 10f, v0).Skip(400).Max() > 0.05f,
            "the model should sway without the band"
        );
        float late = Sway(BodyLean.WantDeadband, 10f, v0).Skip(400).Max();
        Assert.True(late < 0.01f, $"hip still at {late:0.000} m/s after 8 s");
    }
}
