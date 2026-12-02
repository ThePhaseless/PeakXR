namespace PeakXR.Core.Tests;

public class PackSpawnTests
{
    // An upright pack's box in its item frame: 0.5 wide, 0.7 tall, 0.35 deep, the root at its bottom middle.
    private static readonly Vector3 Min = new(-0.25f, 0f, -0.175f);
    private static readonly Vector3 Max = new(0.25f, 0.7f, 0.175f);

    /// <summary>Ground under the box's corners: a plane rising <c>grade</c> per metre along +x.</summary>
    private readonly struct Slope : PackStrap.IGroundProbe
    {
        public Slope(float y0, float grade)
        {
            Y0 = y0;
            Grade = grade;
        }

        public float Y0 { get; }
        public float Grade { get; }

        public float At(float x) => Y0 + (Grade * x);

        public float Depth(Vector3 pos, Quaternion rot)
        {
            float deepest = 0f;
            for (int i = 0; i < 8; i++)
            {
                var c =
                    pos
                    + new Vector3(
                        (i & 1) == 0 ? Min.X : Max.X,
                        (i & 2) == 0 ? Min.Y : Max.Y,
                        (i & 4) == 0 ? Min.Z : Max.Z
                    );
                deepest = MathF.Max(deepest, At(c.X) - c.Y);
            }
            return deepest;
        }
    }

    private static float Gap(Vector3 root, BodyShape[] body) =>
        PackSpawn.BodyGap(root + Min, root + Max, body, body.Length);

    [Fact]
    public void BoxDistanceIsZeroInsideAndEuclideanOutside()
    {
        var lo = new Vector3(0f, 0f, 0f);
        var hi = new Vector3(1f, 1f, 1f);
        Assert.Equal(0f, PackSpawn.BoxDistance(new Vector3(0.5f, 0.2f, 0.9f), lo, hi));
        TestUtil.Near(0.3f, PackSpawn.BoxDistance(new Vector3(1.3f, 0.5f, 0.5f), lo, hi));
        TestUtil.Near(
            MathF.Sqrt(0.2f * 0.2f * 3f),
            PackSpawn.BoxDistance(new Vector3(-0.2f, -0.2f, 1.2f), lo, hi)
        );
    }

    [Fact]
    public void SegmentBoxDistanceFindsTheNearestPointBetweenTheEnds()
    {
        var lo = new Vector3(0f, 0f, 0f);
        var hi = new Vector3(1f, 1f, 1f);
        // Both ends 1 m out, the middle passes 0.1 m over the box's top.
        TestUtil.Near(
            0.1f,
            PackSpawn.SegmentBoxDistance(
                new Vector3(-1f, 1.1f, 0.5f),
                new Vector3(2f, 1.1f, 0.5f),
                lo,
                hi
            ),
            1e-3f
        );
        // Through the box.
        TestUtil.Near(
            0f,
            PackSpawn.SegmentBoxDistance(
                new Vector3(-1f, 0.5f, 0.5f),
                new Vector3(2f, 0.5f, 0.5f),
                lo,
                hi
            ),
            1e-3f
        );
        // A point segment.
        TestUtil.Near(
            0.5f,
            PackSpawn.SegmentBoxDistance(
                new Vector3(0.5f, 1.5f, 0.5f),
                new Vector3(0.5f, 1.5f, 0.5f),
                lo,
                hi
            ),
            1e-3f
        );
    }

    [Fact]
    public void AwayIsFlatAndFallsBackOnTheBodyAxis()
    {
        var away = PackSpawn.Away(
            new Vector3(0f, 1f, 0f),
            new Vector3(0.3f, 0.2f, 0.4f),
            Vector3.UnitZ
        );
        TestUtil.Near(new Vector3(0.6f, 0f, 0.8f), away);
        // Straight above or below the body: the fallback, made flat and unit.
        TestUtil.Near(
            Vector3.UnitX,
            PackSpawn.Away(
                new Vector3(0f, 1f, 0f),
                new Vector3(0f, 0.2f, 0f),
                new Vector3(2f, 1f, 0f)
            )
        );
    }

    [Fact]
    public void AClearSpawnOverFlatGroundStaysPut()
    {
        var ground = new Slope(0f, 0f);
        var root = new Vector3(1f, 0.05f, 0f);
        var arm = new[]
        {
            new BodyShape(new Vector3(-0.5f, 1f, 0f), new Vector3(-0.5f, 1.5f, 0f), 0.06f, false),
        };
        var at = PackSpawn.Place(
            ref ground,
            root,
            Min,
            Max,
            arm,
            1,
            Vector3.UnitX,
            out float pushed,
            out float lifted
        );
        TestUtil.Near(root, at);
        Assert.Equal(0f, pushed);
        Assert.Equal(0f, lifted);
    }

    [Fact]
    public void ASpawnInsideTheArmIsPushedJustClearOfIt()
    {
        var ground = new Slope(-5f, 0f);
        // The carrying forearm runs through the pack's upper half, along z.
        var body = new[]
        {
            new BodyShape(
                new Vector3(0.1f, 0.5f, -0.3f),
                new Vector3(0.1f, 0.5f, 0.3f),
                0.05f,
                false
            ),
        };
        var root = new Vector3(0f, 0f, 0f);
        Assert.True(Gap(root, body) < 0f);
        var at = PackSpawn.Place(
            ref ground,
            root,
            Min,
            Max,
            body,
            1,
            -Vector3.UnitX,
            out float pushed,
            out _
        );
        Assert.True(Gap(at, body) >= PackSpawn.Clearance - 1e-4f, $"gap {Gap(at, body)}");
        // The least push that clears: the box's +x face to 0.1 - 0.05 - clearance, within one march step.
        float want = 0.25f - (0.1f - 0.05f - PackSpawn.Clearance);
        Assert.InRange(pushed, want - 1e-4f, want + PackSpawn.PushStep + 1e-4f);
        TestUtil.Near(new Vector3(-pushed, 0f, 0f), at);
    }

