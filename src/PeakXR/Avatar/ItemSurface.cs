using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace PeakXR.Avatar;

/// <summary>
/// An item's drawn surface for the hold readings (#261): the spheres of its drawn-surface table entry (Core
/// <see cref="DrawnSurface"/>) placed on the live item, so the fit, the guards and the walk measure what the player sees
/// rather than the physics colliders. Whether an item has a usable entry (its fingerprint against the live hierarchy) is
/// decided once per item id; each instance of this class keeps its own placed spheres, rebuilt at most once per item
/// instance and frame. No VR check: every caller has its own gate (ItemHoldInfo's fit needs both hand rigs).
/// </summary>
internal sealed class ItemSurface
{
    /// <summary>The source of an item whose entry matches and has spheres.</summary>
    internal const string TableSource = "surface table";

    private const string NoEntrySource = "colliders (no entry)";
    private const string FingerprintOnlySource = "colliders (fingerprint only)";
    private const string FarEndSource = "colliders (far end on the table)";
    private const string MismatchSource = "colliders (mismatch)";
    private const string NoLiveGroup = "no live group";
    private const string ScaledWindow = "scaled";

    private enum State
    {
        Table,

        /// <summary>A far-end-only entry that matches (#263): the gaps read the colliders, the far end the spheres.</summary>
        FarEnd,
        NoEntry,
        FingerprintOnly,
        Mismatch,
    }

    /// <summary>One item id's verdict, with each unfitted group's fallback text made once (no allocation per frame).</summary>
    private sealed class Known
    {
        public State State;
        public SurfaceEntry Entry;
        public string Reason;
        public string[] Unfitted;
    }

    private static readonly Dictionary<ushort, Known> known = new();
    private static bool loadErrorLogged;

    private readonly NVector3[] centres = new NVector3[DrawnSurface.MaxSpheres];
    private readonly float[] radii = new float[DrawnSurface.MaxSpheres];
    private readonly NVector3[] clusterCentres = new NVector3[DrawnSurface.MaxClusters];
    private readonly float[] clusterRadii = new float[DrawnSurface.MaxClusters];
    private readonly int[] clusterStart = new int[DrawnSurface.MaxClusters + 1];
    private readonly Transform[] frames = new Transform[DrawnSurface.MaxGroups];
    private readonly Renderer[] renderers = new Renderer[DrawnSurface.MaxGroups];

    private Item bound;
    private Known state;
    private int builtFrame = -1;
    private bool hasBuild;
    private string buildFallback;
    private int count;
    private int clusters;
    private float rootScale = 1f;

    /// <summary>How often <see cref="Ready"/> said no on an item whose entry matches: callers compare it before and
    /// after a measure to learn that some reading of it fell back on the colliders. Never reset.</summary>
    public int Fallbacks { get; private set; }

    /// <summary>Why <see cref="Ready"/> last said no on such an item: a live part with no spheres, no live group, or
    /// the drawn-smaller window with no earlier build.</summary>
    public string LastFallback { get; private set; }

    /// <summary>Parses the table once, at VR start, so the first fit pays nothing for it.</summary>
    internal static void Warm()
    {
        DrawnSurface.Load();
        if (DrawnSurface.LoadError != null && !loadErrorLogged)
        {
            loadErrorLogged = true;
            Plugin.Log.LogWarning(
                $"[avatar] drawn surfaces did not load ({DrawnSurface.LoadError}); every item's colliders stand in"
            );
        }
    }

    /// <summary>Why <paramref name="item"/>'s entry does not match the game, or null (also with no entry).</summary>
    internal static string MismatchFor(Item item) =>
        StateOf(item) is { State: State.Mismatch } k ? k.Reason : null;

    /// <summary>What <paramref name="item"/>'s hold readings measure: <see cref="TableSource"/> or which colliders.</summary>
    internal static string SourceFor(Item item) =>
        StateOf(item).State switch
        {
            State.Table => TableSource,
            State.FingerprintOnly => FingerprintOnlySource,
            State.FarEnd => FarEndSource,
            State.Mismatch => MismatchSource,
            _ => NoEntrySource,
        };

