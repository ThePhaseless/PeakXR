using System.Threading.Tasks;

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

    /// <summary>Ground <c>Depth</c> deep under the box while its root is below <c>Under</c>; none above.</summary>
    private readonly struct Ledge : PackStrap.IGroundProbe
    {
        public Ledge(float under, float depth)
        {
            Under = under;
            DepthThere = depth;
        }

        public float Under { get; }
        public float DepthThere { get; }

        public float Depth(Vector3 pos, Quaternion rot) => pos.Y < Under ? DepthThere : 0f;
    }

    [Theory]
    [InlineData(-0.17f)]
    [InlineData(-0.09f)]
    [InlineData(-0.06f)]
    [InlineData(-0.05f)]
    [InlineData(-0.04f)]
    [InlineData(-0.03f)]
    [InlineData(-0.21f)]
    public async Task ALiftIntoAPartAboveStopsAtTheCapInTheLaterPasses(float armX)
    {
        // Pass 1 pushes the box off an arm behind it (0.33 + armX m), the lift then brings its top into a long part
        // over it, which no push clears: pass 2 marches to the cap from where pass 1 stopped, and pass 3 (the ground
        // still under it) has nothing left. A float budget (pushed + s < cap) never got there for some pass-1 pushes.
        var body = new[]
        {
            new BodyShape(new Vector3(armX, 0.1f, 0f), new Vector3(armX, 0.5f, 0f), 0.05f, false),
            new BodyShape(new Vector3(-1f, 0.8f, 0f), new Vector3(3f, 0.8f, 0f), 0.05f, false),
        };
        foreach (var ground in new[] { new Ledge(0.01f, 0.1f), new Ledge(10f, 0.1f) })
        {
            var g = ground;
            float pushed = -1f;
            var ct = TestContext.Current.CancellationToken;
            var run = Task.Run(
                () =>
                    PackSpawn.Place(
                        ref g,
                        Vector3.Zero,
                        Min,
                        Max,
                        body,
                        2,
                        Vector3.UnitX,
                        out pushed,
                        out _
                    ),
                ct
            );
            // A synchronous spin cannot be cancelled, so the test waits for it with a deadline instead.
            Assert.True(
                await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5), ct)) == run,
                $"arm at {armX}: Place did not return"
            );
            Assert.InRange(pushed, PackSpawn.MaxPush - 1e-4f, PackSpawn.MaxPush + 1e-4f);
        }
    }

    /// <summary>No world in the way.</summary>
    private readonly struct Open : PackSpawn.IWorldProbe
    {
        public bool Blocked(Vector3 from, Vector3 min, Vector3 max) => false;
    }

    /// <summary>Solid rock past z = <c>Face</c>, as thick as you like: a box inside it or a line into it is blocked.</summary>
    private readonly struct WallZ : PackSpawn.IWorldProbe
    {
        public WallZ(float face) => Face = face;

        public float Face { get; }

        public bool Blocked(Vector3 from, Vector3 min, Vector3 max) =>
            max.Z > Face || from.Z > Face;
    }

    /// <summary>Rock everywhere: every placed box is blocked.</summary>
    private readonly struct Rock : PackSpawn.IWorldProbe
    {
        public bool Blocked(Vector3 from, Vector3 min, Vector3 max) => true;
    }

    /// <summary>The <see cref="Slope"/>'s ground as solid world, plus a ridge <c>Ridge</c> m over it along x = 0
    /// (the corners' ground probe cannot see it).</summary>
    private readonly struct SlopeWorld : PackSpawn.IWorldProbe
    {
        public SlopeWorld(Slope ground, float ridge)
        {
            Ground = ground;
            Ridge = ridge;
        }

        public Slope Ground { get; }
        public float Ridge { get; }

        public bool Blocked(Vector3 from, Vector3 min, Vector3 max)
        {
            float top = MathF.Max(Ground.At(min.X), Ground.At(max.X));
            if (min.X <= 0f && max.X >= 0f)
                top = MathF.Max(top, Ground.At(0f) + Ridge);
            return min.Y < top;
        }
    }

    private static Vector3 Spawn<TWorld>(
        TWorld world,
        Slope ground,
        Vector3 root,
        BodyShape[] body,
        Vector3 away,
        out float pushed,
        out float lifted
    )
        where TWorld : struct, PackSpawn.IWorldProbe =>
        PackSpawn.Spawn(
            ref ground,
            ref world,
            root,
            Min,
            Max,
            body,
            body.Length,
            away,
            out pushed,
            out lifted,
            out _,
            out _
        );

    // A forearm along x through the box's back half: along it (the away way, +x) the box must clear its whole
    // length, 0.93 m; +z clears it in 0.105 m, -z in 0.405 m.
    private static readonly BodyShape[] ForearmAlongX =
    {
        new(new Vector3(-0.6f, 0.5f, -0.15f), new Vector3(0.6f, 0.5f, -0.15f), 0.05f, false),
    };

    [Fact]
    public void ThePushTakesTheShortestWayOut()
    {
        var at = Spawn(
            default(Open),
            new Slope(-5f, 0f),
            Vector3.Zero,
            ForearmAlongX,
            Vector3.UnitX,
            out float pushed,
            out _
        );
        Assert.InRange(pushed, 0.105f - 1e-4f, 0.105f + PackSpawn.PushStep + 1e-4f);
        TestUtil.Near(new Vector3(0f, 0f, pushed), at, 1e-3f);
    }

    [Fact]
    public void AClearSpawnKeepsItsPlace()
    {
        var body = new[]
        {
            new BodyShape(new Vector3(-2f, 0.5f, 0f), new Vector3(-2f, 1f, 0f), 0.05f, false),
        };
        var root = new Vector3(0.3f, 0f, 0.2f);
        var at = Spawn(
            default(Rock),
            new Slope(-5f, 0f),
            root,
            body,
            Vector3.Normalize(new Vector3(1f, 0f, 1f)),
            out float pushed,
            out float lifted
        );
        TestUtil.Near(root, at);
        Assert.Equal(0f, pushed);
        Assert.Equal(0f, lifted);
    }

    [Fact]
    public void APushIntoAWallTakesTheNextWayOut()
    {
        // Rock 0.05 m past the box's +z face: the least push (+z, 0.105 m) puts the box into it, so the next least
        // way, -z at 0.405 m, wins.
        var at = Spawn(
            new WallZ(0.225f),
            new Slope(-5f, 0f),
            Vector3.Zero,
            ForearmAlongX,
            Vector3.UnitX,
            out float pushed,
            out _
        );
        Assert.InRange(pushed, 0.405f - 1e-4f, 0.405f + PackSpawn.PushStep + 1e-4f);
        TestUtil.Near(new Vector3(0f, 0f, -pushed), at, 1e-3f);
        Assert.True(Gap(at, ForearmAlongX) >= PackSpawn.Clearance - 1e-4f);
    }

    /// <summary>Rock for z under <c>Face</c>, seen as a mesh collider is: only its surface. A box wholly inside reads
    /// clear; the line from the let-go centre to the box's centre finds it by crossing the face. Records the last
    /// line's start.</summary>
    private struct RockSurfaceZ : PackSpawn.IWorldProbe
    {
        public RockSurfaceZ(float face)
        {
            Face = face;
            From = new Vector3(float.NaN);
        }

        public float Face { get; }
        public Vector3 From { get; private set; }

        public bool Blocked(Vector3 from, Vector3 min, Vector3 max)
        {
            From = from;
            float centre = (min.Z + max.Z) * 0.5f;
            return (min.Z < Face && max.Z > Face) || ((from.Z - Face) * (centre - Face) < 0f);
        }
    }

    [Fact]
    public void ABoxPushedWhollyInsideARockIsBlockedByItsLine()
    {
        // A thick upper arm in the box's front half: -z clears it in 0.205 m, +z in 0.605 m. The rock's face is
        // 0.01 m behind the let-go centre, so the -z push puts the checked box wholly inside it, where its surface
        // test sees nothing; the line from where it was let go crosses the face, and +z wins.
        var body = new[]
        {
            new BodyShape(new Vector3(-1f, 0.4f, 0.2f), new Vector3(1f, 0.4f, 0.2f), 0.2f, false),
        };
        var surface = new RockSurfaceZ(-0.01f);
        Assert.False(
            surface.Blocked(
                new Vector3(0f, 0.35f, -0.205f),
                new Vector3(-0.2f, 0.25f, -0.33f),
                new Vector3(0.2f, 0.65f, -0.08f)
            )
        );
        var world = new RockSurfaceZ(-0.01f);
        var ground = new Slope(-5f, 0f);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            Min,
            Max,
            body,
            1,
            -Vector3.UnitZ,
            out float pushed,
            out _,
            out _,
            out int refused
        );
        Assert.InRange(pushed, 0.605f - 1e-4f, 0.605f + PackSpawn.PushStep + 1e-4f);
        TestUtil.Near(new Vector3(0f, 0f, pushed), at, 1e-3f);
        Assert.True(refused > 0);
        TestUtil.Near((Min + Max) * 0.5f, world.From);
    }

    /// <summary>Solid rock past z = <c>Face</c> read as Unity's queries do: a line from the let-go centre to the box's
    /// centre, and a box test that sees nothing for a box with no positive extent.</summary>
    private readonly struct BoxWallZ : PackSpawn.IWorldProbe
    {
        public BoxWallZ(float face) => Face = face;

        public float Face { get; }

        public bool Blocked(Vector3 from, Vector3 min, Vector3 max)
        {
            bool box = max.X > min.X && max.Y > min.Y && max.Z > min.Z;
            return from.Z > Face || ((min.Z + max.Z) * 0.5f) > Face || (box && max.Z > Face);
        }
    }

    // The Fannypack's active collider box (docs/research/item-grab-shapes.csv): 0.294 m tall, under WorldSkin plus
    // WorldFloor.
    private static readonly Vector3 ShortMin = new(-0.368f, 0.042f, -0.452f);
    private static readonly Vector3 ShortMax = new(0.381f, 0.336f, 0.087f);

    [Fact]
    public void AShortPacksWorldBoxKeepsAPositiveHeight()
    {
        var probe = new Recorder();
        var ground = new Slope(-5f, 0f);
        PackSpawn.Spawn(
            ref ground,
            ref probe,
            Vector3.Zero,
            ShortMin,
            ShortMax,
            ShortBody,
            1,
            Vector3.UnitZ,
            out float pushed,
            out _,
            out _,
            out _
        );
        Assert.True(pushed > 0f);
        Assert.True(probe.Height > 0f, $"height {probe.Height}");
        Assert.True(probe.Height <= ShortMax.Y - ShortMin.Y - PackSpawn.WorldSkin);
    }

    [Fact]
    public void AShortPackPushedHalfIntoARockWithItsCentreOutIsBlocked()
    {
        // A forearm along x through the box's back: +z clears it in about 0.13 m, which leaves the box's front 0.08 m
        // into a rock 0.05 m ahead of it while its centre stays out. Only the box test sees that, so +z is refused.
        float face = ShortMax.Z + 0.05f;
        var world = new BoxWallZ(face);
        var ground = new Slope(-5f, 0f);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            ShortMin,
            ShortMax,
            ShortBody,
            1,
            Vector3.UnitZ,
            out float pushed,
            out _,
            out _,
            out int refused
        );
        Assert.True(pushed > 0f);
        Assert.True(refused > 0);
        Assert.True(at.Z + ShortMax.Z - PackSpawn.WorldSkin <= face, $"spawned at {at}");
    }

    // A forearm along x through the short box's back half, too long to clear along x.
    private static readonly BodyShape[] ShortBody =
    {
        new(new Vector3(-1f, 0.19f, -0.4f), new Vector3(1f, 0.19f, -0.4f), 0.05f, false),
    };

    /// <summary>Open world that records the last checked box's height.</summary>
    private struct Recorder : PackSpawn.IWorldProbe
    {
        public float Height { get; private set; }

        public bool Blocked(Vector3 from, Vector3 min, Vector3 max)
        {
            Height = max.Y - min.Y;
            return false;
        }
    }

    [Fact]
    public void AClearSpawnLiftedIntoAPartAboveIsStillPushedOut()
    {
        // Clear where it was let go, but the ground under it lifts the box's top into the carrying forearm over it:
        // the later round pushes it out along the away way.
        var body = new[]
        {
            new BodyShape(new Vector3(-0.3f, 0.8f, 0f), new Vector3(0.3f, 0.8f, 0f), 0.05f, false),
        };
        Assert.True(Gap(Vector3.Zero, body) >= PackSpawn.Clearance);
        var ground = new Ledge(0.01f, 0.1f);
        var world = default(Open);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            Min,
            Max,
            body,
            1,
            Vector3.UnitX,
            out float pushed,
            out float lifted,
            out _,
            out _
        );
        Assert.True(lifted > 0f);
        Assert.True(pushed > 0f, "not pushed");
        Assert.True(Gap(at, body) >= PackSpawn.Clearance - 1e-4f, $"gap {Gap(at, body)}");
    }

    [Fact]
    public void WithEveryWayInTheWorldThePackSpawnsUnpushed()
    {
        var root = new Vector3(0f, 0.01f, 0f);
        var ground = new Slope(0f, 0.3f);
        var world = default(Rock);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            root,
            Min,
            Max,
            ForearmAlongX,
            1,
            Vector3.UnitX,
            out float pushed,
            out float lifted,
            out _,
            out int refused
        );
        Assert.Equal(PackSpawn.Ways, refused);
        Assert.Equal(0f, pushed);
        Assert.True(lifted > 0f);
        TestUtil.Near(root.X, at.X);
        TestUtil.Near(root.Z, at.Z);
    }

    [Fact]
    public void ThePlacedBoxOnASlopeIsNotJudgedInTheGround()
    {
        // The push uphill ends with the box's bottom in the slope, which the lift then clears: the world judges the
        // placed box, not the pushed one, and a ridge under its middle lower than WorldFloor is no wall.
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
        var want = PackSpawn.Place(
            ref ground,
            root,
            Min,
            Max,
            body,
            1,
            Vector3.UnitX,
            out float wantPushed,
            out _
        );
        var world = new SlopeWorld(ground, PackSpawn.WorldFloor - 0.05f);
        var at = Spawn(
            world,
            ground,
            root,
            body,
            Vector3.UnitX,
            out float pushed,
            out float lifted
        );
        Assert.True(pushed > 0f && lifted > 0f);
        TestUtil.Near(want, at);
        Assert.Equal(wantPushed, pushed);
    }

    [Fact]
    public void ABodyFallenAcrossTheLetGoSpotIsClearedPastTheOldCap()
    {
        // vr.590's pass-out (b66 g45e): the passed-out body lay across where the 1.0 x 1.14 x 0.83 m pack was let go,
        // its head 0.2-0.38 m into the box at the 0.8 m cap in every one of the 16 ways (they needed 0.87-1.24 m), and
        // the pack spawned there, in the head. A thick part across the box: +z and -z clear it at 0.845 m, no other way
        // within 1.2 m.
        var min = new Vector3(-0.5f, 0f, -0.415f);
        var max = new Vector3(0.5f, 1.14f, 0.415f);
        var body = new[]
        {
            new BodyShape(new Vector3(-0.9f, 0.5f, 0f), new Vector3(0.9f, 0.5f, 0f), 0.4f, false),
        };
        var ground = new Slope(-5f, 0f);
        var world = default(Open);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            min,
            max,
            body,
            body.Length,
            Vector3.UnitX,
            out float pushed,
            out _,
            out _,
            out _
        );
        Assert.True(
            PackSpawn.BodyGap(at + min, at + max, body, body.Length) >= PackSpawn.Clearance - 1e-4f,
            $"pushed {pushed}, gap {PackSpawn.BodyGap(at + min, at + max, body, body.Length)}"
        );
        Assert.InRange(pushed, 0.845f - 1e-4f, 0.845f + PackSpawn.PushStep + 1e-4f);
    }

    [Fact]
    public void TheLoggedWorstCaseStaysCheap()
    {
        // The real pack box (1.0 x 1.14 x 0.83 m) held at the chest of a 24-capsule body, its carrying forearm and
        // upper arm through it: the drop log's case (14-24 colliders, pushes of 0.48-0.73 m). The plain march tried
        // every way up to 81 steps over every capsule (16 x 81 x 24 searches); the skip and the bound need few.
        var min = new Vector3(-0.5f, 0f, -0.415f);
        var max = new Vector3(0.5f, 1.14f, 0.415f);
        var body = new BodyShape[24];
        int n = 0;
        // Torso, hips, neck, head.
        body[n++] = new(new Vector3(0f, 1.0f, 0f), new Vector3(0f, 1.4f, 0f), 0.18f, false);
        body[n++] = new(new Vector3(0f, 0.85f, 0f), new Vector3(0f, 1.0f, 0f), 0.16f, false);
        body[n++] = new(new Vector3(0f, 1.45f, 0f), new Vector3(0f, 1.55f, 0f), 0.06f, false);
        body[n++] = new(new Vector3(0f, 1.65f, 0.02f), new Vector3(0f, 1.65f, 0.02f), 0.12f, false);
        // Legs and feet, both sides.
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.1f;
            body[n++] = new(new Vector3(x, 0.5f, 0f), new Vector3(x, 0.85f, 0f), 0.08f, false);
            body[n++] = new(new Vector3(x, 0.1f, 0f), new Vector3(x, 0.5f, 0f), 0.06f, false);
            body[n++] = new(new Vector3(x, 0.03f, 0f), new Vector3(x, 0.03f, 0.15f), 0.04f, false);
        }
        // Arms: the left carrying the pack in front of the chest, the right at the side.
        body[n++] = new(
            new Vector3(-0.2f, 1.35f, 0f),
            new Vector3(-0.25f, 1.1f, 0.25f),
            0.05f,
            false
        );
        body[n++] = new(
            new Vector3(-0.25f, 1.1f, 0.25f),
            new Vector3(0f, 1.05f, 0.5f),
            0.045f,
            false
        );
        body[n++] = new(
            new Vector3(0f, 1.05f, 0.5f),
            new Vector3(0.05f, 1.05f, 0.58f),
            0.05f,
            false
        );
        body[n++] = new(new Vector3(0.2f, 1.35f, 0f), new Vector3(0.25f, 1.05f, 0f), 0.05f, false);
        body[n++] = new(
            new Vector3(0.25f, 1.05f, 0f),
            new Vector3(0.27f, 0.8f, 0.02f),
            0.045f,
            false
        );
        body[n++] = new(
            new Vector3(0.27f, 0.8f, 0.02f),
            new Vector3(0.27f, 0.72f, 0.03f),
            0.05f,
            false
        );
        // Shoulders, spine pieces and the rest of a ragdoll's small parts.
        for (; n < body.Length; n++)
        {
            float t = n - 16;
            body[n] = new(
                new Vector3(-0.15f + (t * 0.04f), 1.2f + (t * 0.02f), -0.05f),
                new Vector3(-0.1f + (t * 0.04f), 1.25f + (t * 0.02f), -0.05f),
                0.06f,
                false
            );
        }
        var ground = new Slope(0f, 0f);
        var world = default(Open);
        // Held at the chest: the box's centre 0.45 m in front, its bottom 0.6 m up.
        var root = new Vector3(0f, 0.6f, 0.45f);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            root,
            min,
            max,
            body,
            body.Length,
            Vector3.UnitZ,
            out float pushed,
            out _,
            out int searches,
            out _
        );
        Assert.True(pushed > 0.3f, $"pushed {pushed}");
        Assert.True(
            PackSpawn.BodyGap(at + min, at + max, body, body.Length) >= PackSpawn.Clearance - 1e-4f
        );
        // 907 when written (0.23 ms on CoreCLR, against 24216 and 7.7 ms for the plain march's least-push search).
        int plain = PackSpawn.Ways * (PackSpawn.MaxSteps + 1) * body.Length;
        Assert.True(
            searches * 20 <= plain,
            $"{searches} capsule searches, the plain march's bound {plain}"
        );
    }

    /// <summary>A plane rising <c>Grade</c> per metre along +z and <c>GradeX</c> along +x through y = 0, probed as the
    /// game's ground probe does (AvatarPoseDriver.StrapDepth): straight down from the box's top to each bottom corner, so
    /// ground over the top or under the corners is not seen. <c>Lo</c>-<c>Hi</c> is the box in item frame.</summary>
    private readonly struct Hill : PackStrap.IGroundProbe
    {
        public Hill(float grade, Vector3 lo, Vector3 hi, float gradeX = 0f)
        {
            Grade = grade;
            GradeX = gradeX;
            Lo = lo;
            Hi = hi;
        }

        public float Grade { get; }
        public float GradeX { get; }
        public Vector3 Lo { get; }
        public Vector3 Hi { get; }

        public float Depth(Vector3 pos, Quaternion rot)
        {
            float top = pos.Y + Hi.Y;
            float bottom = pos.Y + Lo.Y;
            float deepest = 0f;
            foreach (float x in new[] { Lo.X, Hi.X })
            {
                foreach (float z in new[] { Lo.Z, Hi.Z })
                {
                    float g = (Grade * (pos.Z + z)) + (GradeX * (pos.X + x));
                    if (g <= top && g > bottom)
                        deepest = MathF.Max(deepest, g - bottom);
                }
            }
            return deepest;
        }
    }

    private static Vector3 FallenOnHill(float grade, out float pushed, out float lifted)
    {
        // ABodyFallenAcrossTheLetGoSpotIsClearedPastTheOldCap's body and pack: +z and -z clear it at the same 0.845 m.
        var min = new Vector3(-0.5f, 0f, -0.415f);
        var max = new Vector3(0.5f, 1.14f, 0.415f);
        var body = new[]
        {
            new BodyShape(new Vector3(-0.9f, 0.5f, 0f), new Vector3(0.9f, 0.5f, 0f), 0.4f, false),
        };
        var ground = new Hill(grade, min, max);
        var world = default(Open);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            min,
            max,
            body,
            body.Length,
            Vector3.UnitX,
            out pushed,
            out lifted,
            out _,
            out _
        );
        Assert.True(
            PackSpawn.BodyGap(at + min, at + max, body, body.Length) >= PackSpawn.Clearance - 1e-4f
        );
        Assert.InRange(pushed, 0.845f - 1e-4f, 0.845f + PackSpawn.PushStep + 1e-4f);
        return at;
    }

    [Fact]
    public void OfTwoEqualPushesThePackGoesUphillNotWhereTheBodySlides()
    {
        // #399 (vr.590, g45g-590-3): the passed-out body slid 0.8 m downhill into a pack cleared that way. The ground
        // falls toward +z, the first of the two equal ways: the pack goes -z, onto the higher ground.
        var at = FallenOnHill(-0.3f, out _, out float lifted);
        Assert.True(at.Z < 0f, $"spawned at {at}");
        Assert.True(lifted > 0f);
    }

    [Fact]
    public void OfTwoEqualPushesUphillWinsOnTheMirroredSlopeToo()
    {
        var at = FallenOnHill(0.3f, out _, out _);
        Assert.True(at.Z > 0f, $"spawned at {at}");
    }

    [Fact]
    public void OfTwoEqualPushesOnFlatGroundTheFirstWayStillWins()
    {
        var at = FallenOnHill(0f, out _, out float lifted);
        Assert.True(at.Z > 0f, $"spawned at {at}");
        Assert.Equal(0f, lifted);
    }

    [Fact]
    public void AMuchShorterPushDownhillStillWins()
    {
        // ForearmAlongX: +z clears in 0.105 m, -z in 0.405 m. The ground falls toward +z, but 0.3 m is no tie.
        var ground = new Hill(-0.3f, Min, Max);
        var world = default(Open);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            Min,
            Max,
            ForearmAlongX,
            ForearmAlongX.Length,
            Vector3.UnitX,
            out float pushed,
            out _,
            out _,
            out _
        );
        Assert.InRange(pushed, 0.105f - 1e-4f, 0.105f + PackSpawn.PushStep + 1e-4f);
        Assert.True(at.Z > 0f, $"spawned at {at}");
    }

    [Fact]
    public void AWayStillInTheBodyNeverWinsTheSlopeTie()
    {
        // A long body (radius 0.72) with the pack across it: only +z and -z clear, at 117 steps of 120; the other ways
        // stay in it at MaxPush. The ground rises toward -x, so a way still in the body reads higher ground than the
        // clearing ones; it must not win the tie and spawn the pack 0.67 m deep in the body (#257, #399).
        var min = new Vector3(-0.5f, 0f, -0.415f);
        var max = new Vector3(0.5f, 1.14f, 0.415f);
        var body = new[]
        {
            new BodyShape(new Vector3(-5f, 0.5f, 0f), new Vector3(5f, 0.5f, 0f), 0.72f, false),
        };
        var ground = new Hill(0f, min, max, gradeX: -0.3f);
        var world = default(Open);
        var at = PackSpawn.Spawn(
            ref ground,
            ref world,
            Vector3.Zero,
            min,
            max,
            body,
            body.Length,
            Vector3.UnitZ,
            out float pushed,
            out _,
            out _,
            out _
        );
        Assert.True(
            PackSpawn.BodyGap(at + min, at + max, body, body.Length) >= PackSpawn.Clearance - 1e-4f,
            $"spawned at {at}, pushed {pushed}"
        );
        Assert.True(MathF.Abs(at.X) < 1e-4f, $"spawned at {at}");
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(-0.2f)]
    [InlineData(-0.9f)]
    [InlineData(1.0f)]
    public void TheGroundUnderASpotIsReadThroughTheProbe(float groundY)
    {
        // Flat ground at groundY, probed as the game probes: seen only between the box's top and its bottom corners.
        var probe = new Hill(0f, Min, Max);
        var root = new Vector3(0f, -groundY, 0f);
        // The probe's plane is y = 0, so a box at -groundY sees it groundY over its root.
        Assert.InRange(
            PackSpawn.GroundUnder(ref probe, root, Min, Max) - root.Y,
            groundY - 1e-4f,
            groundY + 1e-4f
        );
    }

    [Fact]
    public void NoGroundWithinReachReadsAsNone()
    {
        var probe = new Hill(0f, Min, Max);
        var root = new Vector3(0f, PackSpawn.GroundReach + 0.5f, 0f);
        Assert.Equal(float.NegativeInfinity, PackSpawn.GroundUnder(ref probe, root, Min, Max));
    }

    [Fact]
    public void APassOutSlotSpawnsAheadOfTheHip()
    {
        var hip = new Vector3(0f, 1f, 0f);
        TestUtil.Near(
            new Vector3(0f, 1f, 0.6f),
            PackSpawn.PassOutSlotSpawn(hip, Vector3.UnitZ, heldDrops: false, sent: 0)
        );
    }

    [Fact]
    public void ADownwardHipForwardIsFlippedUp()
    {
        var hip = new Vector3(0f, 1f, 0f);
        TestUtil.Near(
            new Vector3(0f, 1.6f, 0f),
            PackSpawn.PassOutSlotSpawn(hip, -Vector3.UnitY, heldDrops: false, sent: 0)
        );
        TestUtil.Near(
            hip + new Vector3(0f, 0.36f, -0.48f),
            PackSpawn.PassOutSlotSpawn(hip, new Vector3(0f, -0.6f, 0.8f), heldDrops: false, sent: 0)
        );
    }

    [Fact]
    public void EachSentSlotAndTheHeldDropStackHalfAMetreUp()
    {
        var hip = new Vector3(0f, 1f, 0f);
        TestUtil.Near(
            hip + new Vector3(0.6f, 1.5f, 0f),
            PackSpawn.PassOutSlotSpawn(hip, Vector3.UnitX, heldDrops: true, sent: 2)
        );
    }
}