    [Fact]
    public void APushClearsEveryPartNotOnlyTheNearest()
    {
        var ground = new Slope(-5f, 0f);
        // An arm through the pack, the torso and a leg beside it on the push side's other end: the push must leave
        // the box clear of all three.
        var body = new[]
        {
            new BodyShape(new Vector3(0f, 0.5f, -0.3f), new Vector3(0f, 0.5f, 0.3f), 0.05f, false),
            new BodyShape(new Vector3(-0.3f, 0.6f, 0f), new Vector3(-0.3f, 1.2f, 0f), 0.15f, false),
            new BodyShape(
                new Vector3(-0.2f, 0f, 0.1f),
                new Vector3(-0.2f, 0.5f, 0.1f),
                0.07f,
                false
            ),
        };
        var at = PackSpawn.Place(
            ref ground,
            Vector3.Zero,
            Min,
            Max,
            body,
            3,
            Vector3.UnitX,
            out float pushed,
            out _
        );
        for (int i = 0; i < body.Length; i++)
            Assert.True(
                PackSpawn.BodyGap(at + Min, at + Max, body, i + 1) >= PackSpawn.Clearance - 1e-4f,
                $"part {i} gap {PackSpawn.BodyGap(at + Min, at + Max, body, i + 1)}"
            );
        Assert.True(pushed > 0f && pushed <= PackSpawn.MaxPush);
    }

    [Fact]
    public void ACornerInASlopeLiftsThePackClearOfIt()
    {
        // 30 % grade along x: the straight-down ray under the centre misses the uphill corners.
        var ground = new Slope(0f, 0.3f);
        var root = new Vector3(0f, 0.01f, 0f);
        Assert.True(ground.Depth(root, Quaternion.Identity) > 0f);
        var at = PackSpawn.Place(
            ref ground,
            root,
            Min,
            Max,
            System.Array.Empty<BodyShape>(),
            0,
            Vector3.UnitX,
            out float pushed,
            out float lifted
        );
        Assert.Equal(0f, pushed);
        TestUtil.Near(0.075f - 0.01f + PackStrap.DropClear, lifted);
        TestUtil.Near(0f, ground.Depth(at, Quaternion.Identity));
        TestUtil.Near(root.X, at.X);
        TestUtil.Near(root.Z, at.Z);
    }

    [Fact]
    public void APushUphillIsLiftedAndStillClearOfTheBody()
    {
        // The push goes uphill into the slope; the lift after it must not bring the box back into the arm above.
        var ground = new Slope(0f, 0.5f);
        var body = new[]
        {
            new BodyShape(
                new Vector3(-0.1f, 0.4f, -0.3f),
                new Vector3(-0.1f, 0.4f, 0.3f),
                0.05f,
                false
            ),
        };
        var root = new Vector3(0f, 0.2f, 0f);
        var at = PackSpawn.Place(
            ref ground,
            root,
            Min,
            Max,
            body,
            1,
            Vector3.UnitX,
            out float pushed,
            out float lifted
        );
        Assert.True(pushed > 0f);
        Assert.True(lifted > 0f);
        TestUtil.Near(0f, ground.Depth(at, Quaternion.Identity));
        Assert.True(Gap(at, body) >= PackSpawn.Clearance - 1e-4f, $"gap {Gap(at, body)}");
    }

    [Fact]
    public void APushStopsAtItsCap()
    {
        var ground = new Slope(-5f, 0f);
        var body = new[]
        {
            new BodyShape(new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f), 3f, false),
        };
        PackSpawn.Place(
            ref ground,
            Vector3.Zero,
            Min,
            Max,
            body,
            1,
            Vector3.UnitX,
            out float pushed,
            out _
        );
        TestUtil.Near(PackSpawn.MaxPush, pushed, PackSpawn.PushStep);
    }

    [Fact]
    public void ThePushTakesTheShortestWayOut()
    {
        // A forearm along x through the box's back half: along it (the away way, +x) the box must clear its whole
        // length, past the 0.8 m cap; +z clears it in 0.105 m, -z in 0.405 m. The least push wins.
        var body = new[]
        {
            new BodyShape(
                new Vector3(-0.6f, 0.5f, -0.15f),
                new Vector3(0.6f, 0.5f, -0.15f),
                0.05f,
                false
            ),
        };
        var way = PackSpawn.LeastPushWay(Vector3.Zero, Min, Max, body, 1, Vector3.UnitX);
        TestUtil.Near(Vector3.UnitZ, way, 1e-3f);
    }

    [Fact]
    public void AClearSpawnKeepsTheAwayWay()
    {
        var body = new[]
        {
            new BodyShape(new Vector3(-2f, 0.5f, 0f), new Vector3(-2f, 1f, 0f), 0.05f, false),
        };
        var away = Vector3.Normalize(new Vector3(1f, 0f, 1f));
        TestUtil.Near(away, PackSpawn.LeastPushWay(Vector3.Zero, Min, Max, body, 1, away));
    }
}
