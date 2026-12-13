namespace PeakXR.Core.Tests;

public class BodyClearanceTests(ITestOutputHelper output)
{
    const float Margin = 0.02f;

    static BodyShape[] Sphere(float radius, bool clearsLine) =>
        [new BodyShape(Vector3.Zero, Vector3.Zero, radius, clearsLine)];

    [Fact]
    public void SegmentDepth_IsTheDeepestShape()
    {
        BodyShape[] shapes =
        [
            new(new Vector3(0f, -1f, 0f), new Vector3(0f, 1f, 0f), 0.1f, false),
            new(new Vector3(1f, 0f, 0f), new Vector3(1f, 0f, 0f), 0.3f, true),
        ];
        // 5 cm into the capsule, far from the sphere; then 0.2 from the sphere's centre (0.1 deep), far from the
        // capsule.
        TestUtil.Near(
            0.05f,
            BodyClearance.SegmentDepth(
                new Vector3(0.05f, 0f, -1f),
                new Vector3(0.05f, 0f, 1f),
                shapes,
                2
            ),
            1e-5f
        );
        TestUtil.Near(
            0.1f,
            BodyClearance.SegmentDepth(
                new Vector3(0.8f, 0f, -1f),
                new Vector3(0.8f, 0f, 1f),
                shapes,
                2
            ),
            1e-5f
        );
        // Only the shapes under the count are read.
        TestUtil.Near(
            -0.7f,
            BodyClearance.SegmentDepth(
                new Vector3(0.8f, 0f, -1f),
                new Vector3(0.8f, 0f, 1f),
                shapes,
                1
            ),
            1e-5f
        );
    }

    [Fact]
    public void Deflect_TargetInsideASphere_LandsOnItsInflatedSurfaceAtTheSameReach()
    {
        var shoulder = new Vector3(0.3f, 0f, 0f);
        var target = new Vector3(0.05f, -0.02f, 0.01f);
        var result = BodyClearance.Deflect(
            shoulder,
            target,
            0.6f,
            Sphere(0.1f, false),
            1,
            Margin,
            Vector3.UnitX,
            out float moved
        );
        TestUtil.Near(0.1f + Margin, result.Length(), 1e-4f);
        TestUtil.Near(
            Vector3.Distance(shoulder, target),
            Vector3.Distance(shoulder, result),
            1e-4f
        );
        TestUtil.Near(Vector3.Distance(target, result), moved, 1e-6f);
        Assert.True(moved > 0.01f);
    }

    [Fact]
    public void Deflect_TargetOutside_IsUntouched()
    {
        var target = new Vector3(0f, 0.3f, 0f);
        var result = BodyClearance.Deflect(
            new Vector3(0.3f, 0f, 0f),
            target,
            0.6f,
            Sphere(0.1f, true),
            1,
            Margin,
            Vector3.UnitX,
            out float moved
        );
        Assert.Equal(target, result);
        Assert.Equal(0f, moved);
    }

    [Fact]
    public void Deflect_StraightArmThroughAClearsLineSphere_EndsOnTheTangent()
    {
        var shoulder = new Vector3(0.5f, 0f, 0f);
        float d = 0.78f;
        var target = shoulder + d * Vector3.Normalize(new Vector3(-1f, 0.1f, 0f));
        var result = BodyClearance.Deflect(
            shoulder,
            target,
            0.8f,
            Sphere(0.1f, true),
            1,
            Margin,
            Vector3.UnitX,
            out _
        );
        TestUtil.Near(d, Vector3.Distance(shoulder, result), 1e-4f);
        // The line from the shoulder now just touches the inflated sphere.
        var line = Vector3.Normalize(result - shoulder);
        var toCentre = -shoulder;
        float off = (toCentre - line * Vector3.Dot(toCentre, line)).Length();
        TestUtil.Near(0.1f + Margin, off, 1e-4f);
    }

    [Fact]
    public void Deflect_BentArmPastAClearsLineSphere_IsUntouched()
    {
        var shoulder = new Vector3(0.5f, 0f, 0f);
        var target = shoulder + 0.78f * Vector3.Normalize(new Vector3(-1f, 0.1f, 0f));
        var result = BodyClearance.Deflect(
            shoulder,
            target,
            1f,
            Sphere(0.1f, true),
            1,
            Margin,
            Vector3.UnitX,
            out float moved
        );
        Assert.Equal(target, result);
        Assert.Equal(0f, moved);
    }