    /// <summary>
    /// The spheres are placed for <paramref name="item"/> this frame and may be read. False (the caller reads the
    /// colliders) when the item has no matching entry with spheres, or, counted in <see cref="Fallbacks"/>, when a
    /// part with no spheres shows, no fitted part shows, or the item is drawn smaller right now with no earlier build.
    /// </summary>
    public bool Ready(Item item)
    {
        if (!ReferenceEquals(item, bound))
            Bind(item);
        if (state.State != State.Table)
            return false;
        // Drawn smaller, its parts are scaled about the grip (HeldItemScale): the last build of this instance stands.
        if (HeldItemScale.Scaled(item))
            return hasBuild ? Built() : Fall(ScaledWindow);
        if (builtFrame != Time.frameCount)
            Build(item);
        return Built();
    }

    /// <summary>The gap from an item-frame point to the placed spheres, metres (0 inside, with
    /// <paramref name="closest"/> the point itself), and the nearest point on them in the item frame. Call after
    /// <see cref="Ready"/> said yes.</summary>
    public float Gap(Vector3 local, out Vector3 closest)
    {
        float gap = DrawnSurface.Gap(
            centres,
            radii,
            clusterCentres,
            clusterRadii,
            clusterStart,
            clusters,
            local.N(),
            out var c
        );
        closest = c.U();
        return gap * rootScale;
    }

    /// <summary>
    /// The spheres of a far-end-only entry (#263) are placed for <paramref name="item"/> and <see cref="FarEnd"/> may
    /// be read; its gaps still read the colliders (<see cref="Ready"/> says no). A part with no spheres is skipped, not
    /// a fallback, so an open parasol's far end is its stem tip, and nothing is counted in <see cref="Fallbacks"/>.
    /// False with no fitted part showing, or drawn smaller with no earlier build: the box end stands.
    /// </summary>
    public bool FarEndReady(Item item)
    {
        if (!ReferenceEquals(item, bound))
            Bind(item);
        if (state.State != State.FarEnd)
            return false;
        // Drawn smaller, the last build stands, as in Ready.
        if (HeldItemScale.Scaled(item))
            return hasBuild && count > 0;
        if (builtFrame != Time.frameCount)
            Build(item);
        return count > 0;
    }

    /// <summary>The drawn end of the item away from <paramref name="from"/> (Core <see cref="DrawnSurface.FarEnd"/>),
    /// item frame. Call after <see cref="Ready"/> or <see cref="FarEndReady"/> said yes.</summary>
    public Vector3 FarEnd(Vector3 min, Vector3 max, Vector3 from) =>
        DrawnSurface.FarEnd(centres, radii, count, min.N(), max.N(), from.N()).U();

    private bool Built() => buildFallback == null || Fall(buildFallback);

    private bool Fall(string why)
    {
        LastFallback = why;
        Fallbacks++;
        return false;
    }

    private void Bind(Item item)
    {
        bound = item;
        state = StateOf(item);
        hasBuild = false;
        builtFrame = -1;
        if (state.State is not (State.Table or State.FarEnd))
            return;
        var root = item.transform;
        var groups = state.Entry.Groups;
        for (int i = 0; i < groups.Length; i++)
        {
            frames[i] = Resolve(root, groups[i].Frame);
            var part = Resolve(root, state.Entry.Renderers[groups[i].RendererIndex].Path);
            renderers[i] = part != null ? part.GetComponent<Renderer>() : null;
        }
    }

