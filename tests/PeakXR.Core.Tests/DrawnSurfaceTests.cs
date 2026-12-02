using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PeakXR.Core.Tests;

/// <summary>The drawn-surface table (#261): its reader, the renderer rule, the exact broad phase and the far end.</summary>
public class DrawnSurfaceTests(ITestOutputHelper output)
{
    // ---------- synthetic table ----------

    /// <summary>A one-item table: a meshless text part, a stick of three spheres on part 1 and an unfitted lid on
    /// part 2, far-end only when asked, with the given corruptions.</summary>
    static byte[] Table(
        string magic = "PXDS",
        ushort version = 2,
        byte stickRenderer = 1,
        byte lidRenderer = 2,
        bool farEndOnly = false
    )
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes(magic));
        w.Write(version);
        w.Write((ushort)1);
        Str(w, "Stick");
        w.Write((byte)(farEndOnly ? 1 : 0));
        w.Write((byte)1);
        Floats(w, 0.01f, 0.02f, 0.03f, 0f, 0f, 0f, 1f);
        w.Write((byte)3);
        Path(w, "Text", 0);
        w.Write((byte)0);
        Path(w, "Mesh", 1);
        w.Write((byte)1);
        Floats(w, 0f, 0.5f, 0f, 0.05f, 0.55f, 0.05f);
        w.Write(120u);
        Path(w, "Lid", 2, 0);
        w.Write((byte)1);
        Floats(w, 0f, 1f, 0f, 0.05f, 0.01f, 0.05f);
        w.Write(24u);
        w.Write((byte)2);
        w.Write(stickRenderer);
        Path(w, "Mesh", 1);
        const float unit = 1f / 32767f;
        w.Write(unit);
        w.Write((ushort)3);
        foreach (var v in new[] { 0f, 0f, 0f, 0.05f, 0f, 0.5f, 0f, 0.05f, 0f, 1f, 0f, 0.05f })
            w.Write((short)MathF.Round(v / unit));
        w.Write(lidRenderer);
        Path(w, "Lid", 2, 0);
        w.Write(1f);
        w.Write((ushort)0);
        w.Flush();
        return ms.ToArray();
    }

    static void Str(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write((byte)b.Length);
        w.Write(b);
    }

    static void Path(BinaryWriter w, string leaf, params byte[] children)
    {
        w.Write((byte)children.Length);
        w.Write(children);
        Str(w, leaf);
    }

    static void Floats(BinaryWriter w, params float[] values)
    {
        foreach (var v in values)
            w.Write(v);
    }

    static Dictionary<string, SurfaceEntry> Parse(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return DrawnSurface.Parse(ms);
    }

    [Fact]
    public void Parse_RoundTripsEveryKindOfPart()
    {
        var e = Assert.Single(Parse(Table())).Value;
        Assert.Equal("Stick", e.Name);
        Assert.False(e.FarEndOnly);
        Assert.True(e.HasHandR);
        Assert.Equal(new Vector3(0.01f, 0.02f, 0.03f), e.HandRPosition);
        Assert.Equal(Quaternion.Identity, e.HandRRotation);

        Assert.Equal(3, e.Renderers.Length);
        var text = e.Renderers[0];
        Assert.False(text.HasMesh);
        Assert.Equal("Text", text.Path.Leaf);
        Assert.Equal(new byte[] { 0 }, text.Path.Children);
        var lid = e.Renderers[2];
        Assert.True(lid.HasMesh);
        Assert.Equal(24, lid.VertexCount);
        Assert.Equal(new Vector3(0f, 1f, 0f), lid.BoundsCentre);
        Assert.Equal(new Vector3(0.05f, 0.01f, 0.05f), lid.BoundsExtents);
        Assert.Equal(new byte[] { 2, 0 }, lid.Path.Children);

        Assert.Equal(2, e.Groups.Length);
        var stick = e.Groups[0];
        Assert.True(stick.Fitted);
        Assert.Equal(1, stick.RendererIndex);
        Assert.Equal("Mesh", stick.Frame.Leaf);
        Assert.Equal(3, stick.Spheres.Length);
        var top = stick.Spheres[2];
        Assert.Equal(1f, top.Y, 1e-4f);
        Assert.Equal(0.05f, top.W, 1e-4f);
        var unfitted = e.Groups[1];
        Assert.False(unfitted.Fitted);
        Assert.Empty(unfitted.Spheres);
        Assert.Equal(2, unfitted.RendererIndex);
        Assert.Equal(3, e.SphereCount);
    }

    [Fact]
    public void Parse_ReadsAFarEndOnlyEntryWithItsSpheres()
    {
        var e = Assert.Single(Parse(Table(farEndOnly: true))).Value;
        Assert.True(e.FarEndOnly);
        Assert.Equal(2, e.Groups.Length);
        Assert.Equal(3, e.SphereCount);
    }

    [Theory]
    [InlineData((ushort)1)]
    [InlineData((ushort)3)]
    public void Parse_RejectsOtherVersions(ushort version) =>
        Assert.Throws<InvalidDataException>(() => Parse(Table(version: version)));

    [Fact]
    public void Parse_RejectsBadMagic() =>
        Assert.Throws<InvalidDataException>(() => Parse(Table(magic: "PXDT")));

    [Fact]
    public void Parse_RejectsEveryTruncationAndTrailingBytes()
    {
        var good = Table();
        for (var n = 0; n < good.Length; n++)
        {
            var cut = good.AsSpan(0, n).ToArray();
            Assert.Throws<InvalidDataException>(() => Parse(cut));
        }
        var longer = new byte[good.Length + 1];
        good.CopyTo(longer, 0);
        Assert.Throws<InvalidDataException>(() => Parse(longer));
    }

    [Fact]
    public void Parse_RejectsARendererIndexOutOfRange() =>
        Assert.Throws<InvalidDataException>(() => Parse(Table(lidRenderer: 3)));

    [Fact]
    public void Parse_RejectsSpheresOnAMeshlessRenderer() =>
        Assert.Throws<InvalidDataException>(() => Parse(Table(stickRenderer: 0)));

    // ---------- the renderer rule ----------

    [Theory]
    [InlineData("Hand_R", "Hand", false)]
    [InlineData("Hand_L", "Hand_L", false)]
    [InlineData("Mesh_Worn", "Mesh_Worn", true)]
    [InlineData(null, "C_Knight B", true)]
    [InlineData("Book", "PeakXR.BinocularLens.Quad", false)]
    [InlineData("Book", "PeakXR_ThrowAimCue", false)]
    [InlineData("Book", "Hand", true)]
    public void Counted_SkipsPreviewHandsAndPeakXRParts(
        string topChild,
        string name,
        bool counted
    ) => Assert.Equal(counted, DrawnSurface.Counted(topChild, name));

    // ---------- the embedded table ----------

    [Fact]
    public void EmbeddedTable_LoadsUnderAMegabyte()
    {
        DrawnSurface.Load();
        Assert.Null(DrawnSurface.LoadError);
        Assert.NotEmpty(DrawnSurface.Entries);
        using var s = typeof(DrawnSurface).Assembly.GetManifestResourceStream(
            DrawnSurface.ResourceName
        );
        Assert.NotNull(s);
        Assert.InRange(s.Length, 1, 1024 * 1024 - 1);
    }

    [Fact]
    public void TryGet_FindsInstanceNames()
    {
        Assert.True(DrawnSurface.TryGet("C_Knight B(Clone)", out var clone));
        Assert.True(DrawnSurface.TryGet("C_Knight B", out var prefab));
        Assert.Same(prefab, clone);
        Assert.Equal("C_Knight B", clone.Name);
        Assert.False(DrawnSurface.TryGet(null, out var none));
        Assert.Null(none);
        Assert.False(DrawnSurface.TryGet("No Such Item", out _));
    }

    // vr.504 judges the knights in full only because they read the table (KnownLeft removed, #254): a table without
    // their spheres brings back the collider's 0.06 m left forearm. The BalloonBunch's move keeps clear of the
    // forearm limit with no allowance only on the table (item-left-holds.md). The box chess pieces read their figure,
    // not the box narrower than it, only with a full entry (#254: on the colliders the shift pulled the left fist into
    // the figure).
    [Theory]
    [InlineData("C_Knight B")]
    [InlineData("C_Knight W")]
    [InlineData("C_Knight Variant")]
    [InlineData("BalloonBunch")]
    [InlineData("C_Bishop_m")]
    [InlineData("C_Bishop_m Variant")]
    [InlineData("C_Pawn_f")]
    [InlineData("C_Pawn_f Variant")]
    [InlineData("C_Queen")]
    public void EmbeddedTable_HasSpheresForEveryItemARemovalReliesOn(string name)
    {
        Assert.True(DrawnSurface.TryGet(name, out var entry), name);
        Assert.True(entry.SphereCount > 0, $"{name}: fingerprint only");
        Assert.False(entry.FarEndOnly, $"{name}: far end only");
    }

    // surfaces.py's FAR_END_ONLY: the long items with no full entry whose left hold reads the far end on their spheres
    // (#263), five ItemMirror items and the two parasols. Any other far-end-only entry would move a far end nothing
    // measured.
    [Fact]
    public void EmbeddedTable_FarEndOnlyNamesAreTheListed()
    {
        var listed = new SortedSet<string>(StringComparer.Ordinal)
        {
            "C_Knight",
            "FireWood",
            "Flag_Plantable_Checkpoint",
            "Parasol",
            "Parasol_Roots Variant",
            "Pepper Berry",
            "RitualDagger",
        };
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in DrawnSurface.Entries)
        {
            if (!e.FarEndOnly)
                continue;
            found.Add(e.Name);
            Assert.True(e.SphereCount > 0, $"{e.Name}: far end only with no spheres");
        }
        Assert.Equal(listed, found);
    }

    [Fact]
    public void EmbeddedTable_HoldsNoPreviewHandOrPeakXRPart()
    {
        foreach (var e in DrawnSurface.Entries)
        {
            foreach (var r in e.Renderers)
                AssertDrawn(e, r.Path);
            foreach (var g in e.Groups)
                AssertDrawn(e, g.Frame);
            if (e.Groups.Length > 0)
                Assert.True(
                    Array.Exists(e.Groups, g => g.Fitted),
                    $"{e.Name}: only unfitted groups"
                );
        }
    }

    /// <summary>A path stores child indices below the root, so only a depth-1 preview hand shows by name here; deeper
    /// ones are left to <c>surfaces.py --check</c> and the runtime renderer count.</summary>
    static void AssertDrawn(SurfaceEntry e, SurfacePath p)
    {
        Assert.False(
            p.Children.Length == 1 && p.Leaf is "Hand_R" or "Hand_L",
            $"{e.Name}: preview hand {p.Leaf}"
        );
        Assert.False(
            p.Leaf.StartsWith("PeakXR", StringComparison.Ordinal),
            $"{e.Name}: PeakXR part {p.Leaf}"
        );
    }

    [Fact]
    public void EmbeddedTable_StaysWithinTheLimits()
    {
        Assert.Equal(
            DrawnSurface.MaxGroups + DrawnSurface.MaxSpheres / DrawnSurface.ClusterSize,
            DrawnSurface.MaxClusters
        );
        foreach (var e in DrawnSurface.Entries)
        {
            var spheres = 0;
            var clusters = 0;
            foreach (var g in e.Groups)
            {
                spheres += g.Spheres.Length;
                clusters +=
                    (g.Spheres.Length + DrawnSurface.ClusterSize - 1) / DrawnSurface.ClusterSize;
                Assert.InRange(g.RendererIndex, 0, e.Renderers.Length - 1);
                foreach (var s in g.Spheres)
                    Assert.True(s.W > 0f, $"{e.Name}: sphere radius {s.W}");
            }
            Assert.Equal(spheres, e.SphereCount);
            Assert.InRange(spheres, 0, DrawnSurface.MaxSpheres);
            Assert.InRange(e.Groups.Length, 0, DrawnSurface.MaxGroups);
            Assert.InRange(clusters, 0, DrawnSurface.MaxClusters);
        }
    }

    [Fact]
    public void EmptyEntriesAndUnfittedGroups_ReadNoSurface()
    {
        var empty = 0;
        foreach (var e in DrawnSurface.Entries)
        {
            foreach (var g in e.Groups)
            {
                if (g.Fitted)
                    continue;
                var c = new Clusters(g.Spheres, Matrix4x4.Identity);
                Assert.Equal(0, c.Count);
                empty++;
            }
        }
        var none = new Clusters([], Matrix4x4.Identity);
        var gap = none.Gap(new Vector3(1f, 2f, 3f), out var closest, out _);
        Assert.Equal(float.PositiveInfinity, gap);
        Assert.Equal(new Vector3(1f, 2f, 3f), closest);
        output.WriteLine($"{empty} unfitted groups in the table");
    }

    // ---------- gap and bounds ----------

    /// <summary>One group's spheres placed by a frame-to-item matrix, with its cluster bounds: what
    /// <c>ItemSurface</c>'s rebuild does, here in the test.</summary>
    sealed class Clusters
    {
        public readonly Vector3[] C;
        public readonly float[] R;
        public readonly Vector3[] Centres = new Vector3[DrawnSurface.MaxClusters];
        public readonly float[] Radii = new float[DrawnSurface.MaxClusters];
        public readonly int[] Starts = new int[DrawnSurface.MaxClusters + 1];
        public readonly int Count;
        public Vector3 Min = new(float.MaxValue);
        public Vector3 Max = new(float.MinValue);

        public Clusters(Vector4[] spheres, Matrix4x4 m, int size = DrawnSurface.ClusterSize)
        {
            var scale = MathF.Max(
                new Vector3(m.M11, m.M12, m.M13).Length(),
                MathF.Max(
                    new Vector3(m.M21, m.M22, m.M23).Length(),
                    new Vector3(m.M31, m.M32, m.M33).Length()
                )
            );
            C = new Vector3[spheres.Length];
            R = new float[spheres.Length];
            for (var i = 0; i < spheres.Length; i++)
            {
                C[i] = Vector3.Transform(new Vector3(spheres[i].X, spheres[i].Y, spheres[i].Z), m);
                R[i] = spheres[i].W * scale;
                Min = Vector3.Min(Min, C[i] - new Vector3(R[i]));
                Max = Vector3.Max(Max, C[i] + new Vector3(R[i]));
            }
            for (var start = 0; start < spheres.Length; start += size)
            {
                Starts[Count] = start;
                DrawnSurface.Bound(
                    C,
                    R,
                    start,
                    Math.Min(size, spheres.Length - start),
                    out Centres[Count],
                    out Radii[Count]
                );
                Count++;
            }
            Starts[Count] = spheres.Length;
        }

        public float Gap(Vector3 p, out Vector3 closest, out int evaluations) =>
            DrawnSurface.Gap(C, R, Centres, Radii, Starts, Count, p, out closest, out evaluations);

        public float Brute(Vector3 p)
        {
            var best = float.PositiveInfinity;
            for (var i = 0; i < C.Length; i++)
                best = MathF.Min(best, Vector3.Distance(p, C[i]) - R[i]);
            return MathF.Max(0f, best);
        }

        public float Side => MathF.Max(Max.X - Min.X, MathF.Max(Max.Y - Min.Y, Max.Z - Min.Z));
    }

    static Vector4[] Spheres(params Vector4[] s) => s;

    [Fact]
    public void Gap_ReadsTheNearestSphereAndClampsInside()
    {
        var c = new Clusters(
            Spheres(new(0f, 0f, 0f, 1f), new(10f, 0f, 0f, 1f)),
            Matrix4x4.Identity,
            size: 1
        );
        Assert.Equal(2, c.Count);

        var gap = c.Gap(new Vector3(3f, 0f, 0f), out var closest, out _);
        Assert.Equal(2f, gap, 1e-5f);
        Assert.Equal(1f, closest.X, 1e-5f);

        gap = c.Gap(new Vector3(8f, 0f, 0f), out closest, out _);
        Assert.Equal(1f, gap, 1e-5f);
        Assert.Equal(9f, closest.X, 1e-5f);

        var inside = new Vector3(0.5f, 0.2f, 0f);
        gap = c.Gap(inside, out closest, out _);
        Assert.Equal(0f, gap);
        Assert.Equal(inside, closest);

        // The public overload agrees.
        Assert.Equal(
            2f,
            DrawnSurface.Gap(
                c.C,
                c.R,
                c.Centres,
                c.Radii,
                c.Starts,
                c.Count,
                new(3f, 0f, 0f),
                out _
            ),
            1e-5f
        );
    }

    [Fact]
    public void Gap_StopsAtTheFirstSphereThatHoldsThePoint()
    {
        var s = new Vector4[64];
        for (var i = 0; i < s.Length; i++)
            s[i] = new Vector4(i * 0.1f, 0f, 0f, 0.2f);
        var c = new Clusters(s, Matrix4x4.Identity);
        Assert.Equal(s.Length / DrawnSurface.ClusterSize, c.Count);
        var gap = c.Gap(new Vector3(0f, 0f, 0f), out _, out var evaluations);
        Assert.Equal(0f, gap);
        Assert.Equal(1, evaluations);
    }

    [Fact]
    public void Bound_HoldsEverySphereOfItsRun()
    {
        var rng = new Random(261);
        var s = new Vector4[40];
        for (var i = 0; i < s.Length; i++)
            s[i] = new Vector4(
                Next(rng),
                Next(rng),
                Next(rng),
                0.002f + 0.05f * (float)rng.NextDouble()
            );
        var c = new Clusters(s, Matrix4x4.Identity);
        for (var k = 0; k < c.Count; k++)
        {
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            for (var i = c.Starts[k]; i < c.Starts[k + 1]; i++)
            {
                lo = Vector3.Min(lo, c.C[i]);
                hi = Vector3.Max(hi, c.C[i]);
                Assert.True(Vector3.Distance(c.C[i], c.Centres[k]) + c.R[i] <= c.Radii[k] + 1e-6f);
            }
            var mid = (lo + hi) * 0.5f;
            Assert.Equal(mid.X, c.Centres[k].X, 1e-6f);
            Assert.Equal(mid.Y, c.Centres[k].Y, 1e-6f);
            Assert.Equal(mid.Z, c.Centres[k].Z, 1e-6f);
        }
    }

    static float Next(Random rng) => (float)(rng.NextDouble() * 2.0 - 1.0) * 0.3f;

    /// <summary>The frame-to-item matrices the broad phase must stay exact under: the identity, a uniform scale with a
    /// turn, and a shear (a parent scaled (2, 1, 1) over a child turned 45 degrees about z).</summary>
    public static TheoryData<string> Frames => ["identity", "uniform", "shear"];

    static Matrix4x4 Frame(string name) =>
        name switch
        {
            "uniform" => Matrix4x4.CreateFromYawPitchRoll(0.4f, 0.7f, -0.3f)
                * Matrix4x4.CreateScale(1.7f)
                * Matrix4x4.CreateTranslation(0.1f, -0.2f, 0.3f),
            "shear" => Matrix4x4.CreateRotationZ(MathF.PI / 4f) * Matrix4x4.CreateScale(2f, 1f, 1f),
            _ => Matrix4x4.Identity,
        };

    [Theory]
    [MemberData(nameof(Frames))]
    public void BroadPhase_EqualsBruteForceOnEveryEmbeddedGroup(string frame)
    {
        var m = Frame(frame);
        var rng = new Random(261);
        var groups = 0;
        foreach (var e in DrawnSurface.Entries)
        {
            foreach (var g in e.Groups)
            {
                if (!g.Fitted)
                    continue;
                groups++;
                var c = new Clusters(g.Spheres, m);
                var side = c.Side;
                var lo = c.Min - new Vector3(0.25f * side);
                var span = c.Max - c.Min + new Vector3(0.5f * side);
                for (var n = 0; n < 200; n++)
                {
                    var p =
                        lo
                        + span
                            * new Vector3(
                                (float)rng.NextDouble(),
                                (float)rng.NextDouble(),
                                (float)rng.NextDouble()
                            );
                    var gap = c.Gap(p, out var closest, out _);
                    var brute = c.Brute(p);
                    Assert.True(
                        MathF.Abs(gap - brute) <= 1e-5f * side,
                        $"{e.Name} {g.Frame.Leaf}: {gap} vs {brute}"
                    );
                    Assert.True(
                        MathF.Abs(Vector3.Distance(p, closest) - gap) <= 1e-5f * side,
                        $"{e.Name} {g.Frame.Leaf}: closest point {Vector3.Distance(p, closest)} off, gap {gap}"
                    );
                }
            }
        }
        Assert.True(groups > 0, "no fitted group in the table");
    }

    /// <summary>The 5 ms fit budget's offline stand-in: a query just outside a large group scans at most a third of
    /// its spheres (sphere evaluations, as the plan's proxy counts them). On a failure, halve <c>ClusterSize</c> or
    /// add a second level; never fit fewer spheres.</summary>
    [Fact]
    public void BroadPhase_ScansAThirdOfALargeGroupFromOutside()
    {
        var rng = new Random(261);
        var groups = 0;
        foreach (var e in DrawnSurface.Entries)
        {
            foreach (var g in e.Groups)
            {
                if (g.Spheres.Length <= 256)
                    continue;
                groups++;
                var c = new Clusters(g.Spheres, Matrix4x4.Identity);
                var side = c.Side;
                long outsideEvaluations = 0;
                long insideEvaluations = 0;
                var outside = 0;
                var inside = 0;
                for (var drawn = 0; drawn < 2000 && outside < 200; drawn++)
                {
                    var i = rng.Next(c.C.Length);
                    var d = Vector3.Normalize(
                        new Vector3(Next(rng), Next(rng), Next(rng)) + new Vector3(1e-6f)
                    );
                    var p = c.C[i] + d * (c.R[i] + (float)rng.NextDouble() * 0.25f * side);
                    c.Gap(p, out _, out var evaluations);
                    if (c.Brute(p) > 0f)
                    {
                        outside++;
                        outsideEvaluations += evaluations;
                    }
                    else
                    {
                        inside++;
                        insideEvaluations += evaluations;
                    }
                }
                Assert.True(
                    outside >= 100,
                    $"{e.Name} {g.Frame.Leaf}: only {outside} outside points, unmeasurable"
                );
                var mean = (double)outsideEvaluations / outside;
                output.WriteLine(
                    $"{e.Name} {g.Frame.Leaf}: {c.C.Length} spheres, outside mean {mean:F1}, inside mean {(inside > 0 ? (double)insideEvaluations / inside : 0):F1}"
                );
                Assert.True(
                    mean <= c.C.Length / 3.0,
                    $"{e.Name} {g.Frame.Leaf}: {mean:F1} evaluations of {c.C.Length}"
                );
            }
        }
        output.WriteLine($"{groups} groups over 256 spheres");
    }

    // ---------- far end ----------

    [Fact]
    public void FarEnd_TakesTheSphereReachingFarthestAlongTheLongAxis()
    {
        // A stick tilted up and sideways, its last sphere small: the one before it reaches farther along x.
        var dir = Vector3.Normalize(new Vector3(1f, 0.4f, 0.2f));
        var c = new Vector3[] { Vector3.Zero, dir * 0.5f, dir * 0.95f, dir * 1f };
        var r = new[] { 0.05f, 0.05f, 0.1f, 0.01f };
        var min = new Vector3(-0.1f);
        var max = dir + new Vector3(0.1f);

        var end = DrawnSurface.FarEnd(c, r, c.Length, min, max, Vector3.Zero);
        Assert.Equal(c[2] + new Vector3(0.1f, 0f, 0f), end);

        var back = DrawnSurface.FarEnd(c, r, c.Length, min, max, dir);
        Assert.Equal(c[0] - new Vector3(0.05f, 0f, 0f), back);

        // Only the first count spheres are read.
        Assert.Equal(
            c[1] + new Vector3(0.05f, 0f, 0f),
            DrawnSurface.FarEnd(c, r, 2, min, max, Vector3.Zero)
        );
    }

    [Fact]
    public void FarEnd_ReadsAFarEndOnlyEntrysSpheres()
    {
        // The stick's spheres run up y to 1.0 with radius 0.05; its box is wider than the spheres reach.
        var e = Assert.Single(Parse(Table(farEndOnly: true))).Value;
        var spheres = e.Groups[0].Spheres;
        var c = new Vector3[spheres.Length];
        var r = new float[spheres.Length];
        for (var i = 0; i < spheres.Length; i++)
        {
            c[i] = new Vector3(spheres[i].X, spheres[i].Y, spheres[i].Z);
            r[i] = spheres[i].W;
        }
        var min = new Vector3(-0.1f, -0.1f, -0.1f);
        var max = new Vector3(0.1f, 1.3f, 0.1f);
        var end = DrawnSurface.FarEnd(c, r, c.Length, min, max, Vector3.Zero);
        Assert.Equal(1.05f, end.Y, 1e-3f);
        Assert.NotEqual(HeldItemShape.FarEnd(min, max, Vector3.Zero), end);
    }

    [Fact]
    public void FarEnd_WithNoSpheresIsTheBoxEnd()
    {
        var min = new Vector3(-0.1f, -0.5f, -0.2f);
        var max = new Vector3(0.1f, 0.6f, 0.2f);
        var from = new Vector3(0f, -0.4f, 0f);
        Assert.Equal(
            HeldItemShape.FarEnd(min, max, from),
            DrawnSurface.FarEnd([], [], 0, min, max, from)
        );
    }

    // ---------- fingerprint tolerances ----------

    [Fact]
    public void SameGrip_AllowsAMillimetreAndHalfADegree()
    {
        var pos = new Vector3(0.1f, 0.2f, 0.3f);
        var rot = Quaternion.CreateFromYawPitchRoll(0.3f, 0.1f, -0.2f);
        Assert.True(DrawnSurface.SameGrip(pos, rot, pos, rot));
        Assert.True(DrawnSurface.SameGrip(pos + new Vector3(0.0009f, 0f, 0f), rot, pos, rot));
        Assert.False(DrawnSurface.SameGrip(pos + new Vector3(0f, 0.0011f, 0f), rot, pos, rot));
        Assert.True(DrawnSurface.SameGrip(pos, Quaternion.Negate(rot), pos, rot));
        Assert.True(DrawnSurface.SameGrip(pos, Turn(rot, 0.4f), pos, rot));
        Assert.False(DrawnSurface.SameGrip(pos, Turn(rot, 0.6f), pos, rot));
    }

    static Quaternion Turn(Quaternion q, float degrees) =>
        Quaternion.Normalize(
            q
                * Quaternion.CreateFromAxisAngle(
                    Vector3.Normalize(new Vector3(1f, 2f, 3f)),
                    degrees * MathF.PI / 180f
                )
        );

    [Fact]
    public void SameMesh_AllowsAThousandthOfTheValueOrOfAMetre()
    {
        var table = new SurfaceRenderer(
            new SurfacePath([1], "Mesh"),
            true,
            new Vector3(2f, 0.1f, 0f),
            new Vector3(0.5f),
            300
        );
        var extents = new Vector3(0.5f);
        Assert.True(DrawnSurface.SameMesh(table, 300, new Vector3(2f, 0.1f, 0f), extents));
        Assert.False(DrawnSurface.SameMesh(table, 301, new Vector3(2f, 0.1f, 0f), extents));
        Assert.True(DrawnSurface.SameMesh(table, 300, new Vector3(2.0019f, 0.1f, 0f), extents));
        Assert.False(DrawnSurface.SameMesh(table, 300, new Vector3(2.0021f, 0.1f, 0f), extents));
        Assert.True(DrawnSurface.SameMesh(table, 300, new Vector3(2f, 0.1009f, 0f), extents));
        Assert.False(DrawnSurface.SameMesh(table, 300, new Vector3(2f, 0.1011f, 0f), extents));
        Assert.False(
            DrawnSurface.SameMesh(
                table,
                300,
                new Vector3(2f, 0.1f, 0f),
                new Vector3(0.5f, 0.5f, 0.5011f)
            )
        );
        var meshless = new SurfaceRenderer(
            new SurfacePath([0], "Text"),
            false,
            default,
            default,
            0
        );
        Assert.False(DrawnSurface.SameMesh(meshless, 0, default, default));
    }
}
