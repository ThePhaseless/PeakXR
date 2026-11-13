namespace PeakXR.Core.Tests;

public class NeckFitTests
{
    // A neck 0.08 m back and 0.15 m down from the eyes, at a fixed point in tracking space.
    static readonly Vector3 Offset = new(0f, -0.15f, -0.08f);
    static readonly Vector3 Pivot = new(0.4f, 1.45f, -0.3f);

    /// <summary>Gaussian noise (Box-Muller) with standard deviation <paramref name="sigma"/> on each axis.</summary>
    static Vector3 Noise(Random rng, float sigma)
    {
        float G()
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2)) * sigma;
        }
        return new Vector3(G(), G(), G());
    }

    /// <summary>Feeds head poses turning about <paramref name="pivotAt"/> over a yaw and pitch grid.</summary>
    static NeckFit Sweep(
        float yawMax,
        float pitchMin,
        float pitchMax,
        float noise,
        Func<int, Vector3> pivotAt
    )
    {
        var fit = new NeckFit();
        var rng = new Random(7);
        int i = 0;
        for (float yaw = -yawMax; yaw <= yawMax + 0.01f; yaw += 10f)
        for (float pitch = pitchMin; pitch <= pitchMax + 0.01f; pitch += 10f)
        {
            var rot = UnityQuat.Euler(pitch, yaw, 0f);
            var head = pivotAt(i++) - UnityQuat.Rotate(rot, Offset) + Noise(rng, noise);
            fit.Add(head, rot);
        }
        return fit;
    }

    [Fact]
    public void RecoversAKnownPivot()
    {
        var fit = Sweep(70f, -70f, 30f, 0.003f, _ => Pivot);

        Assert.True(fit.TrySolve(out var offset, out var pivot, out float rms));
        TestUtil.Near(Offset, offset, 0.005f);
        TestUtil.Near(Pivot, pivot, 0.005f);
        Assert.True(rms < 0.015f, $"rms {rms}");
        TestUtil.Near(140f, fit.YawSpan, 0.01f);
        TestUtil.Near(100f, fit.PitchSpan, 0.01f);
    }

    [Fact]
    public void YawOnly_LeavesTheDropUnknown()
    {
        var fit = Sweep(70f, 0f, 0f, 0.003f, _ => Pivot);

        Assert.Equal(0f, fit.PitchSpan, 3);
        Assert.False(fit.TrySolve(out _, out _, out _));
    }

    [Fact]
    public void ATorsoThatMoves_FailsTheResidual()
    {
        // The chest sways 4 cm out of step with the head sweep, so no single pivot fits.
        var fit = Sweep(
            70f,
            -70f,
            30f,
            0.003f,
            i => Pivot + new Vector3(0.04f * MathF.Sin(i * 1.3f), 0f, 0.04f * MathF.Cos(i * 0.7f))
        );

        Assert.False(fit.TrySolve(out _, out _, out float rms));
        Assert.True(rms >= 0.015f, $"rms {rms}");
    }

    [Fact]
    public void Reset_ForgetsEverySample()
    {
        var fit = Sweep(70f, -70f, 30f, 0f, _ => Pivot);
        fit.Reset();

        Assert.Equal(0, fit.Count);
        Assert.Equal(0f, fit.YawSpan);
        Assert.False(fit.TrySolve(out _, out _, out _));
    }

    [Fact]
    public void Point_IsTheHeadPlusTheRotatedOffsetTimesScale()
    {
        var head = new Vector3(0.2f, 1.6f, 0.1f);
        var rot = UnityQuat.Euler(-30f, 45f, 10f);

        var neck = HeadNeck.Point(head, rot, Offset, 2f);

        TestUtil.Near(head + UnityQuat.Rotate(rot, Offset) * 2f, neck, 1e-5f);
        TestUtil.Near(head, HeadNeck.Point(head, rot, Offset, 0f), 1e-6f);
    }
}