    /// <summary>Places the live fitted groups' spheres in the item frame and bounds them in clusters of
    /// <see cref="DrawnSurface.ClusterSize"/>. A group is live when its frame and renderer are active and the renderer
    /// is on (a popped balloon, a held pack's ground mesh drop out).</summary>
    // shortcut: radii scale by the frame's largest column (exact unless a frame's non-uniform scale or shear differs
    // from the prefab's; surfaces.py lists such frames as nonorthogonal_frames); upgrade if one shows there.
    private void Build(Item item)
    {
        builtFrame = Time.frameCount;
        hasBuild = true;
        buildFallback = null;
        count = 0;
        clusters = 0;
        clusterStart[0] = 0;
        var toItem = item.transform.worldToLocalMatrix;
        var groups = state.Entry.Groups;
        for (int i = 0; i < groups.Length; i++)
        {
            var frame = frames[i];
            var part = renderers[i];
            if (
                frame == null
                || part == null
                || !part.enabled
                || !part.gameObject.activeInHierarchy
                || !frame.gameObject.activeInHierarchy
            )
                continue;
            var spheres = groups[i].Spheres;
            if (spheres.Length == 0)
            {
                // The far end comes from the fitted parts that show (an open parasol's canopy has no spheres).
                if (state.State == State.FarEnd)
                    continue;
                // A part hidden at the held pose shows: this frame reads the colliders rather than miss it.
                buildFallback = state.Unfitted[i];
                return;
            }
            var m = toItem * frame.localToWorldMatrix;
            float s = Mathf.Sqrt(
                Mathf.Max(
                    new Vector3(m.m00, m.m10, m.m20).sqrMagnitude,
                    Mathf.Max(
                        new Vector3(m.m01, m.m11, m.m21).sqrMagnitude,
                        new Vector3(m.m02, m.m12, m.m22).sqrMagnitude
                    )
                )
            );
            for (int k = 0; k < spheres.Length; k++)
            {
                var sp = spheres[k];
                centres[count + k] = m.MultiplyPoint3x4(new Vector3(sp.X, sp.Y, sp.Z)).N();
                radii[count + k] = sp.W * s;
            }
            for (int k = 0; k < spheres.Length; k += DrawnSurface.ClusterSize)
            {
                int n = Mathf.Min(DrawnSurface.ClusterSize, spheres.Length - k);
                DrawnSurface.Bound(
                    centres,
                    radii,
                    count + k,
                    n,
                    out clusterCentres[clusters],
                    out clusterRadii[clusters]
                );
                clusters++;
                clusterStart[clusters] = count + k + n;
            }
            count += spheres.Length;
        }
        if (count == 0)
            buildFallback = NoLiveGroup;
        rootScale = item.transform.lossyScale.x;
    }

    private static Known StateOf(Item item)
    {
        if (known.TryGetValue(item.itemID, out var k))
            return k;
        k = new Known { State = State.NoEntry };
        if (!DrawnSurface.TryGet(item.name, out var entry))
            Plugin.Log.LogDebug(
                $"[avatar] drawn surface {item.name}: no entry; its colliders stand in"
            );
        else
        {
            k.Entry = entry;
            k.Reason = Fingerprint(item, entry);
            if (k.Reason != null)
            {
                k.State = State.Mismatch;
                Plugin.Log.LogWarning(
                    $"[avatar] drawn surface {item.name}: {k.Reason}; its colliders stand in"
                );
            }
            else if (!entry.FarEndOnly && entry.Groups.Length == 0)
                k.State = State.FingerprintOnly;
            else
            {
                k.State = entry.FarEndOnly ? State.FarEnd : State.Table;
                k.Unfitted = new string[entry.Groups.Length];
                for (int i = 0; i < entry.Groups.Length; i++)
                {
                    if (!entry.Groups[i].Fitted)
                        k.Unfitted[i] = $"part {entry.Groups[i].Frame.Leaf} live without spheres";
                }
            }
        }
        known[item.itemID] = k;
        return k;
    }

