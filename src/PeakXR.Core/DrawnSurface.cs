using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace PeakXR.Core;

/// <summary>A transform under an item root, as the <c>GetChild</c> chain from the root (empty for the root itself)
/// and the leaf's name, which a runtime check compares so a reordered hierarchy is caught.</summary>
public sealed class SurfacePath
{
    public SurfacePath(byte[] children, string leaf)
    {
        Children = children;
        Leaf = leaf;
    }

    /// <summary>Child indices from the item root down.</summary>
    public byte[] Children { get; }

    /// <summary>The GameObject name at the end of the chain.</summary>
    public string Leaf { get; }
}

/// <summary>One drawn part of an item (<see cref="DrawnSurface.Counted"/>), with what the fingerprint compares: the
/// mesh's vertex count and its mesh-space bounds, which no pose changes. A part with no mesh (a text object) is
/// checked by path and leaf only.</summary>
public sealed class SurfaceRenderer
{
    public SurfaceRenderer(
        SurfacePath path,
        bool hasMesh,
        Vector3 boundsCentre,
        Vector3 boundsExtents,
        int vertexCount
    )
    {
        Path = path;
        HasMesh = hasMesh;
        BoundsCentre = boundsCentre;
        BoundsExtents = boundsExtents;
        VertexCount = vertexCount;
    }

    public SurfacePath Path { get; }

    public bool HasMesh { get; }

    /// <summary><c>sharedMesh.bounds</c> centre, mesh space.</summary>
    public Vector3 BoundsCentre { get; }

    /// <summary><c>sharedMesh.bounds</c> extents, mesh space.</summary>
    public Vector3 BoundsExtents { get; }

    public int VertexCount { get; }
}

/// <summary>Spheres that live in one frame transform and switch with one renderer. A group with no spheres is an
/// unfitted part (hidden at the held pose): when it shows while held, the item reads its colliders that frame.</summary>
public sealed class SurfaceGroup
{
    public SurfaceGroup(int rendererIndex, SurfacePath frame, Vector4[] spheres)
    {
        RendererIndex = rendererIndex;
        Frame = frame;
        Spheres = spheres;
    }

    /// <summary>Index into <see cref="SurfaceEntry.Renderers"/> of the renderer whose enabled state switches it.</summary>
    public int RendererIndex { get; }

    /// <summary>The transform the spheres live in.</summary>
    public SurfacePath Frame { get; }

    /// <summary>Centre (x, y, z) in the frame's local space and radius (w) divided by the frame's largest column
    /// scale at the held pose, in cluster order (runs of <see cref="DrawnSurface.ClusterSize"/>).</summary>
    public Vector4[] Spheres { get; }

    public bool Fitted => Spheres.Length > 0;
}

/// <summary>One item's table entry: its <c>Hand_R</c> pose and drawn parts for the fingerprint, and its sphere
/// groups. An entry with no groups is fingerprint only; a <see cref="FarEndOnly"/> one has groups but serves only the
/// far end.</summary>
public sealed class SurfaceEntry
{
    public SurfaceEntry(
        string name,
        bool hasHandR,
        Vector3 handRPosition,
        Quaternion handRRotation,
        SurfaceRenderer[] renderers,
        SurfaceGroup[] groups,
        bool farEndOnly
    )
    {
        Name = name;
        FarEndOnly = farEndOnly;
        HasHandR = hasHandR;
        HandRPosition = handRPosition;
        HandRRotation = handRRotation;
        Renderers = renderers;
        Groups = groups;
        foreach (var g in groups)
            SphereCount += g.Spheres.Length;
    }

    /// <summary>The prefab name (no <c>(Clone)</c>).</summary>
    public string Name { get; }

    /// <summary>The spheres missed a fit gate, so gaps read the colliders; they still give the far end the left hold
    /// checks (#263: a long item's box face lies off its tip). surfaces.py's FAR_END_ONLY.</summary>
    public bool FarEndOnly { get; }

    public bool HasHandR { get; }

    public Vector3 HandRPosition { get; }

    public Quaternion HandRRotation { get; }

    /// <summary>Every counted renderer, any kind, in hierarchy order.</summary>
    public SurfaceRenderer[] Renderers { get; }

    public SurfaceGroup[] Groups { get; }

    public int SphereCount { get; }
}

/// <summary>
/// The drawn-surface table (#261): spheres that fill each item's drawn mesh at its held pose, fitted offline from the
/// game's meshes (tools/mesh/surfaces.py), so the hold fit, the guards and the walk read what the player sees rather
/// than the physics colliders. This holds the reader, the renderer rule both sides share, the exact broad-phase gap
/// and the fingerprint tolerances; <c>ItemSurface</c> places the spheres on a live item.
/// </summary>
public static class DrawnSurface
{
    /// <summary>Spheres per item at most (user decision, #261); surfaces.py's MAX_SPHERES.</summary>
    public const int MaxSpheres = 512;

