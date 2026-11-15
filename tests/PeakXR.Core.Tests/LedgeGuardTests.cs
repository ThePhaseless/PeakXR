namespace PeakXR.Core.Tests;

public class LedgeGuardTests
{
    const float MaxAngle = 50f;
    static readonly Vector3 Feet = new(12f, 3f, -40f);

    /// <summary>The ground's height at a level offset from <see cref="Feet"/>; NaN where there is none.</summary>
    delegate float Ground(float dx, float dz);

    static float Tan(float deg) => MathF.Tan(deg * MathF.PI / 180f);

    /// <summary>Casts the guard's seven rays down onto <paramref name="ground"/> with the extents the guard gives, so
    /// a test also proves the rays reach the surface.</summary>
    static LedgeHits Cast(Ground ground, Vector2 move)
    {
        var (above, length) = LedgeGuard.RayExtent(move.Length(), MaxAngle);
        var feet = new Vector2(Feet.X, Feet.Z);
        var stand = LedgeGuard.StandPoint(feet, move);
        LedgeHit Ray(Vector2 at)
        {
            float y = ground(at.X - feet.X, at.Y - feet.Y);
            float top = Feet.Y + above;
            return !float.IsNaN(y) && y <= top && y >= top - length
                ? new LedgeHit(new Vector3(at.X, y, at.Y))
                : default;
        }
        return new LedgeHits(
            Ray(stand),
            Ray((feet + stand) * 0.5f),
            Ray(LedgeGuard.CornerPoint(stand, 0)),
            Ray(LedgeGuard.CornerPoint(stand, 1)),
            Ray(LedgeGuard.CornerPoint(stand, 2)),
            Ray(LedgeGuard.CornerPoint(stand, 3))
        );
    }

    static bool Stand(Ground ground, Vector3 normal, Vector2 move, out string why)
    {
        var hits = Cast(ground, move);
        return LedgeGuard.CanStand(Feet, normal, move, in hits, MaxAngle, out why);
    }

    /// <summary>Flat ground at the feet, and at <paramref name="far"/> below or above them past 0.2 m along x.</summary>
    static Ground Step(float far) => (dx, _) => Feet.Y + (dx > 0.2f ? far : 0f);

    /// <summary>A plane through the feet rising along x at <paramref name="deg"/>.</summary>
    static Ground Plane(float deg) => (dx, _) => Feet.Y + dx * Tan(deg);

    static Vector3 PlaneNormal(float deg) => Vector3.Normalize(new Vector3(-Tan(deg), 1f, 0f));

    static LedgeHit Flat(Vector2 at) => new(new Vector3(at.X, Feet.Y, at.Y));

    /// <summary>Flat hits for a 0.3 m move along x, with the chosen rays missing.</summary>
    static LedgeHits FlatHits(bool centre = true, int corners = 4)
    {
        var feet = new Vector2(Feet.X, Feet.Z);
        var stand = LedgeGuard.StandPoint(feet, new Vector2(0.3f, 0f));
        return new LedgeHits(
            centre ? Flat(stand) : default,
            Flat((feet + stand) * 0.5f),
            corners > 0 ? Flat(LedgeGuard.CornerPoint(stand, 0)) : default,
            corners > 1 ? Flat(LedgeGuard.CornerPoint(stand, 1)) : default,
            corners > 2 ? Flat(LedgeGuard.CornerPoint(stand, 2)) : default,
            corners > 3 ? Flat(LedgeGuard.CornerPoint(stand, 3)) : default
        );
    }

    [Fact]
    public void Drop_HalfMetreAllowed_PastItRefused()
    {
        var move = new Vector2(0.3f, 0f);
        Assert.True(Stand(Step(-0.5f), Vector3.UnitY, move, out var why), why);
        Assert.Null(why);
        Assert.False(Stand(Step(-0.51f), Vector3.UnitY, move, out why));
        Assert.NotNull(why);
    }

    [Fact]
    public void StepUp_Allowed()
    {
        Assert.True(Stand(Step(0.4f), Vector3.UnitY, new Vector2(0.3f, 0f), out var why), why);
    }

