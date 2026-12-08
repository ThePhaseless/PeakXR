namespace PeakXR.Core.Tests;

public class HandLagTests
{
    const float Radius = 0.1f;
    const float Omega = 2f * MathF.PI;
    static readonly Vector3 Centre = new(0.3f, 1.2f, 0.4f);
    static readonly Vector3 Right = Vector3.UnitX;
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Offset = new(0.03f, 0.08f, -0.02f);

    /// <summary>Samples over 3 whole periods with the given frame spacings (repeated), the drawn point
    /// <paramref name="lagMs"/> behind the late one plus a fixed offset and optional radial noise.</summary>
    static (float P50, float P95) Run(float lagMs, double[] spacing, Random noise = null)
    {
        var drawn = new Vector3[2048];
        var late = new Vector3[2048];
        int n = 0;
        for (double t = 0; t < 3.0; t += spacing[n % spacing.Length], n++)
        {
            late[n] = HandLag.OnCircle(Centre, Right, Up, Radius, Omega, t);
            var d = HandLag.OnCircle(Centre, Right, Up, Radius, Omega, t - lagMs / 1000.0);
            if (noise != null)
                d += Vector3.Normalize(d - Centre) * (float)((noise.NextDouble() * 2 - 1) * 0.005);
            drawn[n] = d + Offset;
        }
        return HandLag.Measure(drawn, late, n, Right, Up, Omega, new float[2048]);
    }

    static readonly double[] At90Hz = [1.0 / 90];

    [Theory]
    [InlineData(25f, 0.5f)]
    [InlineData(0f, 0.5f)]
    [InlineData(-10f, 0.5f)]
    [InlineData(150f, 1f)]
    [InlineData(300f, 1f)]
    [InlineData(450f, 1f)]
    public void Measure_ReadsTheLagAt90Hz(float lagMs, float tolerance)
    {
        var (p50, p95) = Run(lagMs, At90Hz);
        Assert.InRange(p50, lagMs - tolerance, lagMs + tolerance);
        Assert.InRange(p95, lagMs - tolerance, lagMs + tolerance);
    }

    [Fact]
    public void Measure_IgnoresRadialNoise()
    {
        var (p50, _) = Run(25f, At90Hz, new Random(1));
        Assert.InRange(p50, 24f, 26f);
    }

    [Fact]
    public void Measure_HoldsWithUnevenFrames()
    {
        var (p50, p95) = Run(25f, [0.008, 0.014]);
        Assert.InRange(p50, 24f, 26f);
        Assert.InRange(p95, 24f, 26f);
    }

    [Fact]
    public void Measure_StillTargetIsNaN()
    {
        var late = new Vector3[270];
        var drawn = new Vector3[270];
        for (int i = 0; i < late.Length; i++)
        {
            late[i] = HandLag.OnCircle(Centre, Right, Up, Radius, Omega, i / 90.0);
            drawn[i] = Centre + Offset;
        }
        var (p50, p95) = HandLag.Measure(
            drawn,
            late,
            late.Length,
            Right,
            Up,
            Omega,
            new float[270]
        );
        Assert.True(float.IsNaN(p50));
        Assert.True(float.IsNaN(p95));
    }

    [Fact]
    public void Measure_NoFramesIsNaN()
    {
        var (p50, p95) = HandLag.Measure([], [], 0, Right, Up, Omega, []);
        Assert.True(float.IsNaN(p50));
        Assert.True(float.IsNaN(p95));
    }

    [Fact]
    public void OnCircle_StartsOnRightAndTurnsTowardUp()
    {
        Assert.Equal(
            Centre + Right * Radius,
            HandLag.OnCircle(Centre, Right, Up, Radius, Omega, 0)
        );
        var quarter = HandLag.OnCircle(Centre, Right, Up, Radius, Omega, 0.25);
        Assert.InRange(Vector3.Distance(quarter, Centre + Up * Radius), 0f, 1e-5f);
    }
}