    /// <summary>Groups per item at most; surfaces.py's MAX_GROUPS.</summary>
    public const int MaxGroups = 32;

    /// <summary>Spheres per broad-phase cluster. surfaces.py orders each group in runs of 16 and halves every run, so
    /// runs of 8 are compact too; 16 failed the outside-point budget proxy on the basketballs (119 of 292 spheres read
    /// against a third, 97; 8 reads 88.5).</summary>
    public const int ClusterSize = 8;

    /// <summary>Clusters per item at most: each group's last run may be short.</summary>
    public const int MaxClusters = MaxGroups + MaxSpheres / ClusterSize;

    /// <summary>The embedded table's name in both assemblies (PeakXR.Core.csproj, PeakXR.csproj).</summary>
    public const string ResourceName = "PeakXR.Core.drawn-surfaces.bin";

    private static readonly object Gate = new();
    private static volatile Dictionary<string, SurfaceEntry> table;

    /// <summary>Why the embedded table did not load, or null; the table is then empty and every item reads its
    /// colliders.</summary>
    public static string LoadError { get; private set; }

    /// <summary>Every entry (loads the table on first use).</summary>
    public static IReadOnlyCollection<SurfaceEntry> Entries
    {
        get
        {
            Load();
            return table.Values;
        }
    }

    /// <summary>Parses the embedded table once; later calls do nothing.</summary>
    public static void Load()
    {
        if (table != null)
            return;
        lock (Gate)
        {
            if (table != null)
                return;
            Dictionary<string, SurfaceEntry> loaded;
            try
            {
                using var s = typeof(DrawnSurface).Assembly.GetManifestResourceStream(ResourceName);
                loaded = s != null ? Parse(s) : Empty("resource " + ResourceName + " missing");
            }
            catch (InvalidDataException e)
            {
                loaded = Empty(e.Message);
            }
            table = loaded;
        }
    }

    private static Dictionary<string, SurfaceEntry> Empty(string error)
    {
        LoadError = error;
        return new Dictionary<string, SurfaceEntry>(StringComparer.Ordinal);
    }

    /// <summary>The entry of the item named <paramref name="name"/>: an instance name (<c>X(Clone)</c>) finds entry
    /// <c>X</c>. Loads the table on first use.</summary>
    public static bool TryGet(string name, out SurfaceEntry entry)
    {
        entry = null;
        var key = ItemFront.Key(name);
        if (key == null)
            return false;
        Load();
        return table.TryGetValue(key, out entry);
    }

    /// <summary>Whether a MeshRenderer or SkinnedMeshRenderer is a drawn part: not under the preview hands
    /// (<paramref name="topChild"/>, the root's direct child on its path, null on the root, is not <c>Hand_R</c> or
    /// <c>Hand_L</c>) and not one PeakXR adds. tools/mesh/extract.py's <c>counted</c> copies it: change both.</summary>
    public static bool Counted(string topChild, string name) =>
        topChild is not ("Hand_R" or "Hand_L")
        && (name == null || !name.StartsWith("PeakXR", StringComparison.Ordinal));

    /// <summary><c>Hand_R</c> within 1 mm and 0.5 degrees of the table's pose.</summary>
    public static bool SameGrip(
        Vector3 position,
        Quaternion rotation,
        Vector3 tablePosition,
        Quaternion tableRotation
    )
    {
        if (Vector3.Distance(position, tablePosition) > 0.001f)
            return false;
        var dot = MathF.Min(
            1f,
            MathF.Abs(
                Quaternion.Dot(Quaternion.Normalize(rotation), Quaternion.Normalize(tableRotation))
            )
        );
        return 2f * MathF.Acos(dot) <= 0.5f * MathF.PI / 180f;
    }

    /// <summary>A live mesh matches its table part: same vertex count, bounds within a thousandth of each value (of a
    /// metre below 1).</summary>
    public static bool SameMesh(
        SurfaceRenderer table,
        int vertexCount,
        Vector3 boundsCentre,
        Vector3 boundsExtents
    ) =>
        table.HasMesh
        && vertexCount == table.VertexCount
        && Near(boundsCentre, table.BoundsCentre)
        && Near(boundsExtents, table.BoundsExtents);

    private static bool Near(Vector3 live, Vector3 table) =>
        Near(live.X, table.X) && Near(live.Y, table.Y) && Near(live.Z, table.Z);