    [Fact]
    public void Deflect_ShoulderInsideTheShape_PushesTheTargetStraightOut()
    {
        // Turning about a shoulder inside the shape cannot clear it, so the target goes out from the axis instead.
        var target = new Vector3(-0.05f, 0.02f, 0f);
        var result = BodyClearance.Deflect(
            new Vector3(0.05f, 0f, 0f),
            target,
            0.6f,
            Sphere(0.1f, true),
            1,
            Margin,
            Vector3.UnitX,
            out float moved
        );
        TestUtil.Near(Vector3.Normalize(target) * (0.1f + Margin), result, 1e-4f);
        TestUtil.Near(Vector3.Distance(target, result), moved, 1e-6f);
    }

    /// <summary>An upright torso capsule and a head sphere over it (the body the replay assumed before vr.500
    /// measured the scout's, <see cref="Scout"/>): the shapes these tests' coordinates are written against.</summary>
    static readonly BodyShape[] Upright =
    [
        new(new Vector3(0f, -0.95f, -0.20f), new Vector3(0f, -0.50f, -0.20f), 0.17f, false),
        new(new Vector3(0f, -0.05f, -0.20f), new Vector3(0f, -0.05f, -0.20f), 0.20f, true),
    ];

    /// <summary>A shoulder outside that torso but inside its margin.</summary>
    static Vector3 UprightShoulder(bool left) => new(left ? -0.20f : 0.20f, -0.47f, -0.20f);

    const float UprightArm = 0.605f;

    static readonly BodyShape[] Torso = [Upright[0]];

    static float Depth(Vector3 p, BodyShape s) =>
        BodyClearance.CapsuleDepth(p, p, s.A, s.B, s.Radius);

    static Vector3 ScoutDeflect(Vector3 shoulder, Vector3 target) =>
        BodyClearance.Deflect(
            shoulder,
            target,
            UprightArm,
            Torso,
            1,
            ArmSwivel.ClearMargin,
            Vector3.UnitX,
            out _
        );

    [Theory]
    [InlineData(0.20f, -0.47f, -0.20f)]
    [InlineData(0.12f, -0.52f, -0.20f)]
    [InlineData(0.175f, -0.60f, -0.20f)]
    public void Deflect_SweptDownThroughTheChest_StaysOutAndMovesSmoothly(float x, float y, float z)
    {
        // The scout's shoulder (outside the torso, inside its margin), one inside the torso as the real rig's may be,
        // and one on the fade between turning and pushing out. The target runs down the front of the sternum, 12 cm ahead of the axis, in 0.5 mm steps.
        var shoulder = new Vector3(x, y, z);
        var last = ScoutDeflect(shoulder, new Vector3(0f, -0.40f, -0.08f));
        float worst = 0f;
        float deepest = float.MinValue;
        for (int i = 1; i <= 700; i++)
        {
            var next = ScoutDeflect(shoulder, new Vector3(0f, -0.40f - 0.0005f * i, -0.08f));
            worst = MathF.Max(worst, Vector3.Distance(last, next));
            deepest = MathF.Max(deepest, Depth(next, Torso[0]));
            last = next;
        }
        Assert.True(worst <= 0.01f, $"worst step {worst} m");
        Assert.True(deepest <= 0f, $"target left {deepest} m inside the torso");
    }

    [Fact]
    public void Deflect_TargetInFrontOfTheSternum_LeavesTheTorso()
    {
        var shoulder = UprightShoulder(false);
        foreach (
            var target in new[]
            {
                new Vector3(0f, -0.52f, -0.08f),
                new Vector3(-0.07f, -0.65f, -0.21f),
            }
        )
        {
            var result = ScoutDeflect(shoulder, target);
            Assert.True(
                Depth(result, Torso[0]) <= 0f,
                $"{target} -> {result}, {Depth(result, Torso[0])} m deep"
            );
        }
    }