    [Fact]
    public void NoCentreHit_Refused()
    {
        var hits = FlatHits(centre: false);
        Assert.False(
            LedgeGuard.CanStand(
                Feet,
                Vector3.UnitY,
                new Vector2(0.3f, 0f),
                in hits,
                MaxAngle,
                out var why
            )
        );
        Assert.NotNull(why);
    }

    [Fact]
    public void GapHalfway_Refused()
    {
        // A crevice between the feet and the stand point: the halfway ray finds nothing.
        Ground ground = (dx, _) => dx is > 0.15f and < 0.3f ? float.NaN : Feet.Y;
        Assert.False(Stand(ground, Vector3.UnitY, new Vector2(0.3f, 0f), out _));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void Corners_FewerThanThreeRefused(int corners, bool allowed)
    {
        var hits = FlatHits(corners: corners);
        Assert.Equal(
            allowed,
            LedgeGuard.CanStand(
                Feet,
                Vector3.UnitY,
                new Vector2(0.3f, 0f),
                in hits,
                MaxAngle,
                out _
            )
        );
    }

    [Fact]
    public void SlopePastMaxAngle_Refused()
    {
        // The feet stand on the steep plane too, so only the slope can refuse.
        Assert.False(Stand(Plane(55f), PlaneNormal(55f), new Vector2(0.3f, 0f), out var why));
        Assert.NotNull(why);
    }

    [Fact]
    public void StandPoint_SitsProbePastTheMove()
    {
        TestUtil.Near(
            new Vector3(1.39f, 2.52f, 0f),
            new Vector3(LedgeGuard.StandPoint(new Vector2(1f, 2f), new Vector2(0.3f, 0.4f)), 0f)
        );
        Assert.Equal(new Vector2(1f, 2f), LedgeGuard.StandPoint(new Vector2(1f, 2f), Vector2.Zero));
    }

    [Fact]
    public void RayExtent_ClearsWalkableSlopes()
    {
        var (above, length) = LedgeGuard.RayExtent(0.3f, MaxAngle);
        TestUtil.Near(0.5f + 0.45f * Tan(MaxAngle), above);
        TestUtil.Near(1f + 0.9f * Tan(MaxAngle), length);
    }

    [Theory]
    [InlineData(0.05f, 35f)]
    [InlineData(0.3f, 35f)]
    [InlineData(0.45f, 35f)]
    [InlineData(0.05f, 45f)]
    [InlineData(0.3f, 45f)]
    [InlineData(0.45f, 45f)]
    [InlineData(0.05f, 48f)]
    [InlineData(0.3f, 48f)]
    [InlineData(0.45f, 48f)]
    public void WalkableSlope_AllowedUpAndDown(float move, float deg)
    {
        Assert.True(
            Stand(Plane(deg), PlaneNormal(deg), new Vector2(move, 0f), out var why),
            $"up: {why}"
        );
        Assert.True(
            Stand(Plane(deg), PlaneNormal(deg), new Vector2(-move, 0f), out why),
            $"down: {why}"
        );
    }

    [Fact]
    public void SteepFacetUnderTheStandPoint_Allowed()
    {
        // One 60 degree facet on 45 degree rock: a single ray's normal would refuse it, four hits do not.
        const float at = 0.45f;
        Ground ground = (dx, _) =>
            Feet.Y + dx + MathF.Max(0f, 0.05f - MathF.Abs(dx - at)) * (Tan(60f) - 1f);
        Assert.True(Stand(ground, PlaneNormal(45f), new Vector2(0.3f, 0f), out var why), why);
    }

    [Fact]
    public void SlopeEndingInAStepDown_Refused()
    {
        // Downhill along -x on 45 degree rock that ends in a 0.6 m step past 0.3 m.
        Ground ground = (dx, _) => Feet.Y + dx - (dx < -0.3f ? 0.6f : 0f);
        Assert.False(Stand(ground, PlaneNormal(45f), new Vector2(-0.3f, 0f), out var why));
        Assert.NotNull(why);
    }

    [Fact]
    public void NoGroundNormal_JudgedLevel()
    {
        Assert.False(Stand(Step(-0.6f), Vector3.Zero, new Vector2(0.3f, 0f), out _));
        Assert.True(Stand(Step(-0.4f), Vector3.Zero, new Vector2(0.3f, 0f), out var why), why);
    }

    /// <summary>The four corner hits around the feet on <paramref name="ground"/>, <paramref name="missing"/> left
    /// out (-1 for none).</summary>
    static LedgeHit[] Corners(Ground ground, int missing = -1)
    {
        var feet = new Vector2(Feet.X, Feet.Z);
        var hits = new LedgeHit[4];
        for (int i = 0; i < 4; i++)
        {
            var at = LedgeGuard.CornerPoint(feet, i);
            hits[i] =
                i == missing
                    ? default
                    : new LedgeHit(new Vector3(at.X, ground(at.X - feet.X, at.Y - feet.Y), at.Y));
        }
        return hits;
    }

    static float AngleDeg(Vector3 a, Vector3 b) =>
        MathF.Acos(MathF.Min(1f, Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b))))
        * 180f
        / MathF.PI;

    [Fact]
    public void TryPlane_FourHits_NormalPointsUp()
    {
        // The raw cross product of the diagonals points down, so this catches a missing orientation.
        var h = Corners(Plane(30f));
        Assert.True(LedgeGuard.TryPlane(in h[0], in h[1], in h[2], in h[3], out var normal));
        Assert.True(normal.Y > 0f, $"{normal}");
        var want = new Vector3(-MathF.Sin(MathF.PI / 6f), MathF.Cos(MathF.PI / 6f), 0f);
        Assert.True(AngleDeg(want, normal) <= 0.1f, $"expected {want}, got {normal}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TryPlane_ThreeHits_SameNormal(int missing)
    {
        var h = Corners(Plane(30f), missing);
        Assert.True(LedgeGuard.TryPlane(in h[0], in h[1], in h[2], in h[3], out var normal));
        Assert.True(AngleDeg(PlaneNormal(30f), normal) <= 0.1f, $"{normal}");
    }

    [Fact]
    public void TryPlane_TwoHits_False()
    {
        var h = Corners(Plane(30f), 0);
        h[2] = default;
        Assert.False(LedgeGuard.TryPlane(in h[0], in h[1], in h[2], in h[3], out _));
    }

    [Fact]
    public void PieceNormal_LevelRaysBeatATiltedGameNormal()
    {
        // r6 vr.311 snap 90: the game's highest-contact normal tilted about 11 degrees under a raised foot.
        var h = Corners(Plane(0f));
        var game = PlaneNormal(11f);
        var normal = LedgeGuard.PieceNormal(
            in h[0],
            in h[1],
            in h[2],
            in h[3],
            game,
            MaxAngle,
            out bool fromRays
        );
        Assert.True(fromRays);
        TestUtil.Near(Vector3.UnitY, normal);
        Assert.Equal(0f, BodyPivot.SlopeY(new Vector2(0.05f, 0f), normal));
    }

    [Fact]
    public void PieceNormal_TwoHits_GameNormal()
    {
        var h = Corners(Plane(0f), 1);
        h[3] = default;
        var game = PlaneNormal(11f);
        var normal = LedgeGuard.PieceNormal(
            in h[0],
            in h[1],
            in h[2],
            in h[3],
            game,
            MaxAngle,
            out bool fromRays
        );
        Assert.False(fromRays);
        Assert.Equal(game, normal);
    }

    [Fact]
    public void PieceNormal_PlanePastMaxAngle_GameNormal()
    {
        var h = Corners(Plane(60f));
        var game = PlaneNormal(11f);
        var normal = LedgeGuard.PieceNormal(
            in h[0],
            in h[1],
            in h[2],
            in h[3],
            game,
            MaxAngle,
            out bool fromRays
        );
        Assert.False(fromRays);
        Assert.Equal(game, normal);
    }

    [Fact]
    public void PieceNormal_BumpUnderOneCorner_GameNormal()
    {
        // A 5 cm pebble under one of four rays 0.2 m apart would tilt the diagonals' plane about 14 degrees.
        var h = Corners(Plane(0f));
        h[1] = new LedgeHit(h[1].Point + new Vector3(0f, 0.05f, 0f));
        var game = PlaneNormal(11f);
        var normal = LedgeGuard.PieceNormal(
            in h[0],
            in h[1],
            in h[2],
            in h[3],
            game,
            MaxAngle,
            out bool fromRays
        );
        Assert.False(fromRays);
        Assert.Equal(game, normal);
    }
}