    private static bool Near(float live, float table) =>
        MathF.Abs(live - table) <= 1e-3f * MathF.Max(1f, MathF.Abs(table));

    /// <summary>The bounding sphere of spheres <paramref name="start"/> .. +<paramref name="count"/>: centred on the
    /// middle of their centres' box, reaching every sphere's far side. <c>|p - centre| - radius</c> is then a lower
    /// bound on every gap in the run, under any frame matrix.</summary>
    public static void Bound(
        Vector3[] centres,
        float[] radii,
        int start,
        int count,
        out Vector3 centre,
        out float radius
    )
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = start; i < start + count; i++)
        {
            lo = Vector3.Min(lo, centres[i]);
            hi = Vector3.Max(hi, centres[i]);
        }
        centre = (lo + hi) * 0.5f;
        radius = 0f;
        for (var i = start; i < start + count; i++)
            radius = MathF.Max(radius, Vector3.Distance(centres[i], centre) + radii[i]);
    }

    /// <summary>The gap from <paramref name="p"/> to the union of the spheres, 0 inside (with <paramref
    /// name="closest"/> = <paramref name="p"/>), +infinity with no clusters. Cluster <c>k</c> holds spheres
    /// <c>clusterStart[k]</c> .. <c>clusterStart[k + 1]</c>; at most <see cref="MaxClusters"/>. Exactly the brute-force
    /// minimum; allocates nothing.</summary>
    public static float Gap(
        Vector3[] centres,
        float[] radii,
        Vector3[] clusterCentres,
        float[] clusterRadii,
        int[] clusterStart,
        int clusterCount,
        Vector3 p,
        out Vector3 closest
    ) =>
        Gap(
            centres,
            radii,
            clusterCentres,
            clusterRadii,
            clusterStart,
            clusterCount,
            p,
            out closest,
            out _
        );

    /// <summary><see cref="Gap(Vector3[], float[], Vector3[], float[], int[], int, Vector3, out Vector3)"/>, counting
    /// the spheres it evaluates (the fit budget's offline stand-in).</summary>
    internal static float Gap(
        Vector3[] centres,
        float[] radii,
        Vector3[] clusterCentres,
        float[] clusterRadii,
        int[] clusterStart,
        int clusterCount,
        Vector3 p,
        out Vector3 closest,
        out int evaluations
    )
    {
        closest = p;
        evaluations = 0;
        if (clusterCount <= 0)
            return float.PositiveInfinity;
        if (clusterCount > MaxClusters)
            throw new ArgumentOutOfRangeException(
                nameof(clusterCount),
                clusterCount,
                "more than MaxClusters"
            );

        // The cluster with the least lower bound first, so the best gap starts tight; then every other cluster whose
        // bound is below it.
        Span<float> lower = stackalloc float[MaxClusters];
        var first = 0;
        for (var k = 0; k < clusterCount; k++)
        {
            lower[k] = Vector3.Distance(p, clusterCentres[k]) - clusterRadii[k];
            if (lower[k] < lower[first])
                first = k;
        }

        var best = float.PositiveInfinity;
        var nearest = -1;
        for (var pass = -1; pass < clusterCount; pass++)
        {
            var k = pass < 0 ? first : pass;
            if (pass == first || lower[k] >= best)
                continue;
            for (var i = clusterStart[k]; i < clusterStart[k + 1]; i++)
            {
                evaluations++;
                var d = Vector3.Distance(p, centres[i]) - radii[i];
                if (d >= best)
                    continue;
                if (d <= 0f)
                    return 0f;
                best = d;
                nearest = i;
            }
        }
        if (nearest < 0)
            return float.PositiveInfinity;
        closest =
            centres[nearest] + (p - centres[nearest]) * (radii[nearest] / (best + radii[nearest]));
        return best;
    }

    /// <summary>The end of the item away from <paramref name="from"/> on the drawn surface: along the box's longest
    /// axis pointed away from <paramref name="from"/> (as <see cref="HeldItemShape.FarEnd"/> picks it), the far point
    /// of the sphere reaching farthest. The box end with no spheres.</summary>
    public static Vector3 FarEnd(
        Vector3[] centres,
        float[] radii,
        int count,
        Vector3 min,
        Vector3 max,
        Vector3 from
    )
    {
        if (count <= 0)
            return HeldItemShape.FarEnd(min, max, from);
        var size = max - min;
        var mid = (min + max) * 0.5f;
        Vector3 axis;
        if (size.X >= size.Y && size.X >= size.Z)
            axis = from.X > mid.X ? -Vector3.UnitX : Vector3.UnitX;
        else if (size.Y >= size.Z)
            axis = from.Y > mid.Y ? -Vector3.UnitY : Vector3.UnitY;
        else
            axis = from.Z > mid.Z ? -Vector3.UnitZ : Vector3.UnitZ;
        var far = 0;
        var reach = float.MinValue;
        for (var i = 0; i < count; i++)
        {
            var r = Vector3.Dot(centres[i], axis) + radii[i];
            if (r > reach)
            {
                reach = r;
                far = i;
            }
        }
        return centres[far] + axis * radii[far];
    }

    /// <summary>Reads a table (format v2, tools/mesh/README.md): throws <see cref="InvalidDataException"/> on a wrong
    /// magic or version, truncation, trailing bytes, a group's renderer index out of range, or spheres on a part with
    /// no mesh.</summary>
    internal static Dictionary<string, SurfaceEntry> Parse(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var r = new Reader(copy.ToArray());
        if (
            r.Take(4) != 0
            || r.Data[0] != 'P'
            || r.Data[1] != 'X'
            || r.Data[2] != 'D'
            || r.Data[3] != 'S'
        )
            throw new InvalidDataException("drawn-surface table: bad magic");
        var version = r.U16();
        if (version != 2)
            throw new InvalidDataException($"drawn-surface table: version {version}, expected 2");
        var count = r.U16();
        var entries = new Dictionary<string, SurfaceEntry>(count, StringComparer.Ordinal);
        for (var n = 0; n < count; n++)
        {
            var name = r.Str();
            var farEndOnly = r.U8() != 0;
            var hasHandR = r.U8() != 0;
            var handPos = r.Vec3();
            var handRot = new Quaternion(r.F32(), r.F32(), r.F32(), r.F32());
            var renderers = new SurfaceRenderer[r.U8()];
            for (var i = 0; i < renderers.Length; i++)
            {
                var path = r.Path();
                var hasMesh = r.U8() != 0;
                renderers[i] = hasMesh
                    ? new SurfaceRenderer(
                        path,
                        true,
                        r.Vec3(),
                        r.Vec3(),
                        (int)Math.Min(r.U32(), int.MaxValue)
                    )
                    : new SurfaceRenderer(path, false, default, default, 0);
            }
            var groups = new SurfaceGroup[r.U8()];
            for (var i = 0; i < groups.Length; i++)
            {
                int index = r.U8();
                var frame = r.Path();
                var unit = r.F32();
                var spheres = new Vector4[r.U16()];
                for (var s = 0; s < spheres.Length; s++)
                    spheres[s] = new Vector4(r.I16(), r.I16(), r.I16(), r.I16()) * unit;
                if (index >= renderers.Length)
                    throw new InvalidDataException(
                        $"drawn-surface table: {name} group renderer {index} of {renderers.Length}"
                    );
                if (spheres.Length > 0 && !renderers[index].HasMesh)
                    throw new InvalidDataException(
                        $"drawn-surface table: {name} has spheres on a part with no mesh"
                    );
                groups[i] = new SurfaceGroup(index, frame, spheres);
            }
            if (
                !entries.TryAdd(
                    name,
                    new SurfaceEntry(
                        name,
                        hasHandR,
                        handPos,
                        handRot,
                        renderers,
                        groups,
                        farEndOnly
                    )
                )
            )
                throw new InvalidDataException($"drawn-surface table: {name} twice");
        }
        if (r.Position != r.Data.Length)
            throw new InvalidDataException("drawn-surface table: trailing bytes");
        return entries;
    }

    /// <summary>Little-endian reads that throw <see cref="InvalidDataException"/> past the end.</summary>
    private sealed class Reader(byte[] data)
    {
        public readonly byte[] Data = data;
        public int Position;

        /// <summary>Skips <paramref name="n"/> bytes and returns where they start.</summary>
        public int Take(int n)
        {
            if (n > Data.Length - Position)
                throw new InvalidDataException("drawn-surface table: truncated");
            var at = Position;
            Position += n;
            return at;
        }

        public byte U8() => Data[Take(1)];

        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(Take(2)));

        public short I16() => BinaryPrimitives.ReadInt16LittleEndian(Data.AsSpan(Take(2)));

        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(Take(4)));

        public float F32() =>
            BitConverter.Int32BitsToSingle(
                BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(Take(4)))
            );

        public Vector3 Vec3() => new(F32(), F32(), F32());

        public string Str()
        {
            int n = U8();
            return Encoding.UTF8.GetString(Data, Take(n), n);
        }

        public SurfacePath Path()
        {
            var children = new byte[U8()];
            Array.Copy(Data, Take(children.Length), children, 0, children.Length);
            return new SurfacePath(children, Str());
        }
    }
}