    /// <summary>
    /// Why the live <paramref name="item"/> is not the item <paramref name="entry"/> was fitted on, or null: its
    /// <c>Hand_R</c>, every tabled part's path, leaf, kind and mesh (vertex count and mesh-space bounds, which no pose
    /// changes), every group's frame, and no drawn part (<see cref="DrawnSurface.Counted"/>) the table lacks. Whether a
    /// part is active is not compared: a pack fingerprints alike on the ground and in the hand.
    /// </summary>
    private static string Fingerprint(Item item, SurfaceEntry entry)
    {
        var root = item.transform;
        if (
            entry.Groups.Length > DrawnSurface.MaxGroups
            || entry.SphereCount > DrawnSurface.MaxSpheres
        )
            return "entry over the table's limits";
        // The prefab's Hand_R: an idle clip moves the instance's (the ritual dagger's holds it 0.05 m off its pose,
        // ItemHoldInfo.FitKey), and the table stores the prefab's.
        var handRoot =
            ItemDatabase.TryGetItem(item.itemID, out var prefab) && prefab != null
                ? prefab.transform
                : root;
        var hand = handRoot.Find("Hand_R");
        if ((hand != null) != entry.HasHandR)
            return hand == null ? "Hand_R gone" : "Hand_R added";
        if (
            hand != null
            && !DrawnSurface.SameGrip(
                hand.localPosition.N(),
                hand.localRotation.N(),
                entry.HandRPosition,
                entry.HandRRotation
            )
        )
            return "Hand_R moved";

        var tabled = new HashSet<Renderer>();
        foreach (var r in entry.Renderers)
        {
            var t = Resolve(root, r.Path);
            if (t == null)
                return $"part {r.Path.Leaf} not found";
            var part = t.GetComponent<Renderer>();
            if (part is not (MeshRenderer or SkinnedMeshRenderer))
                return $"part {r.Path.Leaf} is no mesh renderer";
            if (!tabled.Add(part))
                return $"part {r.Path.Leaf} tabled twice";
            if (!r.HasMesh)
                continue;
            Mesh mesh = null;
            if (part is SkinnedMeshRenderer skin)
                mesh = skin.sharedMesh;
            else if (t.TryGetComponent<MeshFilter>(out var filter))
                mesh = filter.sharedMesh;
            if (mesh == null)
                return $"part {r.Path.Leaf} has no mesh";
            var b = mesh.bounds;
            if (!DrawnSurface.SameMesh(r, mesh.vertexCount, b.center.N(), b.extents.N()))
                return $"part {r.Path.Leaf} mesh changed";
        }
        foreach (var g in entry.Groups)
        {
            if (Resolve(root, g.Frame) == null)
                return $"frame {g.Frame.Leaf} not found";
        }

        int drawn = 0;
        string untabled = null;
        foreach (var part in root.GetComponentsInChildren<Renderer>(true))
        {
            if (part is not (MeshRenderer or SkinnedMeshRenderer))
                continue;
            if (!DrawnSurface.Counted(TopChild(root, part.transform), part.name))
                continue;
            drawn++;
            if (untabled == null && !tabled.Contains(part))
                untabled = PathOf(root, part.transform);
        }
        if (untabled != null)
            return $"untabled part {untabled}";
        return drawn == entry.Renderers.Length
            ? null
            : $"{drawn} drawn parts, the table has {entry.Renderers.Length}";
    }

    /// <summary>The transform at <paramref name="path"/> under <paramref name="root"/>, or null when a child index is
    /// out of range or the leaf's name differs.</summary>
    private static Transform Resolve(Transform root, SurfacePath path)
    {
        var t = root;
        foreach (var index in path.Children)
        {
            if (index >= t.childCount)
                return null;
            t = t.GetChild(index);
        }
        return t.name == path.Leaf ? t : null;
    }

    /// <summary>The name of the root's direct child on <paramref name="t"/>'s path; null for the root itself.</summary>
    private static string TopChild(Transform root, Transform t)
    {
        if (t == root)
            return null;
        while (t.parent != null && t.parent != root)
            t = t.parent;
        return t.name;
    }

    private static string PathOf(Transform root, Transform t)
    {
        var path = t.name;
        while (t.parent != null && t != root && t.parent != root)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}