    [Fact]
    public void Deflect_AnyTargetInsideTheTorso_EndsOutsideIt()
    {
        var rng = new Random(199);
        var torso = Torso[0];
        foreach (
            var shoulder in new[]
            {
                UprightShoulder(false),
                UprightShoulder(true),
                new Vector3(0.12f, -0.52f, -0.2f),
                new Vector3(0.175f, -0.6f, -0.2f),
            }
        )
        {
            int tried = 0;
            while (tried < 2000)
            {
                var p = new Vector3(
                    (float)(rng.NextDouble() * 0.4 - 0.2),
                    (float)(rng.NextDouble() * 0.85 - 1.1),
                    (float)(rng.NextDouble() * 0.4 - 0.4)
                );
                if (Depth(p, torso) <= 0f)
                    continue;
                tried++;
                var result = ScoutDeflect(shoulder, p);
                Assert.True(
                    Depth(result, torso) <= 1e-4f,
                    $"shoulder {shoulder}: {p} -> {result}, {Depth(result, torso)} m deep"
                );
            }
        }
    }

    [Theory]
    [InlineData(0.175f)]
    [InlineData(0.185f)]
    [InlineData(0.215f)]
    [InlineData(0.25f)]
    public void Deflect_OneMillimetreApart_StaysWithinACentimetre(float x)
    {
        // Random targets about the torso and head, each against a neighbour 1 mm off; the shoulder-axis plane
        // (|z + 0.2| < 3 cm), where the side flips by design, is left out.
        var shoulder = new Vector3(x, -0.6f, -0.2f);
        var shapes = Upright;
        var rng = new Random(1);
        float worst = 0f;
        string at = "";
        for (int n = 0; n < 20000; n++)
        {
            var p = new Vector3(
                (float)(rng.NextDouble() * 0.5 - 0.25),
                (float)(rng.NextDouble() * 0.9 - 1.1),
                (float)(rng.NextDouble() * 0.5 - 0.45)
            );
            var step =
                0.001f
                * Vector3.Normalize(
                    new Vector3(
                        (float)(rng.NextDouble() - 0.5),
                        (float)(rng.NextDouble() - 0.5),
                        (float)(rng.NextDouble() - 0.5)
                    )
                );
            var p2 = p + step;
            if (MathF.Abs(p.Z + 0.2f) < 0.03f || MathF.Abs(p2.Z + 0.2f) < 0.03f)
                continue;
            float jump = Vector3.Distance(Deflect(p), Deflect(p2));
            if (jump > worst)
            {
                worst = jump;
                at = $"{p} -> {p2}";
            }
        }
        Assert.True(worst <= 0.01f, $"shoulder {shoulder}: worst step {worst} m at {at}");

        Vector3 Deflect(Vector3 target) =>
            BodyClearance.Deflect(
                shoulder,
                target,
                UprightArm,
                shapes,
                shapes.Length,
                ArmSwivel.ClearMargin,
                Vector3.UnitX,
                out _
            );
    }

    [Fact]
    public void Deflect_ShoulderAcrossTheFadeBandEdge_DoesNotSnap()
    {
        // The shoulder walks out of the band where the turn fades in (sDist = Radius + InsideBlend) in 0.1 mm steps;
        // a fixed target the one-sphere turn leaves inside the grown torso must not jump at the band's edge.
        var target = new Vector3(-0.0578f, -0.5206f, -0.23f);
        var shapes = Upright;
        Vector3? last = null;
        float worst = 0f;
        string at = "";
        for (float x = 0.165f; x <= 0.195f; x += 0.0001f)
        {
            var result = BodyClearance.Deflect(
                new Vector3(x, -0.6f, -0.2f),
                target,
                UprightArm,
                shapes,
                shapes.Length,
                ArmSwivel.ClearMargin,
                Vector3.UnitX,
                out _
            );
            if (last is { } prev && Vector3.Distance(prev, result) > worst)
            {
                worst = Vector3.Distance(prev, result);
                at = $"x {x}: {prev} -> {result}";
            }
            last = result;
        }
        // The fade itself moves this target about 2 mm per step across the 1 cm band; the old snap added 8 mm.
        Assert.True(worst <= 0.003f, $"worst step {worst} m at {at}");
    }

    [Fact]
    public void Deflect_SweptAcrossASphere_MovesSmoothly()
    {
        var shoulder = new Vector3(0.4f, 0f, 0f);
        var shapes = Sphere(0.1f, false);
        // Off the shoulder-centre line by 2 cm in z, so the side the target is pushed to is always defined.
        var last = BodyClearance.Deflect(
            shoulder,
            new Vector3(0f, -0.15f, 0.02f),
            0.6f,
            shapes,
            1,
            Margin,
            Vector3.UnitX,
            out _
        );
        float worst = 0f;
        for (int i = 1; i <= 300; i++)
        {
            var next = BodyClearance.Deflect(
                shoulder,
                new Vector3(0f, -0.15f + 0.001f * i, 0.02f),
                0.6f,
                shapes,
                1,
                Margin,
                Vector3.UnitX,
                out _
            );
            worst = MathF.Max(worst, Vector3.Distance(last, next));
            last = next;
        }
        // A 1 mm step of the target; the push swings round the 2 cm offset at most about 6 mm.
        Assert.True(worst < 0.01f, $"worst step {worst} m");
    }

    [Fact]
    public void CapsuleDepth_SegmentThroughTheCapsule_IsTheRadiusAtTheAxis()
    {
        var c0 = new Vector3(0f, 0f, 0f);
        var c1 = new Vector3(0f, 1f, 0f);
        // Crosses the axis: as deep as the radius.
        TestUtil.Near(
            0.2f,
            BodyClearance.CapsuleDepth(
                new Vector3(-1f, 0.5f, 0f),
                new Vector3(1f, 0.5f, 0f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
        // Passes 0.15 m beside it: 0.05 m inside.
        TestUtil.Near(
            0.05f,
            BodyClearance.CapsuleDepth(
                new Vector3(-1f, 0.5f, 0.15f),
                new Vector3(1f, 0.5f, 0.15f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
        // Clear of it: negative, the gap.
        TestUtil.Near(
            -0.3f,
            BodyClearance.CapsuleDepth(
                new Vector3(-1f, 1.5f, 0f),
                new Vector3(1f, 1.5f, 0f),
                c0,
                c1,
                0.2f
            ),
            1e-4f
        );
    }

    [Fact]
    public void CapsuleDepth_ASphereAndParallelSegments()
    {
        var c = new Vector3(0f, 1f, 0f);
        // A zero-length capsule is a sphere; the segment ends 0.1 m from its centre.
        TestUtil.Near(
            0.1f,
            BodyClearance.CapsuleDepth(
                new Vector3(0f, 1f, 1f),
                new Vector3(0f, 1f, 0.1f),
                c,
                c,
                0.2f
            ),
            1e-4f
        );
        // Parallel to the axis, 0.3 m away.
        TestUtil.Near(
            -0.1f,
            BodyClearance.CapsuleDepth(
                new Vector3(0.3f, 0f, 0f),
                new Vector3(0.3f, 2f, 0f),
                Vector3.Zero,
                c,
                0.2f
            ),
            1e-4f
        );
    }

    /// <summary>Deflect turns a target crossing the middle of a shape from one side to the other within a tick (13
    /// cm sweeping a hand from behind the back to the hips, #199): the applied deflection follows it at a bounded
    /// rate and lands on it.</summary>
    [Fact]
    public void Follow_StepsAtMostMaxStepAndArrives()
    {
        var applied = new Vector3(0f, 0f, -0.07f);
        var wanted = new Vector3(0f, 0f, 0.06f);
        float step = BodyClearance.MaxDeflectRate / 50f;
        for (int i = 0; i < 20; i++)
        {
            var next = BodyClearance.Follow(applied, wanted, step);
            Assert.True(Vector3.Distance(applied, next) <= step + 1e-6f);
            applied = next;
        }
        Assert.Equal(wanted, applied);
    }

    /// <summary>The scout's arm (0.375 and 0.215 m) cannot bring its hand nearer the shoulder than 0.16 m, and near
    /// that the wrist bends a half turn whatever the elbow does (#199): a target nearer than the reach a person's
    /// elbow folds to goes straight out from the shoulder onto it; one further out stays.</summary>
    [Fact]
    public void Unfold_KeepsTheTargetWhereAPersonsElbowStillFolds()
    {
        var shoulder = new Vector3(0.26f, -0.45f, -0.37f);
        float min = BodyClearance.MinReach(0.375f, 0.215f);
        Assert.InRange(min, 0.24f, 0.26f);
        var near = shoulder + new Vector3(-0.08f, -0.1f, 0.05f);
        var moved = BodyClearance.Unfold(shoulder, near, 0.375f, 0.215f, Vector3.UnitX);
        Assert.Equal(min, Vector3.Distance(shoulder, moved), 1e-5f);
        Assert.Equal(
            1f,
            Vector3.Dot(Vector3.Normalize(moved - shoulder), Vector3.Normalize(near - shoulder)),
            1e-5f
        );
        var far = shoulder + new Vector3(0f, -0.3f, 0.1f);
        Assert.Equal(far, BodyClearance.Unfold(shoulder, far, 0.375f, 0.215f, Vector3.UnitX));
        // On the shoulder itself there is no line out: the arm's own side.
        var on = BodyClearance.Unfold(shoulder, shoulder, 0.375f, 0.215f, Vector3.UnitX);
        Assert.Equal(shoulder + Vector3.UnitX * min, on);
    }

    /// <summary>The scout's ragdoll arm parts (0.394 and 0.211 m) shut to 0.183 m from the shoulder, where the
    /// settled wrists read 0.183-0.185 m on the rig (#289).</summary>
    [Fact]
    public void ShutReach_IsTheBonesDifference_EitherWayRound()
    {
        TestUtil.Near(0.183f, BodyClearance.ShutReach(0.394f, 0.211f), 1e-3f);
        Assert.Equal(
            BodyClearance.ShutReach(0.394f, 0.211f),
            BodyClearance.ShutReach(0.211f, 0.394f)
        );
    }

    /// <summary>The animated arm's residue on the rig was the shut reach less the target's distance: 0.070 at
    /// 0.113 m and 0.042 at 0.142 m (b44, #289).</summary>
    [Fact]
    public void FoldShortfall_IsHowFarTheTargetLiesInsideTheShutFold()
    {
        TestUtil.Near(0.070f, BodyClearance.FoldShortfall(0.394f, 0.211f, 0.113f), 2e-3f);
        TestUtil.Near(0.041f, BodyClearance.FoldShortfall(0.394f, 0.211f, 0.142f), 2e-3f);
        Assert.Equal(0f, BodyClearance.FoldShortfall(0.394f, 0.211f, 0.25f));
    }

    /// <summary>A missing arm or target (NaN) excuses nothing.</summary>
    [Fact]
    public void FoldShortfall_NaN_IsZero()
    {
        Assert.Equal(0f, BodyClearance.FoldShortfall(0.394f, 0.211f, float.NaN));
        Assert.Equal(0f, BodyClearance.FoldShortfall(float.NaN, float.NaN, 0.1f));
    }

    /// <summary>The fold pushes a hand straight out from the shoulder by its shortfall; nothing outside the fold, on
    /// the shoulder or with NaN.</summary>
    [Fact]
    public void FoldPush_IsTheShortfallAlongTheShoulderToTargetLine()
    {
        var shoulder = new Vector3(1f, 2f, 3f);
        var push = BodyClearance.FoldPush(
            shoulder,
            shoulder + new Vector3(0.113f, 0f, 0f),
            0.394f,
            0.211f
        );
        TestUtil.Near(0.070f, push.X, 2e-3f);
        Assert.Equal(0f, push.Y);
        Assert.Equal(0f, push.Z);
        Assert.Equal(
            Vector3.Zero,
            BodyClearance.FoldPush(shoulder, shoulder + Vector3.UnitY * 0.25f, 0.394f, 0.211f)
        );
        Assert.Equal(Vector3.Zero, BodyClearance.FoldPush(shoulder, shoulder, 0.394f, 0.211f));
        Assert.Equal(
            Vector3.Zero,
            BodyClearance.FoldPush(shoulder, shoulder + Vector3.UnitX * 0.1f, float.NaN, 0.211f)
        );
        Assert.Equal(
            Vector3.Zero,
            BodyClearance.FoldPush(shoulder, new Vector3(float.NaN, 0f, 0f), 0.394f, 0.211f)
        );
    }

    /// <summary>A 0.15 m slide square to the fold's push is not excused by the 0.07 m push beside it (vr.628 judge,
    /// #289): the net is the slide less the push's change since the baseline, as vectors.</summary>
    [Fact]
    public void FoldPush_ExcusesOnlyItsOwnDirection()
    {
        var shoulder = Vector3.Zero;
        var atPush = BodyClearance.FoldPush(shoulder, new Vector3(0.25f, 0f, 0f), 0.394f, 0.211f);
        var now = BodyClearance.FoldPush(shoulder, new Vector3(0.113f, 0f, 0f), 0.394f, 0.211f);
        var slide = now + new Vector3(0f, 0.15f, 0f);
        Assert.Equal(0.15f, (slide - (now - atPush)).Length(), 1e-4f);
    }

    const float Upper = 0.375f;
    const float Fore = 0.215f;

    /// <summary>A target the follow already keeps where the elbow folds is the plain <see cref="BodyClearance.Follow"/>;
    /// so is any target at weight 0.</summary>
    [Fact]
    public void FollowUnfolded_OutsideTheFoldOrAtWeightZero_IsFollow()
    {
        var shoulder = new Vector3(0.26f, -0.45f, -0.37f);
        float step = BodyClearance.MaxDeflectRate / 50f;
        var applied = new Vector3(0.01f, 0f, 0f);
        var wanted = new Vector3(0.05f, 0.02f, 0f);
        var far = shoulder + new Vector3(0f, -0.4f, 0.1f);
        Assert.Equal(
            BodyClearance.Follow(applied, wanted, step),
            BodyClearance.FollowUnfolded(
                applied,
                wanted,
                step,
                shoulder,
                far,
                Upper,
                Fore,
                Vector3.UnitX,
                Vector3.Zero,
                1f
            )
        );
        var near = shoulder + new Vector3(0f, -0.05f, 0.02f);
        Assert.Equal(
            BodyClearance.Follow(applied, wanted, step),
            BodyClearance.FollowUnfolded(
                applied,
                wanted,
                step,
                shoulder,
                near,
                Upper,
                Fore,
                Vector3.UnitX,
                Vector3.Zero,
                0f
            )
        );
    }

    /// <summary>A target the follow would leave nearer the shoulder than the elbow folds lands on that sphere.</summary>
    [Fact]
    public void FollowUnfolded_InsideTheFold_LandsOnMinReach()
    {
        var shoulder = new Vector3(0.26f, -0.45f, -0.37f);
        float min = BodyClearance.MinReach(Upper, Fore);
        var target = shoulder + new Vector3(0.03f, -0.06f, -0.02f);
        var result = BodyClearance.FollowUnfolded(
            Vector3.Zero,
            BodyClearance.Unfold(shoulder, target, Upper, Fore, Vector3.UnitX) - target,
            BodyClearance.MaxDeflectRate / 50f,
            shoulder,
            target,
            Upper,
            Fore,
            Vector3.UnitX,
            Vector3.Zero,
            1f
        );
        Assert.Equal(min, Vector3.Distance(shoulder, target + result), 1e-4f);
    }

    /// <summary>A raw target driven along a line through the shoulder (dead on, and 2 and 5 cm off it) at 0.5-2 m/s,
    /// with the result fed back each 50 Hz tick as the driver does: it never comes nearer than the elbow folds, never
    /// moves more than a follow step past the raw target's own move, and once the raw target stops it reaches the
    /// unfolded target within the time a half turn round the fold sphere takes. A radial floor fed back stuck on the
    /// far side for good (#199).</summary>
    [Fact]
    public void FollowUnfolded_LineThroughTheShoulder_SlidesRoundAndConverges()
    {
        const float dt = 1f / 50f;
        var shoulder = new Vector3(0.26f, -0.45f, -0.37f);
        var along = Vector3.UnitZ;
        var off = Vector3.UnitY;
        var outSide = Vector3.UnitX;
        float min = BodyClearance.MinReach(Upper, Fore);
        float step = BodyClearance.MaxDeflectRate * dt;
        float limit = MathF.PI * min / BodyClearance.MaxDeflectRate + 0.2f;
        float worst = 0f;
        foreach (float offset in new[] { 0f, 0.02f, 0.05f })
        foreach (float speed in new[] { 0.5f, 1.1f, 2f })
        foreach (float stop in new[] { 0.45f, 0.1f })
        {
            string at = $"offset {offset} speed {speed} stop {stop}";
            var applied = Vector3.Zero;
            float x = -0.45f;
            var raw = shoulder + along * x + off * offset;
            var was = raw;
            Vector3 Tick()
            {
                var wanted = BodyClearance.Unfold(shoulder, raw, Upper, Fore, outSide) - raw;
                var next = BodyClearance.FollowUnfolded(
                    applied,
                    wanted,
                    step,
                    shoulder,
                    raw,
                    Upper,
                    Fore,
                    outSide,
                    Vector3.Zero,
                    1f
                );
                Assert.True(
                    Vector3.Distance(shoulder, raw + next) >= min - 1e-4f,
                    $"{at}: {Vector3.Distance(shoulder, raw + next)} from the shoulder"
                );
                float excess =
                    Vector3.Distance(was + applied, raw + next) - Vector3.Distance(was, raw);
                Assert.True(excess <= step + 1e-3f, $"{at}: stepped {excess} past the raw move");
                applied = next;
                was = raw;
                return wanted;
            }
            while (x < stop)
            {
                x = MathF.Min(stop, x + speed * dt);
                raw = shoulder + along * x + off * offset;
                Tick();
            }
            float t = dt;
            while (Vector3.Distance(applied, Tick()) > 1e-3f)
            {
                t += dt;
                Assert.True(t <= limit, $"{at}: not settled after {t} s");
            }
            worst = MathF.Max(worst, t);
            output.WriteLine($"{at}: settled {t:F2} s after the stop");
        }
        output.WriteLine($"slowest {worst:F2} s against {limit:F2}");
    }

    /// <summary>A hand shifted behind the back crosses to its goal on the other side of the shoulder by the arm's own
    /// side, over the shoulder from above and under it from below, though the shorter way leads past the neck and
    /// through the chest (#351); with no shift it takes the shorter way. Both arrive.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void FollowUnfolded_BehindTheBack_CrossesOnTheArmsOwnSide(bool left, bool fromAbove)
    {
        float side = left ? -1f : 1f;
        float min = BodyClearance.MinReach(Upper, Fore);
        var shoulder = new Vector3(side * 0.26f, -0.45f, -0.37f);
        // In front of the shoulder and inboard of it; the goal straight behind, inboard too.
        var start = min * Vector3.Normalize(new(-side * 0.3f, fromAbove ? 0.8f : -0.8f, 0.5f));
        var goal = min * Vector3.Normalize(new(-side * 0.3f, fromAbove ? -0.8f : 0.8f, -0.6f));
        foreach (bool shifted in new[] { true, false })
        {
            var applied = start;
            float widest = float.MinValue;
            for (int i = 0; i < 100; i++)
            {
                var next = BodyClearance.FollowUnfolded(
                    applied,
                    goal,
                    BodyClearance.MaxDeflectRate / 50f,
                    shoulder,
                    shoulder,
                    Upper,
                    Fore,
                    side * Vector3.UnitX,
                    shifted ? -Vector3.UnitZ : Vector3.Zero,
                    1f
                );
                Assert.InRange(
                    Vector3.Distance(next, applied),
                    0f,
                    BodyClearance.MaxDeflectRate / 50f + 1e-3f
                );
                applied = next;
                widest = MathF.Max(widest, side * applied.X);
            }
            Assert.True(Vector3.Distance(applied, goal) < 1e-3f, $"ends {applied}, not {goal}");
            if (shifted)
                Assert.True(widest > 0f, $"stayed inboard, {widest} m at most");
        }
    }

    [Theory]
    [InlineData(0f, 0.01f, 0.01f, ArmSwivel.ClearMargin)] // no arm capsule: the fallback
    [InlineData(0.045f, 0.01f, 0.01f, 0.065f)]
    [InlineData(0.1f, 0.01f, 0.01f, BodyClearance.MaxArmMargin)] // the scout's own arm: capped
    public void ArmMargin_IsTheArmRadiusPlusBothContactOffsets_Capped(
        float radius,
        float armOffset,
        float bodyOffset,
        float expected
    ) => TestUtil.Near(expected, BodyClearance.ArmMargin(radius, armOffset, bodyOffset));

    [Theory]
    [InlineData(0.1f, 0f, ArmSwivel.ClearMargin)] // in front: the bone's centre line, as before #199
    [InlineData(0.1f, 1f, 0.1f)] // behind the back: the arm collider's thickness
    [InlineData(0.1f, 0.5f, 0.07f)]
    [InlineData(0.1f, 2f, 0.1f)]
    [InlineData(ArmSwivel.ClearMargin, 1f, ArmSwivel.ClearMargin)] // no arm capsule
    public void MarginBehind_GrowsToTheArmColliderOnlyBehindTheBack(
        float armMargin,
        float backWeight,
        float expected
    ) => TestUtil.Near(expected, BodyClearance.MarginBehind(armMargin, backWeight));

    [Theory]
    [InlineData(0.082f, 0.046f, 0f, 0.036f)] // cross-chest at 0.065: the margin's own extra is no shortfall
    [InlineData(0.03f, 0.05f, 0f, 0f)] // never negative
    [InlineData(0.069f, 0.028f, 1f, 0f)] // own-back: the back shift's way round the body
    [InlineData(0.06f, 0f, 0.5f, 0.03f)]
    public void GhostDeflection_CountsOnlyWhatTheBaseMarginDeflects(
        float deflection,
        float marginExtra,
        float backWeight,
        float expected
    ) =>
        TestUtil.Near(expected, BodyClearance.GhostDeflection(deflection, marginExtra, backWeight));

    [Fact]
    public void Carried_SamePose_IsTheSameShape()
    {
        var pos = new Vector3(1f, 2f, 3f);
        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f);
        var shape = new BodyShape(
            new Vector3(0.5f, 1f, -2f),
            new Vector3(-1f, 3f, 0.25f),
            0.08f,
            true
        );
        var carried = shape.Carried(pos, rot, pos, rot);
        TestUtil.Near(shape.A, carried.A, 1e-5f);
        TestUtil.Near(shape.B, carried.B, 1e-5f);
        Assert.Equal(shape.Radius, carried.Radius);
        Assert.Equal(shape.ClearsLine, carried.ClearsLine);
    }

    /// <summary>#196 round 3: inside <c>Character.SetRotation</c> the game has turned the rig root about its own far
    /// place, so a capsule read off its bodypart's transform stands metres from the rigidbody PhysX casts against.
    /// The rigidbody is tilted, so a reversed quaternion product does not cancel out.</summary>
    [Fact]
    public void Carried_RigTurnedAboutAFarRoot_ComesBackToTheRigidbody()
    {
        const float Deg = MathF.PI / 180f;
        var root = new Vector3(15.65f, 2.4f, -373.65f);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -163f * Deg);
        var hip = new Vector3(17.948f, 2.401f, -377.128f);
        var hipRot =
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * Deg)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f);
        var a = hip + Vector3.Transform(new Vector3(-0.1f, 0f, 0.15f), hipRot);
        var b = hip + Vector3.Transform(new Vector3(0.1f, 0f, -0.15f), hipRot);
        var turnedPos = root + Vector3.Transform(hip - root, turn);
        var turnedRot = turn * hipRot;
        var turnedA = root + Vector3.Transform(a - root, turn);
        var turnedB = root + Vector3.Transform(b - root, turn);
        output.WriteLine(
            $"turned capsule {Vector3.Distance(turnedA, hip):F2} m from the rigidbody"
        );
        Assert.True(Vector3.Distance(turnedA, hip) > 7f);

        var carried = new BodyShape(turnedA, turnedB, 0.1f, true).Carried(
            turnedPos,
            turnedRot,
            hip,
            hipRot
        );

        TestUtil.Near(a, carried.A, 1e-4f);
        TestUtil.Near(b, carried.B, 1e-4f);
        Assert.Equal(0.1f, carried.Radius);
        Assert.True(carried.ClearsLine);
    }

    [Fact]
    public void Carried_TiltedPoses_KeepsTheAxis()
    {
        var fromPos = new Vector3(0f, 1f, 0f);
        var fromRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f);
        var toPos = new Vector3(5f, 0f, -2f);
        var toRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.8f);
        var half = new Vector3(0f, 0.2f, 0f);
        var shape = new BodyShape(
            fromPos + Vector3.Transform(half, fromRot),
            fromPos - Vector3.Transform(half, fromRot),
            0.05f,
            false
        );

        var carried = shape.Carried(fromPos, fromRot, toPos, toRot);

        TestUtil.Near(toPos + Vector3.Transform(half, toRot), carried.A, 1e-5f);
        TestUtil.Near(toPos - Vector3.Transform(half, toRot), carried.B, 1e-5f);
    }
}
